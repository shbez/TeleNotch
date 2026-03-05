using System.Collections.ObjectModel;
using System.IO;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace NativeTele;

public enum ViewMode
{
    Compact,
    Expanded
}

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SpeechRecognitionEngine? _speechEngine;
    private readonly System.Diagnostics.Stopwatch _stopwatch = new();
    private readonly List<double> _wpmSamples = new();
    private System.Timers.Timer? _recognitionWatchdog;
    private System.Timers.Timer? _grammarUpdateTimer;

    [ObservableProperty]
    private double _currentWpm;

    [ObservableProperty]
    private double _recognitionConfidence;

    [ObservableProperty]
    private ViewMode _currentViewMode = ViewMode.Compact;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSettingsVisible;

    [ObservableProperty]
    private string _scriptText = "Right-click to Load or Paste Script...";

    [ObservableProperty]
    private bool _isGhostMode;

    [ObservableProperty]
    private bool _isStealthMode;

    [ObservableProperty]
    private bool _isZenMode = true;

    [ObservableProperty]
    private bool _isReading;

    [ObservableProperty]
    private bool _hasScript;

    [ObservableProperty]
    private double _islandExpandedWidth = 600;

    [ObservableProperty]
    private string _statusMessage = "Initializing...";

    [ObservableProperty]
    private int _audioLevel;

    [ObservableProperty]
    private bool _isAudioActive;

    [ObservableProperty]
    private int _currentFontSize = 24;

    [ObservableProperty]
    private double _backgroundOpacity = 0.5;

    [ObservableProperty]
    private ObservableCollection<ScriptSegment> _segments = new();

    [ObservableProperty]
    private int _currentSegmentIndex = -1;

    public MainViewModel()
    {
        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            if (recognizers.Count == 0)
            {
                StatusMessage = "Error: No Speech Recognizers installed on Windows.";
                return;
            }

            var bestMatch = recognizers.FirstOrDefault(r => r.Culture.Name == System.Globalization.CultureInfo.CurrentCulture.Name) 
                          ?? recognizers.FirstOrDefault();

            if (bestMatch is null)
            {
                StatusMessage = "Error: Could not find a suitable Speech Recognizer.";
                return;
            }

            _speechEngine = new SpeechRecognitionEngine(bestMatch.Culture);
            _speechEngine.SetInputToDefaultAudioDevice();
            
            _speechEngine.SpeechRecognized += OnSpeechRecognized;
            _speechEngine.SpeechHypothesized += OnSpeechHypothesized;
            _speechEngine.SpeechDetected += (s, e) => 
            {
                IsExpanded = true;
                IsReading = true;
            };
            _speechEngine.AudioLevelUpdated += (s, e) => 
            {
                AudioLevel = e.AudioLevel;
                IsAudioActive = AudioLevel > 0;
                if (AudioLevel > 1) IsReading = true;
                else if (AudioLevel == 0 && !StatusMessage.StartsWith("Hearing:")) IsReading = false;
            };
            
            StatusMessage = $"Ready: {bestMatch.Name} ({bestMatch.Culture.Name})";
            _stopwatch.Start();

            // Watchdog to detect frozen recognition
            _recognitionWatchdog = new System.Timers.Timer(5000);
            _recognitionWatchdog.Elapsed += (s, e) =>
            {
                if (_speechEngine != null && HasScript)
                {
                    try
                    {
                        // RecognizeAsync throws InvalidOperationException if already recognizing.
                        // We use this to attempt a restart only if it has actually stopped.
                        _speechEngine.RecognizeAsync(RecognizeMode.Multiple);
                        StatusMessage = "Recognition restarted (watchdog)";
                    }
                    catch (InvalidOperationException)
                    {
                        // Already recognizing, this is the expected state.
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Watchdog error: {ex.Message}");
                    }
                }
            };
            _recognitionWatchdog.Start();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Engine Init Error: {ex.Message}";
            _speechEngine = null;
        }
    }

    private void OnSpeechHypothesized(object? sender, SpeechHypothesizedEventArgs e)
    {
        var text = e.Result.Text.ToLower();
        StatusMessage = $"Hearing: {text}...";
        
        // Provide real-time progress hints even before final recognition
        TryMatchSegment(text, isFinal: false);
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        RecognitionConfidence = e.Result.Confidence;

        if (e.Result.Confidence < 0.35)
        {
             StatusMessage = $"Low confidence ({e.Result.Confidence:P0}): {e.Result.Text}";
             return;
        }

        if (e.Result.Words.Count > 1 && e.Result.Audio != null)
        {
            double durationSeconds = e.Result.Audio.Duration.TotalSeconds;
            if (durationSeconds > 0.2 && durationSeconds < 10) // Sanity bounds
            {
                double utteranceWpm = (e.Result.Words.Count / durationSeconds) * 60.0;
                
                // Only accept WPM in realistic speaking range
                if (utteranceWpm >= 60 && utteranceWpm <= 200)
                {
                    _wpmSamples.Add(utteranceWpm);
                    if (_wpmSamples.Count > 12) _wpmSamples.RemoveAt(0);
                    
                    // Use median instead of average for better outlier resistance
                    var sorted = _wpmSamples.OrderBy(x => x).ToList();
                    int mid = sorted.Count / 2;
                    if (sorted.Count > 0)
                    {
                         CurrentWpm = (int)Math.Round(sorted.Count % 2 == 0 
                            ? (sorted[mid - 1] + sorted[mid]) / 2.0 
                            : sorted[mid]);
                    }
                }
            }
        }

        IsExpanded = true;
        var recognizedText = e.Result.Text.ToLower();
        StatusMessage = $"Recognized: {recognizedText}";

        TryMatchSegment(recognizedText, isFinal: true);
    }

    private void TryMatchSegment(string text, bool isFinal)
    {
        if (string.IsNullOrWhiteSpace(text) || Segments.Count == 0) return;

        // Look ahead 10 segments for better fuzzy matching
        int windowSize = 10;
        int searchStart = Math.Max(0, CurrentSegmentIndex);
        int searchEnd = Math.Min(searchStart + windowSize, Segments.Count);

        var textWords = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double bestScore = 0;
        int bestIndex = -1;

        for (int i = searchStart; i < searchEnd; i++)
        {
            var cleanSegment = CleanForSpeech(Segments[i].Text).ToLower();
            var segmentWords = cleanSegment.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            
            double score = CalculateMatchScore(textWords, segmentWords);
            
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        // Configurable threshold
        if (bestScore > 0.5) 
        {
            if (isFinal)
                UpdateCurrentSegment(bestIndex);
            else if (bestIndex > CurrentSegmentIndex)
                CurrentSegmentIndex = bestIndex; // Peek ahead
        }
    }

    private double CalculateMatchScore(string[] heard, string[] segment)
    {
        if (segment.Length == 0) return 0;
        
        int matches = heard.Intersect(segment).Count();
        return (double)matches / Math.Max(heard.Length, segment.Length);
    }

    private void UpdateCurrentSegment(int index)
    {
        if (index <= CurrentSegmentIndex && index != -1) return;

        for (int i = 0; i < Segments.Count; i++)
        {
            Segments[i].IsActive = (i == index);
            Segments[i].IsCompleted = (i < index);
        }

        CurrentSegmentIndex = index;
        
        // Only reload grammar if we've moved significantly to avoid "blind spots"
        if (index % 5 == 0 || index == -1)
        {
            UpdateGrammar();
        }
    }

    partial void OnScriptTextChanged(string value)
    {
        ParseScriptIntoSegments(value);
        UpdateGrammar();
    }

    private void ParseScriptIntoSegments(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            Segments.Clear();
            HasScript = false;
            return;
        }

        // Normalize line endings and preserve intentional breaks
        text = text.Replace("\r\n", "\n").Replace("\r", "\n");
        
        // Split on sentence boundaries AND explicit line breaks
        var rawSegments = Regex.Split(text, @"(?<=[.!?])\s+|(?:\n\n+)");
        
        Segments.Clear();
        foreach (var raw in rawSegments)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length <= 1) continue;

            // Remove formatting artifacts
            trimmed = Regex.Replace(trimmed, @"\s+", " "); // Collapse multiple spaces
            
            var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            
            if (words.Length > 12) // Adjusted chunk size
            {
                for (int i = 0; i < words.Length; i += 8)
                {
                    var chunk = string.Join(" ", words.Skip(i).Take(8)).Trim();
                    if (chunk.Length > 2)
                    {
                        Segments.Add(new ScriptSegment(chunk));
                    }
                }
            }
            else if (words.Length >= 1)
            {
                Segments.Add(new ScriptSegment(trimmed));
            }
        }
        
        HasScript = Segments.Count > 0;
        CurrentSegmentIndex = -1;
        _wpmSamples.Clear();
        CurrentWpm = 0;
    }

    private void UpdateGrammar()
    {
        if (_speechEngine is null || Segments.Count == 0) return;

        // Debounce grammar updates to 200ms
        _grammarUpdateTimer?.Stop();
        _grammarUpdateTimer = new System.Timers.Timer(200);
        _grammarUpdateTimer.Elapsed += (s, e) =>
        {
            _grammarUpdateTimer.Stop();
            
            try
            {
                _speechEngine.UnloadAllGrammars();
                int startIndex = Math.Max(0, CurrentSegmentIndex);
                var phraseList = Segments.Skip(startIndex)
                                         .Take(30)
                                         .Select(s => CleanForSpeech(s.Text))
                                         .Where(p => p.Length > 1)
                                         .Distinct()
                                         .ToArray();

                if (phraseList.Length > 0)
                {
                    var choices = new Choices(phraseList);
                    _speechEngine.LoadGrammar(new Grammar(new GrammarBuilder(choices)));
                    try { _speechEngine.RecognizeAsync(RecognizeMode.Multiple); } catch { }
                }
            }
            catch (Exception ex)
            {
                StatusMessage = $"Grammar Error: {ex.Message}";
            }
        };
        _grammarUpdateTimer.Start();
    }

    private string CleanForSpeech(string text)
    {
        var cleaned = Regex.Replace(text, @"\(.*?\)", "");
        cleaned = Regex.Replace(cleaned, @"[^\w\s]", " ");
        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    [RelayCommand]
    private void LoadScript()
    {
        var openFileDialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };

        if (openFileDialog.ShowDialog() == true)
        {
            try
            {
                ScriptText = File.ReadAllText(openFileDialog.FileName);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Error loading file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private void PasteScript()
    {
        if (System.Windows.Clipboard.ContainsText())
        {
            ScriptText = System.Windows.Clipboard.GetText();
        }
    }

    [RelayCommand]
    private void SetFontSize(string size)
    {
        if (int.TryParse(size, out var newSize))
        {
            CurrentFontSize = newSize;
        }
    }

    [RelayCommand]
    private void SetOpacity(string opacity)
    {
        if (double.TryParse(opacity, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var newOpacity))
        {
            BackgroundOpacity = newOpacity;
        }
    }

    [RelayCommand]
    private void ResetScript()
    {
        UpdateCurrentSegment(-1);
        _wpmSamples.Clear();
        CurrentWpm = 0;
        StatusMessage = "Script Reset - Ready";
    }

    [RelayCommand]
    private void ExitApplication()
    {
        System.Windows.Application.Current.Shutdown();
    }

    public void Dispose()
    {
        _recognitionWatchdog?.Stop();
        _recognitionWatchdog?.Dispose();
        _grammarUpdateTimer?.Stop();
        _grammarUpdateTimer?.Dispose();

        if (_speechEngine is not null)
        {
            _speechEngine.RecognizeAsyncStop();
            _speechEngine.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}

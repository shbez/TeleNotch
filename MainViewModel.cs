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
    private long _lastMatchTicks = 0;

    [ObservableProperty]
    private double _currentWpm;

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
                // If we are hearing something (even if not recognized yet), we are reading
                if (AudioLevel > 1) IsReading = true;
                else if (AudioLevel == 0 && !StatusMessage.StartsWith("Hearing:")) IsReading = false;
            };
            
            StatusMessage = $"Ready: {bestMatch.Name} ({bestMatch.Culture.Name})";
            _stopwatch.Start();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Engine Init Error: {ex.Message}";
            _speechEngine = null;
        }
    }

    private void OnSpeechHypothesized(object? sender, SpeechHypothesizedEventArgs e)
    {
        StatusMessage = $"Hearing: {e.Result.Text}...";
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (e.Result.Confidence < 0.55)
        {
            StatusMessage = $"Ignored (Low Confidence): {e.Result.Confidence:P0}";
            return;
        }

        // WPM Calculation
        var currentTicks = _stopwatch.ElapsedTicks;
        if (_lastMatchTicks > 0)
        {
            var deltaSeconds = (double)(currentTicks - _lastMatchTicks) / System.Diagnostics.Stopwatch.Frequency;
            if (deltaSeconds > 0.2) // Avoid jitter from very rapid micro-recognitions
            {
                var wordCount = e.Result.Words.Count;
                var instantWpm = (wordCount / deltaSeconds) * 60.0;
                
                // Basic clamping to avoid outliers (e.g. system lag)
                if (instantWpm > 10 && instantWpm < 500)
                {
                    _wpmSamples.Add(instantWpm);
                    if (_wpmSamples.Count > 5) _wpmSamples.RemoveAt(0);
                    CurrentWpm = Math.Round(_wpmSamples.Average());
                }
            }
        }
        _lastMatchTicks = currentTicks;

        // Expand when we hear anything recognized from the script
        IsExpanded = true;

        var recognizedText = e.Result.Text.ToLower();
        StatusMessage = $"Recognized: {recognizedText} ({e.Result.Confidence:P0})";

        int windowSize = 4;
        int searchEnd = Math.Min(CurrentSegmentIndex + 1 + windowSize, Segments.Count);

        for (var i = CurrentSegmentIndex + 1; i < searchEnd; i++)
        {
            var cleanSegment = CleanForSpeech(Segments[i].Text).ToLower();
            if (cleanSegment.Contains(recognizedText) || recognizedText.Contains(cleanSegment))
            {
                UpdateCurrentSegment(i);
                break;
            }
        }
    }

    private void UpdateCurrentSegment(int index)
    {
        for (int i = 0; i < Segments.Count; i++)
        {
            Segments[i].IsActive = (i == index);
            Segments[i].IsCompleted = (i < index);
        }

        CurrentSegmentIndex = index;
        UpdateGrammar();
    }

    partial void OnScriptTextChanged(string value)
    {
        ParseScriptIntoSegments(value);
        UpdateGrammar();
    }

    private void ParseScriptIntoSegments(string text)
    {
        // Split by punctuation first to get rough sentences
        var rawSegments = Regex.Split(text, @"(?<=[.!?])\s+|\r?\n");
        
        Segments.Clear();
        foreach (var raw in rawSegments)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length <= 1) continue;

            // Further split long segments into smaller chunks (approx 4-6 words) for "word-level" feel
            var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 8)
            {
                for (int i = 0; i < words.Length; i += 6)
                {
                    var chunk = string.Join(" ", words.Skip(i).Take(6));
                    if (!string.IsNullOrWhiteSpace(chunk))
                    {
                        Segments.Add(new ScriptSegment(chunk));
                    }
                }
            }
            else
            {
                Segments.Add(new ScriptSegment(trimmed));
            }
        }
        CurrentSegmentIndex = -1;
        _lastMatchTicks = 0;
        _wpmSamples.Clear();
        CurrentWpm = 0;
    }

    private void UpdateGrammar()
    {
        if (_speechEngine is null || Segments.Count == 0)
        {
            return;
        }

        try
        {
            _speechEngine.RecognizeAsyncStop();
            _speechEngine.UnloadAllGrammars();

            // Only load the next 10 segments to improve accuracy and ensure forward progress
            int startIndex = Math.Max(0, CurrentSegmentIndex);
            var phraseList = Segments.Skip(startIndex)
                                     .Take(10)
                                     .Select(s => CleanForSpeech(s.Text))
                                     .Where(p => !string.IsNullOrWhiteSpace(p))
                                     .ToArray();

            if (phraseList.Length > 0)
            {
                var choices = new Choices();
                choices.Add(phraseList);
                
                var builder = new GrammarBuilder(choices);
                var grammar = new Grammar(builder);

                _speechEngine.LoadGrammar(grammar);
                _speechEngine.RecognizeAsync(RecognizeMode.Multiple);
                StatusMessage = "Listening for next segment...";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Grammar Error: {ex.Message}";
        }
    }

    private string CleanForSpeech(string text)
    {
        // Remove text inside parentheses (stage directions)
        var cleaned = Regex.Replace(text, @"\(.*?\)", "");
        // Remove punctuation/special characters but keep words
        cleaned = Regex.Replace(cleaned, @"[^\w\s]", " ");
        // Collapse whitespace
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
        _lastMatchTicks = 0;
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
        if (_speechEngine is not null)
        {
            _speechEngine.RecognizeAsyncStop();
            _speechEngine.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}

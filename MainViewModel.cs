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
        if (e.Result.Confidence < 0.35) return;

        if (e.Result.Words.Count > 1 && e.Result.Audio != null)
        {
            double durationSeconds = e.Result.Audio.Duration.TotalSeconds;
            if (durationSeconds > 0.1) 
            {
                double utteranceWpm = (e.Result.Words.Count / durationSeconds) * 60.0;
                if (utteranceWpm > 40 && utteranceWpm < 400)
                {
                    _wpmSamples.Add(utteranceWpm);
                    if (_wpmSamples.Count > 8) _wpmSamples.RemoveAt(0);
                    CurrentWpm = Math.Round(_wpmSamples.Average());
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
        // Look ahead 10 segments for better fuzzy matching
        int windowSize = 10;
        int searchStart = Math.Max(0, CurrentSegmentIndex);
        int searchEnd = Math.Min(searchStart + windowSize, Segments.Count);

        for (var i = searchStart; i < searchEnd; i++)
        {
            var cleanSegment = CleanForSpeech(Segments[i].Text).ToLower();
            
            // Fuzzy match: if hearing text contains a significant part of the segment, or vice versa
            if (text.Contains(cleanSegment) || cleanSegment.Contains(text) && text.Length > 3)
            {
                if (isFinal)
                {
                    UpdateCurrentSegment(i);
                }
                else if (i > CurrentSegmentIndex)
                {
                    // For hypothesis, just update the index so the UI can "peek" ahead
                    CurrentSegmentIndex = i; 
                }
                break;
            }
        }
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
        var rawSegments = Regex.Split(text, @"(?<=[.!?])\s+|\r?\n");
        
        Segments.Clear();
        foreach (var raw in rawSegments)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length <= 1) continue;

            var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 10) 
            {
                for (int i = 0; i < words.Length; i += 8)
                {
                    var chunk = string.Join(" ", words.Skip(i).Take(8));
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
        HasScript = Segments.Count > 0;
        CurrentSegmentIndex = -1;
        _wpmSamples.Clear();
        CurrentWpm = 0;
    }

    private void UpdateGrammar()
    {
        if (_speechEngine is null || Segments.Count == 0) return;

        try
        {
            _speechEngine.UnloadAllGrammars();

            // Load a much larger window (30 segments) to reduce reload frequency
            int startIndex = Math.Max(0, CurrentSegmentIndex);
            var phraseList = Segments.Skip(startIndex)
                                     .Take(30)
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
                try { _speechEngine.RecognizeAsync(RecognizeMode.Multiple); } catch { }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Grammar Error: {ex.Message}";
        }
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
        if (_speechEngine is not null)
        {
            _speechEngine.RecognizeAsyncStop();
            _speechEngine.Dispose();
        }
        GC.SuppressFinalize(this);
    }
}

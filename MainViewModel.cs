using System.Collections.ObjectModel;
using System.IO;
using System.Speech.Recognition;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace NativeTele;

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SpeechRecognitionEngine? _speechEngine;

    [ObservableProperty]
    private string _scriptText = "Right-click to Load or Paste Script...";

    [ObservableProperty]
    private bool _isGhostMode;

    [ObservableProperty]
    private string _statusMessage = "Initializing...";

    [ObservableProperty]
    private int _audioLevel;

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
            _speechEngine.AudioLevelUpdated += (s, e) => AudioLevel = e.AudioLevel;
            
            StatusMessage = $"Ready: {bestMatch.Name} ({bestMatch.Culture.Name})";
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
        if (CurrentSegmentIndex >= 0 && CurrentSegmentIndex < Segments.Count)
        {
            Segments[CurrentSegmentIndex].IsActive = false;
        }

        CurrentSegmentIndex = index;

        if (CurrentSegmentIndex >= 0 && CurrentSegmentIndex < Segments.Count)
        {
            Segments[CurrentSegmentIndex].IsActive = true;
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
            if (!string.IsNullOrWhiteSpace(trimmed) && trimmed.Length > 1)
            {
                Segments.Add(new ScriptSegment(trimmed));
            }
        }
        CurrentSegmentIndex = -1;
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

            var phraseList = Segments.Select(s => CleanForSpeech(s.Text))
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
        var openFileDialog = new OpenFileDialog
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
                MessageBox.Show($"Error loading file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    [RelayCommand]
    private void PasteScript()
    {
        if (Clipboard.ContainsText())
        {
            ScriptText = Clipboard.GetText();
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
        StatusMessage = "Script Reset - Ready";
    }

    [RelayCommand]
    private void ExitApplication()
    {
        Application.Current.Shutdown();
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

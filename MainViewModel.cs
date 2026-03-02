using System.Collections.ObjectModel;
using System.IO;
using System.Speech.Recognition;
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

            // Find best match for current culture, or fall back to first available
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
        var recognizedText = e.Result.Text.ToLower();
        StatusMessage = $"Recognized: {recognizedText}";

        for (var i = CurrentSegmentIndex + 1; i < Segments.Count; i++)
        {
            if (Segments[i].Text.ToLower().Contains(recognizedText))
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
        UpdateGrammar(value);
    }

    private void ParseScriptIntoSegments(string text)
    {
        var lines = text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        Segments.Clear();
        foreach (var line in lines)
        {
            Segments.Add(new ScriptSegment(line.Trim()));
        }
        CurrentSegmentIndex = -1;
    }

    private void UpdateGrammar(string text)
    {
        if (_speechEngine is null || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            _speechEngine.RecognizeAsyncStop();
            _speechEngine.UnloadAllGrammars();

            var words = text.Split(new[] { ' ', '\n', '\r', '.', ',', '?', '!' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0)
            {
                var choices = new Choices();
                choices.Add(words);
                var builder = new GrammarBuilder(choices);
                var grammar = new Grammar(builder);

                _speechEngine.LoadGrammar(grammar);
                _speechEngine.RecognizeAsync(RecognizeMode.Multiple);
                StatusMessage = "Listening for script...";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Grammar Error: {ex.Message}";
        }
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

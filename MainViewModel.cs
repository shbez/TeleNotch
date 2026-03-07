using System.Collections.ObjectModel;
using System.IO;
using System.Speech.Recognition;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace NativeTele;

public enum ViewMode
{
    Compact,
    Expanded
}

public enum EdgeAttachmentState
{
    AttachedTop,
    Detached
}

public partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SpeechRecognitionEngine? _speechEngine;
    private readonly System.Diagnostics.Stopwatch _stopwatch = new();
    private readonly List<double> _wpmSamples = new();
    private readonly List<double> _calibrationSamples = new();
    private readonly Queue<string> _diagnosticLines = new();
    private readonly string _settingsPath;
    private readonly Dispatcher _dispatcher;
    private DispatcherTimer? _recognitionWatchdog;
    private DispatcherTimer? _grammarUpdateTimer;
    private System.Windows.Threading.DispatcherTimer? _speechPauseTimer;
    private System.Windows.Threading.DispatcherTimer? _calibrationTimer;
    private DateTime _lastSpeechActivityUtc = DateTime.MinValue;
    private bool _isLoadingSettings;
    private int _lastCandidateIndex = -1;
    private int _candidateHitCount;
    private DateTime _candidateFirstSeenUtc = DateTime.MinValue;
    private bool _isDisposed;

    [ObservableProperty]
    private double _currentWpm;

    [ObservableProperty]
    private double _recognitionConfidence;

    [ObservableProperty]
    private ViewMode _currentViewMode = ViewMode.Compact;

    [ObservableProperty]
    private bool _isExpanded = true;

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
    private string _selectedFontFamily = "Segoe UI";

    [ObservableProperty]
    private string _textColorHex = "#FFFFFFFF";

    [ObservableProperty]
    private string _completedTextColorHex = "#66FFFFFF";

    [ObservableProperty]
    private SolidColorBrush _textBrush = new(Colors.White);

    [ObservableProperty]
    private SolidColorBrush _completedTextBrush = new(System.Windows.Media.Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));

    [ObservableProperty]
    private SolidColorBrush _pillBackgroundBrush = new(System.Windows.Media.Color.FromArgb(0x80, 0x11, 0x11, 0x11));

    [ObservableProperty]
    private bool _isHoverPaused;

    [ObservableProperty]
    private bool _adaptiveSpeedEnabled = true;

    [ObservableProperty]
    private double _baselineWpm = 130;

    [ObservableProperty]
    private bool _isCalibrating;

    [ObservableProperty]
    private EdgeAttachmentState _edgeAttachmentState = EdgeAttachmentState.AttachedTop;

    [ObservableProperty]
    private bool _isDiagnosticsVisible = true;

    [ObservableProperty]
    private string _diagnosticsText = "Diagnostics initialized.";

    [ObservableProperty]
    private ObservableCollection<ScriptSegment> _segments = new();

    [ObservableProperty]
    private int _currentSegmentIndex = -1;

    [ObservableProperty]
    private int _tentativeSegmentIndex = -1;

    [ObservableProperty]
    private int _candidateSegmentIndex = -1;

    public MainViewModel()
    {
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _settingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NativeTele",
            "settings.json");

        LoadSettings();
        RefreshVisualStyles();
        AddDiagnostic("app", "ViewModel created");

        try
        {
            var recognizers = SpeechRecognitionEngine.InstalledRecognizers();
            if (recognizers.Count == 0)
            {
                StatusMessage = "Error: No Speech Recognizers installed on Windows.";
                AddDiagnostic("speech", "No recognizers installed");
                return;
            }

            var bestMatch = recognizers.FirstOrDefault(r => r.Culture.Name == System.Globalization.CultureInfo.CurrentCulture.Name) 
                          ?? recognizers.FirstOrDefault();

            if (bestMatch is null)
            {
                StatusMessage = "Error: Could not find a suitable Speech Recognizer.";
                AddDiagnostic("speech", "No suitable recognizer found");
                return;
            }

            _speechEngine = new SpeechRecognitionEngine(bestMatch.Culture);
            _speechEngine.SetInputToDefaultAudioDevice();
            
            _speechEngine.SpeechRecognized += OnSpeechRecognized;
            _speechEngine.SpeechHypothesized += OnSpeechHypothesized;
            _speechEngine.SpeechDetected += OnSpeechDetected;
            _speechEngine.AudioLevelUpdated += OnAudioLevelUpdated;
            
            StatusMessage = $"Ready: {bestMatch.Name} ({bestMatch.Culture.Name})";
            AddDiagnostic("speech", $"Engine ready: {bestMatch.Culture.Name}");
            _stopwatch.Start();
            _speechPauseTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            _speechPauseTimer.Tick += OnSpeechPauseTimerTick;
            _speechPauseTimer.Start();

            _calibrationTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(20)
            };
            _calibrationTimer.Tick += OnCalibrationTimerTick;

            _recognitionWatchdog = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _recognitionWatchdog.Tick += OnRecognitionWatchdogTick;
            _recognitionWatchdog.Start();

            _grammarUpdateTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            _grammarUpdateTimer.Tick += OnGrammarUpdateTimerTick;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Engine Init Error: {ex.Message}";
            AddDiagnostic("speech", $"Init error: {ex.Message}");
            _speechEngine = null;
        }
    }

    private void OnSpeechHypothesized(object? sender, SpeechHypothesizedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => OnSpeechHypothesized(sender, e)));
            return;
        }

        MarkSpeechActivity();
        var text = e.Result.Text.ToLower();
        StatusMessage = $"Hearing: {text}...";
        
        // Provide real-time progress hints even before final recognition
        TryMatchSegment(text, isFinal: false);
    }

    private void OnSpeechRecognized(object? sender, SpeechRecognizedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => OnSpeechRecognized(sender, e)));
            return;
        }

        MarkSpeechActivity();
        RecognitionConfidence = e.Result.Confidence;

        if (e.Result.Confidence < 0.35)
        {
             StatusMessage = $"Low confidence ({e.Result.Confidence:P0}): {e.Result.Text}";
             AddDiagnostic("speech", $"Low confidence rejected: {e.Result.Confidence:P0}");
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
                    if (IsCalibrating) _calibrationSamples.Add(utteranceWpm);
                    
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

    private void OnSpeechDetected(object? sender, SpeechDetectedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => OnSpeechDetected(sender, e)));
            return;
        }

        MarkSpeechActivity();
        IsExpanded = true;
    }

    private void OnAudioLevelUpdated(object? sender, AudioLevelUpdatedEventArgs e)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => OnAudioLevelUpdated(sender, e)));
            return;
        }

        AudioLevel = e.AudioLevel;
        IsAudioActive = AudioLevel > 0;
        if (AudioLevel > 1)
        {
            MarkSpeechActivity();
        }
    }

    private void MarkSpeechActivity()
    {
        _lastSpeechActivityUtc = DateTime.UtcNow;
        IsReading = true;
    }

    private void OnSpeechPauseTimerTick(object? sender, EventArgs e)
    {
        if (_lastSpeechActivityUtc == DateTime.MinValue || !HasScript)
        {
            IsReading = false;
            return;
        }

        if ((DateTime.UtcNow - _lastSpeechActivityUtc).TotalMilliseconds > 550)
        {
            IsReading = false;
        }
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
            
            var metrics = CalculateMatchMetrics(textWords, segmentWords);
            // Favor segment coverage so recognition spanning boundaries still advances.
            double score = (metrics.Coverage * 0.70) + (metrics.IoU * 0.30);
            
            if (score > bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        if (bestIndex < 0) return;

        if (isFinal)
        {
            if (bestScore >= 0.42 && bestIndex >= CurrentSegmentIndex)
            {
                UpdateCurrentSegment(bestIndex);
                TentativeSegmentIndex = bestIndex;
                ResetCandidateTracking();
            }
            else
            {
                AddDiagnostic("sync", $"Final rejected idx={bestIndex} score={bestScore:F2}");
            }
            return;
        }

        if (bestScore < 0.36)
        {
            return;
        }

        int cappedIndex;
        if (CurrentSegmentIndex < 0)
        {
            cappedIndex = bestIndex;
        }
        else
        {
            cappedIndex = Math.Min(bestIndex, CurrentSegmentIndex + 1);
        }

        if (cappedIndex < CurrentSegmentIndex)
        {
            return;
        }

        CandidateSegmentIndex = cappedIndex;
        TentativeSegmentIndex = cappedIndex;

        var now = DateTime.UtcNow;
        if (_lastCandidateIndex != cappedIndex)
        {
            _lastCandidateIndex = cappedIndex;
            _candidateHitCount = 1;
            _candidateFirstSeenUtc = now;
        }
        else
        {
            _candidateHitCount++;
        }

        AddDiagnostic("sync", $"Hyp idx={cappedIndex} score={bestScore:F2} hits={_candidateHitCount}");

        var dwellMs = (now - _candidateFirstSeenUtc).TotalMilliseconds;
        var isNextSegment = cappedIndex == CurrentSegmentIndex + 1;
        var canCommitStart = CurrentSegmentIndex < 0 && cappedIndex == 0;
        if ((isNextSegment || canCommitStart) && _candidateHitCount >= 2 && dwellMs >= 90)
        {
            UpdateCurrentSegment(cappedIndex);
            AddDiagnostic("sync", $"Committed from hypothesis idx={cappedIndex}");
            ResetCandidateTracking();
        }
    }

    private void ResetCandidateTracking()
    {
        _lastCandidateIndex = -1;
        _candidateHitCount = 0;
        _candidateFirstSeenUtc = DateTime.MinValue;
        CandidateSegmentIndex = CurrentSegmentIndex;
    }

    private static int GetAdaptiveChunkSize(int wordCount)
    {
        if (wordCount <= 12) return 6;
        if (wordCount <= 24) return 8;
        return 10;
    }

    private static IEnumerable<string> BuildReadableChunks(string[] words, int maxWords, int maxChars)
    {
        var current = new List<string>();

        foreach (var word in words)
        {
            var next = current.Count == 0 ? word : string.Join(" ", current) + " " + word;
            bool overWords = current.Count >= maxWords;
            bool overChars = next.Length > maxChars && current.Count >= 4;

            if (overWords || overChars)
            {
                yield return string.Join(" ", current);
                current.Clear();
            }

            current.Add(word);
        }

        if (current.Count > 0)
        {
            yield return string.Join(" ", current);
        }
    }

    private static string NormalizeAllowedCharacters(string text)
    {
        // Keep letters/numbers/whitespace and only . , ! ? punctuation.
        var normalized = Regex.Replace(text, @"[^\p{L}\p{N}\s\.,!\?]", " ");
        return Regex.Replace(normalized, @"\s+", " ").Trim();
    }

    private static string PreprocessScriptText(string text)
    {
        var cleaned = text;

        // Strip markdown-style links and bare URLs.
        cleaned = Regex.Replace(cleaned, @"\[[^\]]*\]\([^)]+\)", " ");
        cleaned = Regex.Replace(cleaned, @"https?://\S+", " ");

        // Strip citation markers like [1], [2], etc.
        cleaned = Regex.Replace(cleaned, @"\[\d+\]", " ");

        return cleaned;
    }

    private static string[] SplitIntoClauses(string text)
    {
        return Regex.Split(text, @"(?<=[.!?])\s+|(?<=,)\s+|(?:\n\n+)");
    }

    private static (double IoU, double Coverage) CalculateMatchMetrics(string[] heard, string[] segment)
    {
        if (segment.Length == 0) return (0, 0);

        var heardSet = heard.Select(w => w.ToLowerInvariant()).ToHashSet();
        var segmentSet = segment.Select(w => w.ToLowerInvariant()).ToHashSet();

        int intersection = heardSet.Intersect(segmentSet).Count();
        int union = heardSet.Union(segmentSet).Count();
        if (union == 0 || segmentSet.Count == 0) return (0, 0);

        var iou = (double)intersection / union;
        var coverage = (double)intersection / segmentSet.Count;
        return (iou, coverage);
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
        TentativeSegmentIndex = Math.Max(TentativeSegmentIndex, index);
        CandidateSegmentIndex = Math.Max(CandidateSegmentIndex, index);
        AddDiagnostic("sync", $"Segment -> {index}");
        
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
        text = PreprocessScriptText(text);
        text = NormalizeAllowedCharacters(text);
        
        // Split on sentence boundaries, clauses, and explicit line breaks.
        var rawSegments = SplitIntoClauses(text);
        
        Segments.Clear();
        foreach (var raw in rawSegments)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length <= 1) continue;

            // Remove formatting artifacts
            trimmed = Regex.Replace(trimmed, @"\s+", " "); // Collapse multiple spaces
            
            var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var chunkSize = GetAdaptiveChunkSize(words.Length);
            if (words.Length > 0)
            {
                foreach (var chunk in BuildReadableChunks(words, chunkSize, 42))
                {
                    if (chunk.Length > 2)
                    {
                        Segments.Add(new ScriptSegment(chunk));
                    }
                }
            }
        }
        
        HasScript = Segments.Count > 0;
        CurrentSegmentIndex = -1;
        TentativeSegmentIndex = -1;
        CandidateSegmentIndex = -1;
        ResetCandidateTracking();
        _wpmSamples.Clear();
        CurrentWpm = 0;
        IsReading = false;
        AddDiagnostic("script", $"Parsed segments: {Segments.Count}");
    }

    private void UpdateGrammar()
    {
        if (_speechEngine is null || _grammarUpdateTimer is null)
        {
            return;
        }

        // Debounce grammar rebuilds to avoid thrashing while text is changing.
        _grammarUpdateTimer.Stop();
        _grammarUpdateTimer.Start();
    }

    private void OnGrammarUpdateTimerTick(object? sender, EventArgs e)
    {
        _grammarUpdateTimer?.Stop();

        if (_speechEngine is null || Segments.Count == 0)
        {
            return;
        }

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
                TryStartRecognition();
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Grammar Error: {ex.Message}";
            AddDiagnostic("speech", $"Grammar error: {ex.Message}");
        }
    }

    private void OnRecognitionWatchdogTick(object? sender, EventArgs e)
    {
        if (_speechEngine is null || !HasScript || _isDisposed)
        {
            return;
        }

        try
        {
            // RecognizeAsync throws InvalidOperationException when already running.
            _speechEngine.RecognizeAsync(RecognizeMode.Multiple);
            StatusMessage = "Recognition restarted (watchdog)";
            AddDiagnostic("speech", "Watchdog restart attempted");
        }
        catch (InvalidOperationException)
        {
            // Healthy state: recognition is already running.
        }
        catch (Exception ex)
        {
            AddDiagnostic("speech", $"Watchdog error: {ex.Message}");
        }
    }

    private void TryStartRecognition()
    {
        if (_speechEngine is null)
        {
            return;
        }

        try
        {
            _speechEngine.RecognizeAsync(RecognizeMode.Multiple);
        }
        catch (InvalidOperationException)
        {
            // Ignore when recognition is already active.
        }
    }

    private string CleanForSpeech(string text)
    {
        var cleaned = Regex.Replace(text, @"\(.*?\)", "");
        cleaned = NormalizeAllowedCharacters(cleaned);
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
                AddDiagnostic("script", $"Loaded: {Path.GetFileName(openFileDialog.FileName)}");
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
            AddDiagnostic("script", "Pasted script from clipboard");
        }
    }

    [RelayCommand]
    private void SetFontSize(string size)
    {
        if (int.TryParse(size, out var newSize))
        {
            CurrentFontSize = newSize;
            AddDiagnostic("style", $"Font size -> {newSize}");
        }
    }

    [RelayCommand]
    private void SetOpacity(string opacity)
    {
        if (double.TryParse(opacity, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var newOpacity))
        {
            BackgroundOpacity = Math.Clamp(newOpacity, 0.15, 1.0);
            AddDiagnostic("style", $"Background opacity -> {BackgroundOpacity:F2}");
        }
    }

    [RelayCommand]
    private void SetFontFamily(string familyName)
    {
        if (!string.IsNullOrWhiteSpace(familyName))
        {
            SelectedFontFamily = familyName;
            AddDiagnostic("style", $"Font family -> {familyName}");
        }
    }

    [RelayCommand]
    private void ChooseTextColor()
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            TextColorHex = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
            AddDiagnostic("style", $"Text color -> {TextColorHex}");
        }
    }

    [RelayCommand]
    private void ChooseFont()
    {
        using var dialog = new System.Windows.Forms.FontDialog
        {
            ShowColor = false,
            Font = new System.Drawing.Font(SelectedFontFamily, CurrentFontSize)
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && dialog.Font != null)
        {
            SelectedFontFamily = dialog.Font.FontFamily.Name;
            CurrentFontSize = Math.Clamp((int)Math.Round(dialog.Font.Size), 14, 64);
            AddDiagnostic("style", $"Custom font -> {SelectedFontFamily} {CurrentFontSize}");
        }
    }

    [RelayCommand]
    private void ApplyThemePreset(string preset)
    {
        switch (preset?.ToLowerInvariant())
        {
            case "studio-dark":
                SelectedFontFamily = "Segoe UI";
                TextColorHex = "#FFFFFFFF";
                CompletedTextColorHex = "#66FFFFFF";
                BackgroundOpacity = 0.72;
                break;
            case "high-contrast":
                SelectedFontFamily = "Segoe UI Semibold";
                TextColorHex = "#FFFDFDFD";
                CompletedTextColorHex = "#99C8C8C8";
                BackgroundOpacity = 0.88;
                break;
            case "warm-paper":
                SelectedFontFamily = "Georgia";
                TextColorHex = "#FFF6E8CC";
                CompletedTextColorHex = "#99CDBFA7";
                BackgroundOpacity = 0.78;
                break;
        }

        RefreshVisualStyles();
        AddDiagnostic("style", $"Preset -> {preset}");
    }

    [RelayCommand]
    private void StartCalibration()
    {
        if (IsCalibrating) return;

        _calibrationSamples.Clear();
        IsCalibrating = true;
        StatusMessage = "Calibration started: read naturally for 20 seconds.";
        AddDiagnostic("calibration", "Started (20s)");

        _calibrationTimer?.Stop();
        _calibrationTimer?.Start();
    }

    [RelayCommand]
    private void CancelCalibration()
    {
        if (!IsCalibrating) return;

        _calibrationTimer?.Stop();
        IsCalibrating = false;
        StatusMessage = "Calibration canceled.";
        AddDiagnostic("calibration", "Canceled");
    }

    private void CompleteCalibration()
    {
        if (!IsCalibrating) return;

        IsCalibrating = false;
        if (_calibrationSamples.Count >= 3)
        {
            var sorted = _calibrationSamples.OrderBy(x => x).ToList();
            int mid = sorted.Count / 2;
            BaselineWpm = sorted.Count % 2 == 0
                ? (sorted[mid - 1] + sorted[mid]) / 2.0
                : sorted[mid];
            StatusMessage = $"Calibration complete. Baseline {Math.Round(BaselineWpm)} WPM.";
            AddDiagnostic("calibration", $"Complete baseline {Math.Round(BaselineWpm)} WPM");
        }
        else if (CurrentWpm > 0)
        {
            BaselineWpm = CurrentWpm;
            StatusMessage = $"Calibration complete. Baseline {Math.Round(BaselineWpm)} WPM.";
            AddDiagnostic("calibration", $"Fallback baseline {Math.Round(BaselineWpm)} WPM");
        }
        else
        {
            StatusMessage = "Calibration complete, but not enough speech data. Using previous baseline.";
            AddDiagnostic("calibration", "Completed with insufficient data");
        }

        PersistSettings();
    }

    private void OnCalibrationTimerTick(object? sender, EventArgs e)
    {
        _calibrationTimer?.Stop();
        CompleteCalibration();
    }

    [RelayCommand]
    private void ResetScript()
    {
        UpdateCurrentSegment(-1);
        TentativeSegmentIndex = -1;
        CandidateSegmentIndex = -1;
        ResetCandidateTracking();
        _wpmSamples.Clear();
        CurrentWpm = 0;
        StatusMessage = "Script Reset - Ready";
        AddDiagnostic("script", "Script reset");
    }

    [RelayCommand]
    private void ExitApplication()
    {
        System.Windows.Application.Current.Shutdown();
    }

    [RelayCommand]
    private void ToggleDiagnostics()
    {
        IsDiagnosticsVisible = !IsDiagnosticsVisible;
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return;

            var json = File.ReadAllText(_settingsPath);
            var settings = JsonSerializer.Deserialize<UserSettings>(json);
            if (settings is null) return;

            _isLoadingSettings = true;
            IslandExpandedWidth = Math.Clamp(settings.IslandExpandedWidth, 260, 1400);
            CurrentFontSize = Math.Clamp(settings.CurrentFontSize, 14, 64);
            BackgroundOpacity = Math.Clamp(settings.BackgroundOpacity, 0.15, 1.0);
            SelectedFontFamily = string.IsNullOrWhiteSpace(settings.SelectedFontFamily) ? "Segoe UI" : settings.SelectedFontFamily;
            TextColorHex = string.IsNullOrWhiteSpace(settings.TextColorHex) ? "#FFFFFFFF" : settings.TextColorHex;
            CompletedTextColorHex = string.IsNullOrWhiteSpace(settings.CompletedTextColorHex) ? "#66FFFFFF" : settings.CompletedTextColorHex;
            BaselineWpm = Math.Clamp(settings.BaselineWpm <= 0 ? 130 : settings.BaselineWpm, 80, 190);
            AdaptiveSpeedEnabled = settings.AdaptiveSpeedEnabled;
            IsDiagnosticsVisible = settings.IsDiagnosticsVisible;
        }
        catch
        {
            // Keep defaults when settings fail to load.
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void PersistSettings()
    {
        if (_isLoadingSettings) return;

        try
        {
            var directory = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var settings = new UserSettings
            {
                IslandExpandedWidth = IslandExpandedWidth,
                CurrentFontSize = CurrentFontSize,
                BackgroundOpacity = BackgroundOpacity,
                SelectedFontFamily = SelectedFontFamily,
                TextColorHex = TextColorHex,
                CompletedTextColorHex = CompletedTextColorHex,
                BaselineWpm = BaselineWpm,
                AdaptiveSpeedEnabled = AdaptiveSpeedEnabled,
                IsDiagnosticsVisible = IsDiagnosticsVisible
            };

            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Best effort persistence.
        }
    }

    private void RefreshVisualStyles()
    {
        TextBrush = CreateBrush(TextColorHex, Colors.White);
        CompletedTextBrush = CreateBrush(CompletedTextColorHex, System.Windows.Media.Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));

        var opacityByte = (byte)Math.Round(Math.Clamp(BackgroundOpacity, 0.15, 1.0) * 255);
        PillBackgroundBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(opacityByte, 0x11, 0x11, 0x11));
    }

    private static SolidColorBrush CreateBrush(string hex, System.Windows.Media.Color fallback)
    {
        try
        {
            var colorObj = System.Windows.Media.ColorConverter.ConvertFromString(hex);
            if (colorObj is System.Windows.Media.Color color)
            {
                return new SolidColorBrush(color);
            }
        }
        catch
        {
        }

        return new SolidColorBrush(fallback);
    }

    partial void OnIslandExpandedWidthChanged(double value) => PersistSettings();
    partial void OnCurrentFontSizeChanged(int value) => PersistSettings();
    partial void OnSelectedFontFamilyChanged(string value) => PersistSettings();
    partial void OnTextColorHexChanged(string value)
    {
        RefreshVisualStyles();
        PersistSettings();
    }

    partial void OnCompletedTextColorHexChanged(string value)
    {
        RefreshVisualStyles();
        PersistSettings();
    }

    partial void OnBackgroundOpacityChanged(double value)
    {
        BackgroundOpacity = Math.Clamp(value, 0.15, 1.0);
        RefreshVisualStyles();
        PersistSettings();
    }

    partial void OnBaselineWpmChanged(double value) => PersistSettings();
    partial void OnAdaptiveSpeedEnabledChanged(bool value)
    {
        PersistSettings();
        AddDiagnostic("scroll", $"Adaptive speed {(value ? "enabled" : "disabled")}");
    }

    partial void OnIsReadingChanged(bool value)
    {
        AddDiagnostic("speech", value ? "Reading resumed" : "Paused on silence");
        if (!value)
        {
            TentativeSegmentIndex = CurrentSegmentIndex;
            CandidateSegmentIndex = CurrentSegmentIndex;
            ResetCandidateTracking();
        }
    }

    partial void OnIsHoverPausedChanged(bool value)
    {
        AddDiagnostic("scroll", value ? "Hover pause ON" : "Hover pause OFF");
    }

    partial void OnEdgeAttachmentStateChanged(EdgeAttachmentState value)
    {
        AddDiagnostic("window", $"Edge state -> {value}");
    }

    partial void OnIsDiagnosticsVisibleChanged(bool value)
    {
        PersistSettings();
        AddDiagnostic("diag", value ? "Overlay shown" : "Overlay hidden");
    }

    public void AddDiagnostic(string source, string message)
    {
        void Append()
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
            _diagnosticLines.Enqueue($"{timestamp} [{source}] {message}");
            while (_diagnosticLines.Count > 24)
            {
                _diagnosticLines.Dequeue();
            }

            DiagnosticsText = string.Join(Environment.NewLine, _diagnosticLines);
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess())
        {
            Append();
        }
        else
        {
            dispatcher.BeginInvoke((Action)Append);
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;

        if (_recognitionWatchdog is not null)
        {
            _recognitionWatchdog.Stop();
            _recognitionWatchdog.Tick -= OnRecognitionWatchdogTick;
            _recognitionWatchdog = null;
        }

        if (_grammarUpdateTimer is not null)
        {
            _grammarUpdateTimer.Stop();
            _grammarUpdateTimer.Tick -= OnGrammarUpdateTimerTick;
            _grammarUpdateTimer = null;
        }

        if (_speechPauseTimer is not null)
        {
            _speechPauseTimer.Stop();
            _speechPauseTimer.Tick -= OnSpeechPauseTimerTick;
            _speechPauseTimer = null;
        }

        if (_calibrationTimer is not null)
        {
            _calibrationTimer.Stop();
            _calibrationTimer.Tick -= OnCalibrationTimerTick;
            _calibrationTimer = null;
        }

        if (_speechEngine is not null)
        {
            _speechEngine.SpeechRecognized -= OnSpeechRecognized;
            _speechEngine.SpeechHypothesized -= OnSpeechHypothesized;
            _speechEngine.SpeechDetected -= OnSpeechDetected;
            _speechEngine.AudioLevelUpdated -= OnAudioLevelUpdated;

            try
            {
                _speechEngine.RecognizeAsyncCancel();
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                _speechEngine.RecognizeAsyncStop();
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                _speechEngine.SetInputToNull();
            }
            catch (InvalidOperationException)
            {
            }

            _speechEngine.Dispose();
        }

        PersistSettings();
        GC.SuppressFinalize(this);
    }

    private sealed class UserSettings
    {
        public double IslandExpandedWidth { get; set; } = 600;
        public int CurrentFontSize { get; set; } = 24;
        public double BackgroundOpacity { get; set; } = 0.5;
        public string SelectedFontFamily { get; set; } = "Segoe UI";
        public string TextColorHex { get; set; } = "#FFFFFFFF";
        public string CompletedTextColorHex { get; set; } = "#66FFFFFF";
        public double BaselineWpm { get; set; } = 130;
        public bool AdaptiveSpeedEnabled { get; set; } = true;
        public bool IsDiagnosticsVisible { get; set; } = true;
    }
}

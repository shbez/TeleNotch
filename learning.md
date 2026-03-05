# Learning Log

- .NET 10.0 SDK is available in this environment.
- Standard WPF project structure created using `dotnet new wpf`.
- Learned that setting `WS_EX_TRANSPARENT` on a WPF window makes all its elements (including buttons) click-through, effectively disabling mouse input for the entire application.
- To handle "Ghost Mode" toggling, a keyboard shortcut or a separate window is required to regain control once transparency is active.
- WPF's `WindowInteropHelper` is used to get the window handle (HWND) needed for Win32 API calls.
- `System.Windows.Clipboard` is the standard API for clipboard access in WPF, distinct from `System.Windows.Forms.Clipboard`.
- `Microsoft.Win32.OpenFileDialog` is the native WPF file dialog, preferred over `System.Windows.Forms.OpenFileDialog` to avoid adding WinForms dependencies.
- `CommunityToolkit.Mvvm` simplifies MVVM implementation in WPF through source generators (`[ObservableProperty]`).
- The `System.Speech` engine runs on a background thread; however, WPF data binding via `INotifyPropertyChanged` (or `ObservableObject`) handles the cross-thread UI updates automatically.
- Rebuilding `Grammar` from text segments is more effective for script matching than using a generic dictation grammar.
- Using `DispatcherPriority.Background` (or `System.Windows.Threading.DispatcherPriority.Background`) in `Dispatcher.BeginInvoke` is crucial for scrolling logic that depends on `ItemContainerGenerator`, as it ensures the UI has finished generating and laying out elements before position calculations occur.
- Manual mouse wheel scrolling can be restored to a `ScrollViewer` with `VerticalScrollBarVisibility="Hidden"` by handling the `PreviewMouseWheel` event and manually adjusting the `VerticalOffset`.
- Regular Expressions are highly effective for "cleaning" script text for the speech engine, such as removing stage directions in parentheses `\(.*?\)`.
- High-confidence speech recognition works best when the `Grammar` is limited to specific expected phrases (choices) rather than a free-flowing dictation.
- Windows 11 `DwmSetWindowAttribute` (attribute 38) allows enabling system backdrops like Mica or Acrylic on WPF windows, but it requires the window background to be `Transparent` and `AllowsTransparency` to be `True`.
- Animating a WPF Window's `Height` and `Width` simultaneously can cause stuttering if the content layout is complex; using `DispatcherPriority.Background` for layout-dependent logic helps mitigate this.
- Centering a window during a width animation can be achieved by subscribing to the `CurrentTimeInvalidated` or `Changed` event of the `DoubleAnimation` and recalculating `this.Left`.
- `SetWindowDisplayAffinity` with `WDA_EXCLUDEFROMCAPTURE` (0x00000011) can be used to make a window invisible to screen capture tools (Zoom, Teams, OBS) while remaining visible to the user.
- WPF's `MultiDataTrigger` combined with `Storyboard` animations allows for complex UI state transitions (like Zen Mode fading) directly in XAML.
- Custom `AnimationTimeline` implementations (e.g., `CornerRadiusAnimation`) are necessary when you need to animate properties that are not `DependencyProperty` themselves but are part of a non-primitive struct like `CornerRadius`.
- `DoubleAnimation` will throw a `System.InvalidOperationException` if the `From` or `To` values are `NaN`, which often happens if `Width` or `Height` are set to `Auto` or managed by bindings. Using `ActualWidth`/`ActualHeight` as a fallback for the `From` value prevents this crash.
- When using both `System.Windows` and `System.Windows.Forms` namespaces, ambiguous references for types like `Point` and `MouseEventArgs` must be resolved using fully qualified names.
- Splitting script text into smaller, fixed-word chunks (e.g., 6 words) after initial sentence splitting results in a much more granular and natural-feeling scrolling experience.
- Accumulating mouse wheel deltas into a target offset variable and animating to that target (rather than setting it directly) creates a "fluid" manual scrolling feel that matches programmatic scrolling.

- RecognitionResult.Audio.Duration is the correct property for calculating WPM in System.Speech, not properties on RecognizedWordUnit or phrase-level AudioDuration directly.
- WPM calculation via wall-clock timing between recognition events often includes engine latency and silence, leading to depressed WPM counts (30-50 range). Using (WordCount / (LastWord.AudioPosition + Duration - FirstWord.AudioPosition)) or phrase-level Audio.Duration yields the true speaking pace (120-160 range).
- CompositionTarget.Rendering is superior to DispatcherTimer or DoubleAnimation for sub-pixel smooth scrolling, as it provides frame-synced, continuous velocity-based movement.
- Programmatic scrolling should be suspended (e.g., for 500ms) after a PreviewMouseWheel event to prevent "fighting" between the user's manual adjustments and the automated scroll.
- Script parsing should split long sentences into smaller, fixed-word chunks (approx 6 words) to provide a much more granular and natural-feeling scrolling experience.
- UI elements like WPM/Waveform indicators should be conditionally visible based on the presence of a script (HasScript) to keep the "Pill Overlay" clean when idle.

- System.Windows.Forms.ContextMenuStrip remains the most reliable way to create complex tray menus in WPF when using NotifyIcon.
- Subscribing to the Opening event of a tray ContextMenuStrip is the best practice for synchronizing checkable states (like Ghost/Stealth/Zen modes) immediately before the user sees the menu.
- System.Drawing.Icon.ExtractAssociatedIcon allows a packaged application to use its own branding for the tray icon without needing separate .ico resource management.

### Robust Speech & Smooth Scrolling Improvements
- **Intersection-Based Similarity:** For fuzzy script matching, an intersection-over-union word count (heard vs. segment) is more reliable than `string.Contains` or Levenshtein distance for short, noisy audio phrases.
- **Median Filter for WPM:** A 12-sample median filter is significantly more robust against "bursty" recognition outliers than a simple moving average, providing a rock-steady WPM display even during pauses or stutters.
- **Exponential Velocity Smoothing:** Updating current velocity using a simple `(current * (1 - alpha) + target * alpha)` filter on every frame eliminates jerky movements and creates a much more "organic" scrolling feel.
- **Damped Spring Model:** Treating the distance to the eye-line target as a spring (Force = error * k) and adding it to the base WPM-derived velocity allows the teleprompter to smoothly "catch up" without oscillating.
- **Debounced Grammar Updates:** Rebuilding the `Grammar` choices object is an expensive operation that can cause UI thread micro-stutters. Debouncing these updates (e.g., 200ms) ensuring the engine only reloads once the user has finished a speaking burst.
- **Recognition Watchdog:** The `System.Speech` engine can occasionally enter a silent "Stopped" state without throwing exceptions. A simple 5-second watchdog timer that attempts to call `RecognizeAsync(Multiple)` and catches `InvalidOperationException` (if already running) is an effective recovery pattern.
- **Namespace Ambiguity:** When using both `System.Drawing` (for icons) and `System.Windows.Media` (for WPF), types like `Brushes` must be fully qualified to avoid build errors in multi-targeted or interop projects.

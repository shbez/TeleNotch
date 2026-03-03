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

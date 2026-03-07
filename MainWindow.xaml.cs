using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NativeTele;

public partial class MainWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const uint WDA_NONE = 0x00000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
    private const double AttachThreshold = 8.0;
    private const double DetachedCornerRadius = 30.0;
    private const double AttachedTopCornerRadius = 6.0;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    private readonly System.Windows.Threading.DispatcherTimer? _settingsTimer;
    private readonly System.Windows.Threading.DispatcherTimer? _collapseTimer;
    private System.Windows.Forms.NotifyIcon? _notifyIcon;
    private double _targetManualOffset = 0;
    private double _scrollTargetOffset = 0;
    private double _manualImpulseVelocity = 0;

    private double _currentVelocity = 0; // px/sec
    private double _smoothedAdaptiveWpm = 130;
    private DateTime _lastUpdateTime = DateTime.Now;
    private DateTime _lastManualScrollTime = DateTime.MinValue;
    private bool _isVelocityScrollingEnabled = true;

    private bool _isResizing;
    private System.Windows.Point _resizeStartPoint;
    private double _startWidth;
    private bool _isLeftResize;

    public MainWindow()
    {
        try
        {
            InitializeComponent();
            SetupTrayIcon();
            
            var viewModel = new MainViewModel();
            this.DataContext = viewModel;
            
            this.KeyDown += MainWindow_KeyDown;
            this.Closed += MainWindow_Closed;
            this.PreviewMouseWheel += MainWindow_PreviewMouseWheel;
            
            CompositionTarget.Rendering += OnRendering;

            this.LocationChanged += (s, e) =>
            {
                UpdateEdgeAttachmentState();
                UpdatePillInsets();
                AnimateIsland(viewModel.IsExpanded);
            };

            this.MouseEnter += (s, e) => 
            {
                if (viewModel.IsGhostMode) return;
                _collapseTimer?.Stop();
                viewModel.IsExpanded = true; 
            };
            this.MouseLeave += (s, e) => 
            { 
                if (viewModel.IsGhostMode) return;
                _collapseTimer?.Start();
                
                viewModel.IsSettingsVisible = false;
                _settingsTimer?.Stop();
            };

            this.MouseMove += (s, e) =>
            {
                if (viewModel.IsGhostMode) return;
                if (viewModel.IsSettingsVisible) return;
                
                _settingsTimer?.Stop();
                if (viewModel.IsExpanded) _settingsTimer?.Start();
            };

            _settingsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _settingsTimer.Tick += (s, e) =>
            {
                if (viewModel.IsExpanded) viewModel.IsSettingsVisible = true;
                _settingsTimer.Stop();
            };

            _collapseTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _collapseTimer.Tick += (s, e) =>
            {
                if (viewModel.AudioLevel <= 3 && !this.IsMouseOver)
                {
                    viewModel.IsExpanded = false;
                }
                _collapseTimer.Stop();
            };

            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            viewModel.AddDiagnostic("window", "Main window initialized");

            CenterWindowOnTop();
            UpdateEdgeAttachmentState();
            UpdatePillInsets();
            _smoothedAdaptiveWpm = viewModel.BaselineWpm;
            _scrollTargetOffset = 0;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Startup Error: {ex.Message}\n{ex.StackTrace}", "Critical Error", MessageBoxButton.OK, MessageBoxImage.Error);
            System.Windows.Application.Current.Shutdown();
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.IsExpanded || !_isVelocityScrollingEnabled) return;

        var now = DateTime.Now;
        var dt = Math.Min((now - _lastUpdateTime).TotalSeconds, 0.033); // Cap at 30ms
        _lastUpdateTime = now;
        var currentOffset = ScriptScrollViewer.VerticalOffset;
        var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);

        _scrollTargetOffset = Math.Clamp(_scrollTargetOffset, 0, maxOffset);

        if (Math.Abs(_manualImpulseVelocity) > 1)
        {
            _scrollTargetOffset += _manualImpulseVelocity * dt;
            _manualImpulseVelocity *= Math.Pow(0.86, dt * 60.0);
            _scrollTargetOffset = Math.Clamp(_scrollTargetOffset, 0, maxOffset);
        }

        var manualSuppressed = (now - _lastManualScrollTime).TotalMilliseconds < 500;

        var measuredWpm = vm.CurrentWpm > 0 ? vm.CurrentWpm : vm.BaselineWpm;
        var adaptiveTargetWpm = measuredWpm;
        if (vm.AdaptiveSpeedEnabled)
        {
            var lowerBound = vm.BaselineWpm * 0.70;
            var upperBound = vm.BaselineWpm * 1.35;
            adaptiveTargetWpm = vm.BaselineWpm + ((measuredWpm - vm.BaselineWpm) * 0.85);
            adaptiveTargetWpm = Math.Clamp(adaptiveTargetWpm, lowerBound, upperBound);

            var maxDeltaPerSecond = 35.0;
            var maxStep = maxDeltaPerSecond * dt;
            var delta = adaptiveTargetWpm - _smoothedAdaptiveWpm;
            _smoothedAdaptiveWpm += Math.Clamp(delta, -maxStep, maxStep);
        }
        else
        {
            _smoothedAdaptiveWpm = measuredWpm;
        }

        double desiredVoiceVelocity = 0;
        if (!manualSuppressed && vm.IsReading && vm.HasScript)
        {
            double pxPerWord = (vm.CurrentFontSize / 24.0) * 12.0;
            var effectiveWpm = vm.AdaptiveSpeedEnabled ? _smoothedAdaptiveWpm : measuredWpm;
            desiredVoiceVelocity = (effectiveWpm / 60.0) * pxPerWord;

            var trackingIndex = vm.CurrentSegmentIndex;
            if (trackingIndex >= 0 && trackingIndex < vm.Segments.Count)
            {
                try
                {
                    var container = ScriptList.ItemContainerGenerator.ContainerFromIndex(trackingIndex) as FrameworkElement;
                    if (container != null)
                    {
                        var transform = container.TransformToVisual(ScriptList);
                        var position = transform.Transform(new System.Windows.Point(0, 0));
                        double eyeLineBuffer = 62;
                        double anchorOffset = position.Y - eyeLineBuffer;
                        anchorOffset = Math.Clamp(anchorOffset, 0, maxOffset);
                        _scrollTargetOffset = _scrollTargetOffset + ((anchorOffset - _scrollTargetOffset) * 0.18);
                    }
                }
                catch { }
            }

            _scrollTargetOffset += desiredVoiceVelocity * dt * 0.30;
            _scrollTargetOffset = Math.Clamp(_scrollTargetOffset, 0, maxOffset);
        }

        // Single-controller follow: one target offset, one velocity state.
        double positionError = _scrollTargetOffset - currentOffset;
        double stiffness = 32.0;
        double damping = 12.0;
        _currentVelocity += positionError * stiffness * dt;
        _currentVelocity *= Math.Exp(-damping * dt);
        if (manualSuppressed)
        {
            _currentVelocity *= 0.92;
        }

        if (Math.Abs(_currentVelocity) > 0.5)
        {
            double newOffset = currentOffset + (_currentVelocity * dt);
            newOffset = Math.Max(0, Math.Min(newOffset, maxOffset));
            
            ScriptScrollViewer.ScrollToVerticalOffset(newOffset);
        }
    }

    private void SetupTrayIcon()
    {
        try
        {
            _notifyIcon = new System.Windows.Forms.NotifyIcon();
            
            try
            {
                var mainModule = System.Diagnostics.Process.GetCurrentProcess().MainModule;
                if (mainModule?.FileName != null)
                {
                    _notifyIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(mainModule.FileName);
                }
            }
            catch 
            {
                _notifyIcon.Icon = System.Drawing.SystemIcons.Application;
            }

            _notifyIcon.Visible = true;
            _notifyIcon.Text = "Native Teleprompter";

            var contextMenu = new System.Windows.Forms.ContextMenuStrip();
            
            var ghostItem = new System.Windows.Forms.ToolStripMenuItem("Ghost Mode (Click-Through)");
            ghostItem.Click += (s, e) => { if (DataContext is MainViewModel vm) vm.IsGhostMode = !vm.IsGhostMode; };
            contextMenu.Items.Add(ghostItem);

            var stealthItem = new System.Windows.Forms.ToolStripMenuItem("Stealth Mode (Screen Protection)");
            stealthItem.Click += (s, e) => { if (DataContext is MainViewModel vm) vm.IsStealthMode = !vm.IsStealthMode; };
            contextMenu.Items.Add(stealthItem);

            var zenItem = new System.Windows.Forms.ToolStripMenuItem("Zen Mode (Minimalist UI)");
            zenItem.Click += (s, e) => { if (DataContext is MainViewModel vm) vm.IsZenMode = !vm.IsZenMode; };
            contextMenu.Items.Add(zenItem);

            contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());

            var adaptiveItem = new System.Windows.Forms.ToolStripMenuItem("Adaptive Speed");
            adaptiveItem.Click += (s, e) =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.AdaptiveSpeedEnabled = !vm.AdaptiveSpeedEnabled;
                }
            };
            contextMenu.Items.Add(adaptiveItem);

            var calibrateItem = new System.Windows.Forms.ToolStripMenuItem("Recalibrate Voice Pace");
            calibrateItem.Click += (s, e) =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.StartCalibrationCommand.Execute(null);
                }
            };
            contextMenu.Items.Add(calibrateItem);

            var opacityMenu = new System.Windows.Forms.ToolStripMenuItem("Background Opacity");
            opacityMenu.DropDownItems.Add("25%", null, (s, e) => SetBackgroundOpacity(0.25));
            opacityMenu.DropDownItems.Add("50%", null, (s, e) => SetBackgroundOpacity(0.5));
            opacityMenu.DropDownItems.Add("75%", null, (s, e) => SetBackgroundOpacity(0.75));
            opacityMenu.DropDownItems.Add("100%", null, (s, e) => SetBackgroundOpacity(1.0));
            contextMenu.Items.Add(opacityMenu);

            var diagnosticsItem = new System.Windows.Forms.ToolStripMenuItem("Diagnostics Overlay");
            diagnosticsItem.Click += (s, e) =>
            {
                if (DataContext is MainViewModel vm)
                {
                    vm.ToggleDiagnosticsCommand.Execute(null);
                }
            };
            contextMenu.Items.Add(diagnosticsItem);

            contextMenu.Opening += (s, e) => {
                if (DataContext is MainViewModel vm) {
                    ghostItem.Checked = vm.IsGhostMode;
                    stealthItem.Checked = vm.IsStealthMode;
                    zenItem.Checked = vm.IsZenMode;
                    adaptiveItem.Checked = vm.AdaptiveSpeedEnabled;
                    diagnosticsItem.Checked = vm.IsDiagnosticsVisible;
                }
            };

            contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            contextMenu.Items.Add("Exit Application", null, (s, e) => System.Windows.Application.Current.Shutdown());

            _notifyIcon.ContextMenuStrip = contextMenu;
            _notifyIcon.DoubleClick += (s, e) => 
            {
                this.Show();
                this.WindowState = WindowState.Normal;
                this.Activate();
            };
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Tray Icon Error: {ex.Message}");
        }
    }

    private void CenterWindowOnTop()
    {
        var screenWidth = SystemParameters.PrimaryScreenWidth;
        this.Left = (screenWidth - this.Width) / 2;
        this.Top = 0;
    }

    private void SetBackgroundOpacity(double value)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.SetOpacityCommand.Execute(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private void UpdateEdgeAttachmentState()
    {
        if (DataContext is not MainViewModel vm) return;
        vm.EdgeAttachmentState = this.Top <= AttachThreshold
            ? EdgeAttachmentState.AttachedTop
            : EdgeAttachmentState.Detached;
    }

    private void UpdatePillInsets()
    {
        if (DataContext is not MainViewModel vm) return;

        MainPillBorder.Margin = vm.EdgeAttachmentState == EdgeAttachmentState.AttachedTop
            ? new Thickness(0, -5, 0, 0)
            : new Thickness(0, 0, 0, 0);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel viewModel) return;

        if (e.PropertyName == nameof(MainViewModel.IsGhostMode))
        {
            SetGhostMode(viewModel.IsGhostMode);
        }

        if (e.PropertyName == nameof(MainViewModel.IsStealthMode))
        {
            SetStealthMode(viewModel.IsStealthMode);
        }

        if (e.PropertyName == nameof(MainViewModel.AudioLevel))
        {
            if (viewModel.AudioLevel > 1) // Lower threshold to catch soft speech
            {
                _collapseTimer?.Stop();
                if (!viewModel.IsExpanded) viewModel.IsExpanded = true;
            }
            else
            {
                // Quiet... if expanded and mouse not over, start timer to eventually collapse
                if (viewModel.IsExpanded && !this.IsMouseOver && !(_collapseTimer?.IsEnabled ?? false))
                {
                    _collapseTimer?.Start();
                }
            }
        }

        if (e.PropertyName == nameof(MainViewModel.StatusMessage))
        {
            // If we are hearing something (hypothesized), keep it expanded
            if (viewModel.StatusMessage.StartsWith("Hearing:"))
            {
                _collapseTimer?.Stop();
                if (!viewModel.IsExpanded) viewModel.IsExpanded = true;
            }
        }

        if (e.PropertyName == nameof(MainViewModel.CurrentSegmentIndex))
        {
            // When speech is detected (matching segment), ensure we are expanded
            if (viewModel.CurrentSegmentIndex != -1)
            {
                _collapseTimer?.Stop();
                viewModel.IsExpanded = true;
                ScrollToActiveSegment(viewModel.CurrentSegmentIndex);
            }
            else
            {
                ScriptScrollViewer.ScrollToTop();
                _scrollTargetOffset = 0;
                _targetManualOffset = 0;
                _manualImpulseVelocity = 0;
                _currentVelocity = 0;
            }
        }

        if (e.PropertyName == nameof(MainViewModel.ScriptText) || e.PropertyName == nameof(MainViewModel.Segments))
        {
            ScriptScrollViewer.ScrollToTop();
            _scrollTargetOffset = 0;
            _manualImpulseVelocity = 0;
            _currentVelocity = 0;
        }

        if (e.PropertyName == nameof(MainViewModel.IsExpanded))
        {
            AnimateIsland(viewModel.IsExpanded);
        }

        if (e.PropertyName == nameof(MainViewModel.IslandExpandedWidth))
        {
            AnimateIsland(viewModel.IsExpanded);
        }

        if (e.PropertyName == nameof(MainViewModel.IsCalibrating))
        {
            viewModel.AddDiagnostic("calibration", viewModel.IsCalibrating ? "Calibration UI active" : "Calibration UI inactive");
        }

        if (e.PropertyName == nameof(MainViewModel.EdgeAttachmentState))
        {
            UpdatePillInsets();
            AnimateIsland(viewModel.IsExpanded);
        }
    }

    private void AnimateIsland(bool expanded)
    {
        if (DataContext is not MainViewModel vm) return;

        double targetHeight = expanded ? 250 : 32; 
        double targetWidth = expanded ? vm.IslandExpandedWidth : 180;
        double targetRadius = expanded ? DetachedCornerRadius : 16;

        var detached = vm.EdgeAttachmentState == EdgeAttachmentState.Detached;
        double topRadius = detached ? targetRadius : AttachedTopCornerRadius;
        double bottomRadius = targetRadius;

        var duration = TimeSpan.FromMilliseconds(500);
        var easing = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseInOut };

        var currentHeight = double.IsNaN(MainPillBorder.Height) ? MainPillBorder.ActualHeight : MainPillBorder.Height;
        var currentWidth = double.IsNaN(MainPillBorder.Width) ? MainPillBorder.ActualWidth : MainPillBorder.Width;

        var hAnim = new DoubleAnimation 
        { 
            From = currentHeight,
            To = targetHeight, 
            Duration = duration, 
            EasingFunction = easing 
        };
        var wAnim = new DoubleAnimation 
        { 
            From = currentWidth,
            To = targetWidth, 
            Duration = duration, 
            EasingFunction = easing 
        };
        
        MainPillBorder.BeginAnimation(Border.HeightProperty, hAnim);
        MainPillBorder.BeginAnimation(Border.WidthProperty, wAnim);

        var rAnim = new CornerRadiusAnimation 
        { 
            To = new CornerRadius(topRadius, topRadius, bottomRadius, bottomRadius), 
            Duration = duration, 
            EasingFunction = easing 
        };
        MainPillBorder.BeginAnimation(Border.CornerRadiusProperty, rAnim);
    }

    private void ScrollToActiveSegment(int index)
    {
        if (index < 0 || index >= ScriptList.Items.Count) return;

        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                ScriptList.UpdateLayout();
                ScriptScrollViewer.UpdateLayout();

                var container = ScriptList.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (container is null) return;

                var transform = container.TransformToVisual(ScriptList);
                var position = transform.Transform(new System.Windows.Point(0, 0));

                var targetOffset = position.Y - 50;
                
                var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);
                targetOffset = Math.Max(0, Math.Min(targetOffset, maxOffset));

                if (DataContext is MainViewModel vm && vm.CurrentWpm > 0)
                {
                    double diff = Math.Abs(_scrollTargetOffset - targetOffset);
                    if (diff < 25) return;
                }

                _scrollTargetOffset = targetOffset;
                if (DataContext is MainViewModel vm2)
                {
                    vm2.AddDiagnostic("scroll", $"Target anchor -> {_scrollTargetOffset:F0}px");
                }
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Render);
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!e.Handled)
        {
            _lastManualScrollTime = DateTime.Now;

            if (Math.Abs(_targetManualOffset - ScriptScrollViewer.VerticalOffset) > 100)
                _targetManualOffset = ScriptScrollViewer.VerticalOffset;

            var scrollAmount = e.Delta > 0 ? -96 : 96; 
            _targetManualOffset += scrollAmount;
            
            var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);
            _targetManualOffset = Math.Max(0, Math.Min(_targetManualOffset, maxOffset));

            ScriptScrollViewer.ScrollToVerticalOffset(_targetManualOffset);
            _scrollTargetOffset = _targetManualOffset;
            _manualImpulseVelocity += (e.Delta > 0 ? -1 : 1) * 950;
            if (DataContext is MainViewModel vm)
            {
                vm.AddDiagnostic("scroll", $"Manual wheel direct -> {_targetManualOffset:F0}px");
            }
            e.Handled = true;
        }
    }

    private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel) return;

        switch (e.Key)
        {
            case Key.Escape:
                viewModel.IsGhostMode = false;
                break;
            case Key.G when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.IsGhostMode = !viewModel.IsGhostMode;
                viewModel.AddDiagnostic("input", $"Shortcut Ctrl+G -> Ghost {(viewModel.IsGhostMode ? "ON" : "OFF")}");
                e.Handled = true;
                break;
            case Key.S when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.IsStealthMode = !viewModel.IsStealthMode;
                viewModel.AddDiagnostic("input", $"Shortcut Ctrl+S -> Stealth {(viewModel.IsStealthMode ? "ON" : "OFF")}");
                e.Handled = true;
                break;
            case Key.R when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.ResetScriptCommand.Execute(null);
                viewModel.AddDiagnostic("input", "Shortcut Ctrl+R -> Reset");
                e.Handled = true;
                break;
            case Key.D when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.ToggleDiagnosticsCommand.Execute(null);
                viewModel.AddDiagnostic("input", "Shortcut Ctrl+D -> Toggle diagnostics");
                e.Handled = true;
                break;
            case Key.V when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.PasteScriptCommand.Execute(null);
                viewModel.AddDiagnostic("input", "Shortcut Ctrl+V -> Paste script");
                e.Handled = true;
                break;
            case Key.Up:
                ScriptScrollViewer.PageUp();
                _lastManualScrollTime = DateTime.Now;
                e.Handled = true;
                break;
            case Key.Down:
                ScriptScrollViewer.PageDown();
                _lastManualScrollTime = DateTime.Now;
                e.Handled = true;
                break;
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            if (DataContext is MainViewModel vm)
            {
                vm.AddDiagnostic("window", "Drag start");
            }
            this.DragMove();
            UpdateEdgeAttachmentState();
            if (DataContext is MainViewModel vm2)
            {
                vm2.AddDiagnostic("window", $"Drag end at Left={Left:F0}, Top={Top:F0}");
            }
        }
    }

    private void ResizeHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.IsExpanded) return;

        _isResizing = true;
        _resizeStartPoint = e.GetPosition(this);
        _startWidth = vm.IslandExpandedWidth;
        _isLeftResize = (sender == LeftResizeHandle);
        vm.AddDiagnostic("window", $"Resize start width={_startWidth:F0}");

        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        if (_isResizing && DataContext is MainViewModel vm)
        {
            var currentPoint = e.GetPosition(this);
            double diff = currentPoint.X - _resizeStartPoint.X;

            double newWidth;
            if (_isLeftResize)
                newWidth = _startWidth - (diff * 2);
            else
                newWidth = _startWidth + (diff * 2);

            var maxWidth = SystemParameters.PrimaryScreenWidth * 0.9;
            vm.IslandExpandedWidth = Math.Max(260, Math.Min(maxWidth, newWidth));
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_isResizing)
        {
            _isResizing = false;
            if (DataContext is MainViewModel vm)
            {
                vm.AddDiagnostic("window", $"Resize end width={vm.IslandExpandedWidth:F0}");
            }
            ReleaseMouseCapture();
        }
        base.OnMouseUp(e);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= OnRendering;

        if (DataContext is MainViewModel vm)
        {
            vm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _settingsTimer?.Stop();
        _collapseTimer?.Stop();

        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        if (DataContext is IDisposable disposable) disposable.Dispose();
    }

    private void SetGhostMode(bool enable)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

        if (enable)
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TRANSPARENT);
            this.Opacity = 0.85; 
        }
        else
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle & ~WS_EX_TRANSPARENT);
            this.Opacity = 1.0;
        }
    }

    private void SetStealthMode(bool enable)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowDisplayAffinity(hwnd, enable ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    private void MainPillBorder_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsHoverPaused = true;
            vm.AddDiagnostic("scroll", "Hover entered");
        }
    }

    private void MainPillBorder_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.IsHoverPaused = false;
            vm.AddDiagnostic("scroll", "Hover exited");
        }
    }
}

public class ScrollViewerAnimator : FrameworkElement
{
    private readonly ScrollViewer _scrollViewer;
    public static readonly DependencyProperty VerticalOffsetProperty =
        DependencyProperty.Register("VerticalOffset", typeof(double), typeof(ScrollViewerAnimator),
            new PropertyMetadata(0.0, (d, e) => ((ScrollViewerAnimator)d)._scrollViewer.ScrollToVerticalOffset((double)e.NewValue)));

    public ScrollViewerAnimator(ScrollViewer scrollViewer)
    {
        _scrollViewer = scrollViewer;
        VerticalOffset = scrollViewer.VerticalOffset;
    }

    public double VerticalOffset
    {
        get => (double)GetValue(VerticalOffsetProperty);
        set => SetValue(VerticalOffsetProperty, value);
    }
}

public class CornerRadiusAnimation : AnimationTimeline
{
    public override Type TargetPropertyType => typeof(CornerRadius);

    public CornerRadius? From
    {
        get => (CornerRadius?)GetValue(FromProperty);
        set => SetValue(FromProperty, value);
    }
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register("From", typeof(CornerRadius?), typeof(CornerRadiusAnimation));

    public CornerRadius? To
    {
        get => (CornerRadius?)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register("To", typeof(CornerRadius?), typeof(CornerRadiusAnimation));

    public IEasingFunction EasingFunction
    {
        get => (IEasingFunction)GetValue(EasingFunctionProperty);
        set => SetValue(EasingFunctionProperty, value);
    }
    public static readonly DependencyProperty EasingFunctionProperty = DependencyProperty.Register("EasingFunction", typeof(IEasingFunction), typeof(CornerRadiusAnimation));

    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        double progress = animationClock.CurrentProgress ?? 0;
        if (EasingFunction != null) progress = EasingFunction.Ease(progress);

        CornerRadius from = From ?? (CornerRadius)defaultOriginValue;
        CornerRadius to = To ?? (CornerRadius)defaultDestinationValue;

        return new CornerRadius(
            from.TopLeft + (to.TopLeft - from.TopLeft) * progress,
            from.TopRight + (to.TopRight - from.TopRight) * progress,
            from.BottomRight + (to.BottomRight - from.BottomRight) * progress,
            from.BottomLeft + (to.BottomLeft - from.BottomLeft) * progress);
    }
}

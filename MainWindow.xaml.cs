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

    private double _currentVelocity = 0; // px/sec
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

            this.LocationChanged += (s, e) => AnimateIsland(viewModel.IsExpanded);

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

            CenterWindowOnTop();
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

        if ((now - _lastManualScrollTime).TotalMilliseconds < 500)
        {
            _currentVelocity *= 0.9; // Smooth decay instead of hard stop
            return;
        }

        double targetVelocity = 0;
        if (vm.CurrentWpm > 0 && vm.IsReading)
        {
            double pxPerWord = (vm.CurrentFontSize / 24.0) * 12.0;
            targetVelocity = (vm.CurrentWpm / 60.0) * pxPerWord;

            if (vm.CurrentSegmentIndex >= 0)
            {
                try
                {
                    var container = ScriptList.ItemContainerGenerator.ContainerFromIndex(vm.CurrentSegmentIndex) as FrameworkElement;
                    if (container != null)
                    {
                        var transform = container.TransformToVisual(ScriptList);
                        var position = transform.Transform(new System.Windows.Point(0, 0));
                        var currentOffset = ScriptScrollViewer.VerticalOffset;
                        
                        var segment = vm.Segments[vm.CurrentSegmentIndex];
                        double eyeLineBuffer = segment.IsActive ? 55 : 85;
                        double eyeLinePosition = position.Y - eyeLineBuffer;
                        double error = eyeLinePosition - currentOffset;
                        
                        // Damped spring model for smooth correction
                        if (Math.Abs(error) > 2)
                        {
                            double dampingFactor = 0.25; // Tunable smoothness
                            targetVelocity += error * dampingFactor;
                        }
                    }
                }
                catch { }
            }
        }

        // Exponential smoothing for velocity (not linear)
        double alpha = 0.15; // Lower = smoother but slower response
        _currentVelocity = _currentVelocity * (1 - alpha) + targetVelocity * alpha;

        if (Math.Abs(_currentVelocity) > 0.5)
        {
            double newOffset = ScriptScrollViewer.VerticalOffset + (_currentVelocity * dt);
            var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);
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

            contextMenu.Opening += (s, e) => {
                if (DataContext is MainViewModel vm) {
                    ghostItem.Checked = vm.IsGhostMode;
                    stealthItem.Checked = vm.IsStealthMode;
                    zenItem.Checked = vm.IsZenMode;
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
            }
            ScrollToActiveSegment(viewModel.CurrentSegmentIndex);
        }

        if (e.PropertyName == nameof(MainViewModel.ScriptText) || e.PropertyName == nameof(MainViewModel.Segments))
        {
            ScriptScrollViewer.ScrollToTop();
        }

        if (e.PropertyName == nameof(MainViewModel.IsExpanded))
        {
            AnimateIsland(viewModel.IsExpanded);
        }
    }

    private void AnimateIsland(bool expanded)
    {
        if (DataContext is not MainViewModel vm) return;

        double targetHeight = expanded ? 250 : 32; 
        double targetWidth = expanded ? vm.IslandExpandedWidth : 180;
        double targetRadius = expanded ? 30 : 16;

        double topRadius = (this.Top <= 0) ? 0 : targetRadius;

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
            To = new CornerRadius(topRadius, topRadius, targetRadius, targetRadius), 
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
                    double diff = Math.Abs(ScriptScrollViewer.VerticalOffset - targetOffset);
                    if (diff < 200) return; 
                }

                AnimateScroll(targetOffset);
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Render);
    }

    private void AnimateScroll(double targetOffset, double seconds = 1.0)
    {
        var animation = new DoubleAnimation
        {
            To = targetOffset,
            Duration = TimeSpan.FromSeconds(seconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };

        var scrollAnimator = new ScrollViewerAnimator(ScriptScrollViewer);
        scrollAnimator.BeginAnimation(ScrollViewerAnimator.VerticalOffsetProperty, animation);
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

            AnimateScroll(_targetManualOffset, 0.4); 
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
                e.Handled = true;
                break;
            case Key.S when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.IsStealthMode = !viewModel.IsStealthMode;
                e.Handled = true;
                break;
            case Key.R when Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl):
                viewModel.ResetScriptCommand.Execute(null);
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
        if (e.ChangedButton == MouseButton.Left) this.DragMove();
    }

    private void ResizeHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !vm.IsExpanded) return;

        _isResizing = true;
        _resizeStartPoint = e.GetPosition(this);
        _startWidth = vm.IslandExpandedWidth;
        _isLeftResize = (sender == LeftResizeHandle);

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

            vm.IslandExpandedWidth = Math.Max(250, Math.Min(1200, newWidth));
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_isResizing)
        {
            _isResizing = false;
            ReleaseMouseCapture();
        }
        base.OnMouseUp(e);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        if (_notifyIcon != null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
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
            this.Opacity = 0.7; 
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

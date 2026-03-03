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

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly System.Windows.Threading.DispatcherTimer? _settingsTimer;
    private readonly System.Windows.Threading.DispatcherTimer? _collapseTimer;
    private System.Windows.Forms.NotifyIcon? _notifyIcon;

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
            
            // Hover Triggers
            this.MouseEnter += (s, e) => 
            {
                if (viewModel.IsGhostMode) return;
                _collapseTimer?.Stop();
                viewModel.IsExpanded = true; 
            };
            this.MouseLeave += (s, e) => 
            { 
                if (viewModel.IsGhostMode) return;
                // Delay the collapse so user has time to read
                _collapseTimer?.Start();
                
                viewModel.IsSettingsVisible = false;
                _settingsTimer?.Stop();
            };

            this.MouseMove += (s, e) =>
            {
                if (viewModel.IsGhostMode) return;
                // Reset settings timer on move
                if (viewModel.IsSettingsVisible) return;
                
                _settingsTimer?.Stop();
                if (viewModel.IsExpanded) _settingsTimer?.Start();
            };

            // Setup Timer for Settings (Stationary check)
            _settingsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _settingsTimer.Tick += (s, e) =>
            {
                if (viewModel.IsExpanded) viewModel.IsSettingsVisible = true;
                _settingsTimer.Stop();
            };

            // Setup Timer for Collapse (3s delay)
            _collapseTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _collapseTimer.Tick += (s, e) =>
            {
                // Only collapse if we are quiet AND mouse is away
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

    private void SetupTrayIcon()
    {
        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true,
            Text = "Native Teleprompter"
        };

        var contextMenu = new System.Windows.Forms.ContextMenuStrip();
        contextMenu.Items.Add("Toggle Ghost Mode", null, (s, e) => 
        {
            if (DataContext is MainViewModel vm) vm.IsGhostMode = !vm.IsGhostMode;
        });
        contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        contextMenu.Items.Add("Exit", null, (s, e) => System.Windows.Application.Current.Shutdown());

        _notifyIcon.ContextMenuStrip = contextMenu;
        _notifyIcon.DoubleClick += (s, e) => 
        {
            this.Show();
            this.WindowState = WindowState.Normal;
            this.Activate();
        };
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
        double targetHeight = expanded ? 250 : 75; // Increased expanded height for more text room
        double targetWidth = expanded ? 600 : 250;

        var duration = TimeSpan.FromMilliseconds(500);
        var easing = new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseInOut };

        var hAnim = new DoubleAnimation { To = targetHeight, Duration = duration, EasingFunction = easing };
        var wAnim = new DoubleAnimation { To = targetWidth, Duration = duration, EasingFunction = easing };

        MainPillBorder.BeginAnimation(Border.HeightProperty, hAnim);
        MainPillBorder.BeginAnimation(Border.WidthProperty, wAnim);
    }

    private void ScrollToActiveSegment(int index)
    {
        if (index < 0 || index >= ScriptList.Items.Count) return;

        // Use Render priority to ensure the ScaleTransform from the DataTrigger is applied before measuring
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

                // Anchor the TOP of the segment to fixed 50px from top of ScrollViewer (eye-line guide)
                // Guide is at 55px from top of Border, ScrollViewer starts at 5px. So 50px offset.
                var targetOffset = position.Y - 50;
                
                var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);
                targetOffset = Math.Max(0, Math.Min(targetOffset, maxOffset));

                AnimateScroll(targetOffset);
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Render);
    }

    private void AnimateScroll(double targetOffset)
    {
        var animation = new DoubleAnimation
        {
            To = targetOffset,
            Duration = TimeSpan.FromSeconds(1),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };

        var scrollAnimator = new ScrollViewerAnimator(ScriptScrollViewer);
        scrollAnimator.BeginAnimation(ScrollViewerAnimator.VerticalOffsetProperty, animation);
    }

    private void MainWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!e.Handled)
        {
            var scrollAmount = e.Delta > 0 ? -48 : 48;
            var target = ScriptScrollViewer.VerticalOffset + scrollAmount;
            var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - ScriptScrollViewer.ActualHeight);
            target = Math.Max(0, Math.Min(target, maxOffset));
            ScriptScrollViewer.ScrollToVerticalOffset(target);
            e.Handled = true;
        }
    }

    private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel viewModel)
        {
            viewModel.IsGhostMode = false;
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) this.DragMove();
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
            this.Opacity = 0.7; // Brighter ghost mode for visibility
        }
        else
        {
            SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle & ~WS_EX_TRANSPARENT);
            this.Opacity = 1.0;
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

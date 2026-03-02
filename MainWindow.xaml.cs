using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace NativeTele;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    private const int GwlExstyle = -20;
    private const int WsExTransparent = 0x00000020;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public MainWindow()
    {
        try
        {
            InitializeComponent();
            
            var viewModel = new MainViewModel();
            this.DataContext = viewModel;
            
            this.KeyDown += MainWindow_KeyDown;
            this.Closed += MainWindow_Closed;
            this.PreviewMouseWheel += MainWindow_PreviewMouseWheel;

            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Startup Error: {ex.Message}\n{ex.StackTrace}", "Critical Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
        }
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

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel viewModel) return;

        if (e.PropertyName == nameof(MainViewModel.IsGhostMode))
        {
            SetGhostMode(viewModel.IsGhostMode);
        }

        if (e.PropertyName == nameof(MainViewModel.CurrentSegmentIndex))
        {
            ScrollToActiveSegment(viewModel.CurrentSegmentIndex);
        }

        if (e.PropertyName == nameof(MainViewModel.ScriptText) || e.PropertyName == nameof(MainViewModel.Segments))
        {
            ScriptScrollViewer.ScrollToTop();
        }
    }

    private void ScrollToActiveSegment(int index)
    {
        if (index < 0 || index >= ScriptList.Items.Count)
        {
            return;
        }

        // Using Background priority to ensure the UI has finished generating containers
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                ScriptList.UpdateLayout();
                ScriptScrollViewer.UpdateLayout();

                var container = ScriptList.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                
                if (container is null)
                {
                    return;
                }

                var transform = container.TransformToVisual(ScriptList);
                var position = transform.Transform(new Point(0, 0));

                var viewportHeight = ScriptScrollViewer.ActualHeight;
                var elementHeight = container.ActualHeight;

                if (viewportHeight <= 0)
                {
                    return;
                }

                // Calculate the target offset to CENTER the item
                var targetOffset = position.Y - (viewportHeight / 2) + (elementHeight / 2);
                
                // Clamp the offset
                var maxOffset = Math.Max(0, ScriptScrollViewer.ExtentHeight - viewportHeight);
                targetOffset = Math.Max(0, Math.Min(targetOffset, maxOffset));

                AnimateScroll(targetOffset);
            }
            catch (Exception)
            {
                // UI interaction failed, ignore safely
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void AnimateScroll(double targetOffset)
    {
        var animation = new DoubleAnimation
        {
            To = targetOffset,
            Duration = TimeSpan.FromMilliseconds(400),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut }
        };

        var scrollAnimator = new ScrollViewerAnimator(ScriptScrollViewer);
        scrollAnimator.BeginAnimation(ScrollViewerAnimator.VerticalOffsetProperty, animation);
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel { IsGhostMode: true } viewModel)
        {
            viewModel.IsGhostMode = false;
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            this.DragMove();
        }
    }

    private void SetGhostMode(bool enable)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var extendedStyle = GetWindowLong(hwnd, GwlExstyle);

        if (enable)
        {
            SetWindowLong(hwnd, GwlExstyle, extendedStyle | WsExTransparent);
            this.Opacity = 0.5;
        }
        else
        {
            SetWindowLong(hwnd, GwlExstyle, extendedStyle & ~WsExTransparent);
            this.Opacity = 1.0;
        }
    }
}

public class ScrollViewerAnimator : FrameworkElement
{
    private readonly ScrollViewer _scrollViewer;

    public static readonly DependencyProperty VerticalOffsetProperty =
        DependencyProperty.Register("VerticalOffset", typeof(double), typeof(ScrollViewerAnimator),
            new PropertyMetadata(0.0, OnVerticalOffsetChanged));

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

    private static void OnVerticalOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var animator = (ScrollViewerAnimator)d;
        animator._scrollViewer.ScrollToVerticalOffset((double)e.NewValue);
    }
}

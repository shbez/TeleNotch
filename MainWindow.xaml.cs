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

            viewModel.PropertyChanged += OnViewModelPropertyChanged;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Startup Error: {ex.Message}\n{ex.StackTrace}", "Critical Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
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
        if (e.PropertyName == nameof(MainViewModel.IsGhostMode) && sender is MainViewModel viewModel)
        {
            SetGhostMode(viewModel.IsGhostMode);
        }

        if (e.PropertyName == nameof(MainViewModel.CurrentSegmentIndex) && sender is MainViewModel vm)
        {
            ScrollToActiveSegment(vm.CurrentSegmentIndex);
        }

        if (e.PropertyName == nameof(MainViewModel.ScriptText))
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

        Dispatcher.BeginInvoke(() =>
        {
            if (ScriptList.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement element)
            {
                var transform = element.TransformToVisual(ScriptList);
                var position = transform.Transform(new Point(0, 0));

                var scrollViewerHeight = ScriptScrollViewer.ActualHeight;
                var elementHeight = element.ActualHeight;
                var targetOffset = position.Y - (scrollViewerHeight / 2) + (elementHeight / 2);

                targetOffset = Math.Max(0, Math.Min(targetOffset, ScriptScrollViewer.ExtentHeight - scrollViewerHeight));

                AnimateScroll(targetOffset);
            }
        });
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

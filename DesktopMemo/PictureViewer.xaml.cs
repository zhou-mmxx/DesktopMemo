using System.Windows.Media.Imaging;

namespace DesktopMemo;

public partial class PictureViewer : Window
{
    private readonly IReadOnlyList<NotePicture> photos;
    private BitmapSource original = null!;
    private Point origin;
    private Point? dragFrom;
    private bool fitting;
    internal int Index { get; private set; }
    internal double Zoom { get; private set; }
    private double Scale => Zoom / VisualTreeHelper.GetDpi(Stage).DpiScaleX;
    private Point Center => new(Stage.ActualWidth / 2, Stage.ActualHeight / 2);
    private double FitZoom => Math.Min(1, Math.Min(
        Math.Max(1, Stage.ActualWidth - 28) / original.PixelWidth,
        Math.Max(1, Stage.ActualHeight - 28) / original.PixelHeight) * VisualTreeHelper.GetDpi(Stage).DpiScaleX);

    internal PictureViewer(IReadOnlyList<NotePicture> photos, int index)
    {
        this.photos = photos;
        InitializeComponent();
        SourceInitialized += (_, _) => ((App)Application.Current).UpdateTitleBar(this);
        ShowPhoto(index);
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Math.Max(620, original.PixelWidth + 50), area.Width * .85);
        Height = Math.Min(Math.Max(420, original.PixelHeight + 118), area.Height * .86);
        Loaded += (_, _) => Fit();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Fit, DispatcherPriority.Loaded);
    }

    private void ShowPhoto(int index)
    {
        if (index < 0 || index >= photos.Count) return;
        original = photos[index].Decode(0);
        Index = index;
        FullImage.Source = original;
        FullImage.Width = original.PixelWidth;
        FullImage.Height = original.PixelHeight;
        Dimensions.Text = $"{original.PixelWidth} × {original.PixelHeight}";
        Navigation.Visibility = photos.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index < photos.Count - 1;
        Counter.Text = $"{index + 1} / {photos.Count}";
        if (Stage.IsLoaded) Fit();
    }

    private void Fit()
    {
        fitting = true;
        Zoom = FitZoom;
        Render();
    }

    // Zoom around the pointer. 100% is one image pixel per physical screen
    // pixel, including on a 125% or 150% Windows display.
    internal void ZoomAt(double target, Point at)
    {
        double before = Scale;
        fitting = false;
        Zoom = Math.Clamp(target, Math.Min(.05, FitZoom), 8);
        if (before > 0) origin = at - (at - origin) * (Scale / before);
        Render();
    }

    private void Render()
    {
        double w = original.PixelWidth * Scale;
        double h = original.PixelHeight * Scale;
        double Limit(double start, double extent, double available) =>
            extent <= available ? (available - extent) / 2 : Math.Clamp(start, available - extent, 0);
        origin = new Point(Limit(origin.X, w, Stage.ActualWidth), Limit(origin.Y, h, Stage.ActualHeight));
        var dpi = VisualTreeHelper.GetDpi(Stage).DpiScaleX;
        FullImage.RenderTransform = new MatrixTransform(Scale,0,0,Scale,
            Math.Round(origin.X * dpi) / dpi, Math.Round(origin.Y * dpi) / dpi);
        Percent.Content = Zoom < .01 ? $"{Zoom * 100:0.0}%" : $"{Math.Round(Zoom * 100)}%";
        Plus.IsEnabled = Zoom < 8;
        Minus.IsEnabled = Zoom > Math.Min(.05, FitZoom);
        Stage.Cursor = w > Stage.ActualWidth || h > Stage.ActualHeight ? Cursors.Hand : Cursors.Arrow;
        FitButton.SetResourceReference(BackgroundProperty, fitting ? "ActiveFill" : "WindowSurface");
    }

    private void StageChanged(object sender, SizeChangedEventArgs e)
    {
        if (original == null) return;
        if (fitting || Zoom <= 0) Fit();
        else
        {
            origin += new Vector((e.NewSize.Width - e.PreviousSize.Width) / 2, (e.NewSize.Height - e.PreviousSize.Height) / 2);
            Render();
        }
    }
    private void FitClick(object sender, RoutedEventArgs e) => Fit();
    private void Original(object sender, RoutedEventArgs e) => ZoomAt(1, Center);
    private void Increase(object sender, RoutedEventArgs e) => ZoomAt(Zoom * 1.25, Center);
    private void Decrease(object sender, RoutedEventArgs e) => ZoomAt(Zoom / 1.25, Center);
    private void Previous(object sender, RoutedEventArgs e) => PictureView.TryAction(() => ShowPhoto(Index - 1));
    private void Next(object sender, RoutedEventArgs e) => PictureView.TryAction(() => ShowPhoto(Index + 1));
    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        ZoomAt(Zoom * Math.Pow(1.16, e.Delta / 120.0), e.GetPosition(Stage));
        e.Handled = true;
    }
    private void StartPan(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            if (fitting) ZoomAt(1, e.GetPosition(Stage));
            else Fit();
            return;
        }
        if (Stage.Cursor == Cursors.Hand && Stage.CaptureMouse()) dragFrom = e.GetPosition(Stage);
    }
    private void Pan(object sender, MouseEventArgs e)
    {
        if (dragFrom is not { } last) return;
        var here = e.GetPosition(Stage);
        origin += here - last;
        dragFrom = here;
        Render();
    }
    private void EndPan(object sender, MouseButtonEventArgs e) => Stage.ReleaseMouseCapture();
    private void LostPan(object sender, MouseEventArgs e) => dragFrom = null;
    private void Shortcut(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Add or Key.OemPlus: Increase(this,e); break;
            case Key.Subtract or Key.OemMinus: Decrease(this,e); break;
            case Key.NumPad0 or Key.D0: Fit(); break;
            case Key.NumPad1 or Key.D1: Original(this,e); break;
            case Key.Left: Previous(this,e); break;
            case Key.Right: Next(this,e); break;
            case Key.C when Keyboard.Modifiers == ModifierKeys.Control:
                PictureView.TryAction(() => PictureView.CopyOriginal(photos[Index])); break;
            default: return;
        }
        e.Handled = true;
    }
}

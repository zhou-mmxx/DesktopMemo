using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media.Imaging;
using System.Globalization;

namespace DesktopMemo;

internal sealed class PictureView : Border
{
    internal NotePicture Photo { get; }
    internal Action? SelectPicture { get; set; }
    internal Action? RemovePicture { get; set; }
    internal Action<int>? ResizePicture { get; set; }
    internal Func<(List<NotePicture> Photos, int Index)>? Gallery { get; set; }
    internal int DisplayWidth { get; }
    private readonly Image picture = new() { Stretch = Stretch.Uniform };
    private readonly Thumb grip = new() { Visibility = Visibility.Collapsed };
    private readonly double defaultHeight;
    private double dragOrigin, dragWidth;
    private int pendingWidth;

    internal PictureView(PicturePlacement placement, FrameworkElement viewport, double height)
    {
        Photo = placement.Photo;
        DisplayWidth = placement.Width;
        defaultHeight = height;
        bool compact = viewport is NoteBodyBox { FontSize: < 16 };
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(2);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0,4,0,4);
        SetResourceReference(BorderBrushProperty, "TileOutline");
        SetResourceReference(BackgroundProperty, "PanelSurface");
        SetBinding(MaxWidthProperty, new Binding("ActualWidth") { Source = viewport, Converter = new SizeConverter() });
        Cursor = Cursors.Hand;
        ToolTip = compact ? "双击查看大图，右键复制或删除图片" : "拖动右下角或按 Ctrl 滚动缩放，双击查看大图";
        try
        {
            picture.Source = Photo.Decode();
            ApplyWidth(compact ? 0 : DisplayWidth);
            picture.SetBinding(MaxWidthProperty, new Binding("ActualWidth") { Source = viewport, Converter = new SizeConverter(), ConverterParameter = "image" });
            if (compact)
                picture.SetBinding(MaxHeightProperty, new Binding("ActualHeight")
                    { Source = viewport, Converter = new SizeConverter(), ConverterParameter = height });
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(picture, "笔记图片");
            var panel = new Grid();
            panel.Children.Add(picture);
            if (!compact)
            {
                grip.SetResourceReference(StyleProperty, "PictureGrip");
                grip.ToolTip = "拖动调整显示大小";
                System.Windows.Automation.AutomationProperties.SetName(grip, "调整图片大小");
                panel.Children.Add(grip);
                grip.DragStarted += (_, _) =>
                {
                    dragOrigin = Mouse.GetPosition(viewport).X;
                    dragWidth = picture.ActualWidth;
                    pendingWidth = DisplayWidth;
                    RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.LowQuality);
                };
                grip.DragDelta += (_, _) => DragResize(Mouse.GetPosition(viewport).X - dragOrigin);
                grip.DragCompleted += (_, e) =>
                {
                    RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                    if (e.Canceled) ApplyWidth(DisplayWidth);
                    else if (pendingWidth != DisplayWidth) ResizePicture?.Invoke(pendingWidth);
                    ShowHandle(IsMouseOver);
                };
                PreviewMouseWheel += (_, e) =>
                {
                    if (Keyboard.Modifiers != ModifierKeys.Control || ResizePicture == null) return;
                    e.Handled = true;
                    ZoomInline(e.Delta > 0 ? 1.12 : 1 / 1.12);
                };
            }
            Child = panel;
        }
        catch (Exception e) when (IsPictureError(e))
        {
            Child = new TextBlock { Text = "图片暂时无法显示", Margin = new Thickness(8) };
        }
        MouseEnter += (_, _) => ShowHandle(true);
        MouseLeave += (_, _) => { if (!grip.IsDragging) ShowHandle(false); };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (grip.IsMouseOver) return;
            e.Handled = true;
            SelectPicture?.Invoke();
            if (e.ClickCount == 2) TryAction(Enlarge);
        };
        PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; PictureMenu(); };
    }

    private void ShowHandle(bool show)
    {
        SetResourceReference(BorderBrushProperty, show ? "TileFocus" : "TileOutline");
        // Hidden retains the same measure as visible, avoiding a jump on hover.
        grip.Visibility = show && ResizePicture != null ? Visibility.Visible : Visibility.Hidden;
    }

    private int ClampWidth(double width) => (int)Math.Round(Math.Clamp(width, 48, Math.Max(48, Math.Min(8192, MaxWidth - 6))));
    internal void DragResize(double delta)
    {
        pendingWidth = ClampWidth(dragWidth + delta);
        ApplyWidth(pendingWidth);
    }

    private void ApplyWidth(int width)
    {
        picture.Width = width == 0 ? double.NaN : width;
        picture.MaxHeight = width == 0 ? defaultHeight : 4096;
        picture.StretchDirection = width == 0 ? StretchDirection.DownOnly : StretchDirection.Both;
    }

    internal void ZoomInline(double factor)
    {
        int width = ClampWidth(picture.ActualWidth * factor);
        if (Math.Abs(width - picture.ActualWidth) >= 1) ResizePicture?.Invoke(width);
    }

    private sealed class SizeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is not double size ? 100d : parameter is double limit ?
                Math.Clamp(size - 38, 46, limit) : Math.Max(40, size - (parameter is string ? 38 : 32));
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }

    internal static bool IsPictureError(Exception e) => e is IOException or InvalidDataException or
        NotSupportedException or FormatException or UnauthorizedAccessException or InvalidOperationException or
        ArgumentException or System.Runtime.InteropServices.ExternalException or Microsoft.Data.Sqlite.SqliteException;

    internal static void TryAction(Action action)
    {
        try { action(); }
        catch (Exception e) when (IsPictureError(e))
        {
            string message = e is InvalidDataException ? e.Message :
                "无法读取图片或访问剪贴板。请确认文件是有效图片，或重新复制后再试。";
            MessageBox.Show(message, "桌面备忘录", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    internal void CopyImage() => TryAction(() =>
        CopyOriginal(Photo));

    internal static void CopyOriginal(NotePicture photo) =>
        Clipboard.SetDataObject(PictureClipboard.Create(photo.Token,
            new Dictionary<string, NotePicture> { [photo.Id] = photo }), true);

    internal void PictureMenu()
    {
        var menu = NotebookWindow.MenuFor(this);
        menu.Placement = PlacementMode.MousePoint;
        NotebookWindow.MenuAction(menu, "查看大图", "\uE8A7", () => TryAction(Enlarge));
        NotebookWindow.MenuAction(menu, "复制图片", "\uE8C8", CopyImage);
        if (ResizePicture != null && picture.Source != null)
        {
            menu.Items.Add(new Separator());
            NotebookWindow.MenuAction(menu, "放大显示", "\uE8A3", () => ZoomInline(1.25));
            NotebookWindow.MenuAction(menu, "缩小显示", "\uE71F", () => ZoomInline(.8));
            NotebookWindow.MenuAction(menu, "恢复自动大小", "\uE777", () => ResizePicture(0));
        }
        if (RemovePicture != null)
        {
            menu.Items.Add(new Separator());
            NotebookWindow.MenuAction(menu, "删除图片", "\uE74D", RemovePicture);
        }
        menu.IsOpen = true;
    }

    private void Enlarge()
    {
        var (photos,index) = Gallery?.Invoke() ?? (new List<NotePicture> { Photo }, 0);
        if (index < 0 || index >= photos.Count) return;
        var view = new PictureViewer(photos, index) { Owner = Window.GetWindow(this) };
        view.ShowDialog();
    }
}

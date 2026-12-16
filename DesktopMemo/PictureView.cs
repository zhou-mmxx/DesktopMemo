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

    internal PictureView(NotePicture photo, FrameworkElement viewport, double height)
    {
        Photo = photo;
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(2);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0,4,0,4);
        SetResourceReference(BorderBrushProperty, "TileOutline");
        SetResourceReference(BackgroundProperty, "PanelSurface");
        SetBinding(MaxWidthProperty, new Binding("ActualWidth") { Source = viewport, Converter = new SizeConverter() });
        Cursor = Cursors.Hand;
        ToolTip = viewport is NoteBodyBox ? "单击选中，双击查看大图，右键复制或删除图片" : "单击查看大图，右键复制图片";
        try
        {
            var picture = new Image
            {
                Source = photo.Decode(), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                MaxHeight = height
            };
            if (viewport is NoteBodyBox { FontSize: < 16 })
                picture.SetBinding(MaxHeightProperty, new Binding("ActualHeight")
                    { Source = viewport, Converter = new SizeConverter(), ConverterParameter = height });
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            System.Windows.Automation.AutomationProperties.SetName(picture, "笔记图片");
            Child = picture;
        }
        catch (Exception e) when (IsPictureError(e))
        {
            Child = new TextBlock { Text = "图片暂时无法显示", Margin = new Thickness(8) };
        }
        MouseEnter += (_, _) => SetResourceReference(BorderBrushProperty, "TileFocus");
        MouseLeave += (_, _) => SetResourceReference(BorderBrushProperty, "TileOutline");
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            SelectPicture?.Invoke();
            if (e.ClickCount == 2 || SelectPicture == null) TryAction(Enlarge);
        };
        PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; PictureMenu(); };
    }

    private sealed class SizeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is not double size ? 100d : parameter is double limit ?
                Math.Clamp(size - 38, 46, limit) : Math.Max(40, size - 32);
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
        Clipboard.SetDataObject(PictureClipboard.Create(Photo.Token,
            new Dictionary<string, NotePicture> { [Photo.Id] = Photo }), true));

    internal void PictureMenu()
    {
        var menu = NotebookWindow.MenuFor(this);
        menu.Placement = PlacementMode.MousePoint;
        NotebookWindow.MenuAction(menu, "查看大图", "\uE8A7", () => TryAction(Enlarge));
        NotebookWindow.MenuAction(menu, "复制图片", "\uE8C8", CopyImage);
        if (RemovePicture != null)
            NotebookWindow.MenuAction(menu, "删除图片", "\uE74D", RemovePicture);
        menu.IsOpen = true;
    }

    private void Enlarge()
    {
        var full = Photo.Decode(0);
        var view = new Window
        {
            Title = $"笔记图片  ·  {full.PixelWidth} × {full.PixelHeight}",
            Width = Math.Min(Math.Max(460, full.PixelWidth + 36), SystemParameters.WorkArea.Width * .85),
            Height = Math.Min(Math.Max(320, full.PixelHeight + 96), SystemParameters.WorkArea.Height * .85),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this)
        };
        view.SetResourceReference(Window.BackgroundProperty, "WindowSurface");
        var root = new DockPanel { Margin = new Thickness(12) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        DockPanel.SetDock(buttons,Dock.Bottom);
        root.Children.Add(buttons);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new Image { Source = full, Stretch = Stretch.Uniform } };
        root.Children.Add(scroll);
        void Add(string label, Action action)
        {
            var button = new Button { Content = label, Margin = new Thickness(5,12,5,0), Padding = new Thickness(14,7,14,7) };
            button.SetResourceReference(Button.BackgroundProperty, "ToolbarSurface");
            button.SetResourceReference(Button.ForegroundProperty, "TextMain");
            button.SetResourceReference(Button.BorderBrushProperty, "PanelOutline");
            button.Click += (_, _) => action();
            buttons.Children.Add(button);
        }
        Add("复制图片", CopyImage);
        Add("原图 / 适应窗口", () =>
        {
            bool fit = scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility =
                fit ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            var image = (Image)scroll.Content;
            image.Width = fit ? double.NaN : full.PixelWidth;
            image.Height = fit ? double.NaN : full.PixelHeight;
        });
        Add("关闭", view.Close);
        view.Content = root;
        view.PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.Escape) view.Close();
            if (key.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) CopyImage();
        };
        view.SourceInitialized += (_, _) => ((App)Application.Current).UpdateTitleBar(view);
        view.ShowDialog();
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopMemo;
using Microsoft.Data.Sqlite;
using Path = System.IO.Path;

internal static partial class Program
{
    [DllImport("user32.dll")] static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern nint GetShellWindow();
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetStyle(nint h, int index);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, uint attribute, out int value, uint size);
    private static string Inspect(nint h)
    {
        DwmGetWindowAttribute(h,14,out int cloak,4);
        return $"{ClassName(h)} 0x{GetStyle(h,-20):X} iconic={IsIconic(h)} visible={IsWindowVisible(h)} cloaked={cloak} rect={Desktop.Pixels(h)}";
    }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(nint handle, System.Text.StringBuilder value, int length);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    private static string ClassName(nint window)
    {
        var buffer = new System.Text.StringBuilder(100);
        GetClassName(window, buffer, 100);
        return buffer.ToString();
    }

    private static void ShowDesktopShortcut()
    {
        if (new[] { 16,17,18,91,92,68 }.Any(k => GetAsyncKeyState(k) < 0))
            throw new InvalidOperationException("A modifier key is down. Skipping Win+D.");
        keybd_event(91, 0x5B, 1, 0);
        keybd_event(68, 0x20, 0, 0);
        keybd_event(68, 0x20, 2, 0);
        keybd_event(91, 0x5B, 3, 0);
    }

    private static string output = "";
    private static int passed;
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAILED: " + name);
        Console.WriteLine($"PASS {++passed}: {name}");
    }

    private static void Pump(int delay = 60)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Snap(CardWindow window, string name, double scale = 1)
    {
        window.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Round(window.ActualWidth * scale),
            (int)Math.Round(window.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(window.Surface);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var target = File.Create(Path.Combine(output, name + ".png"));
        png.Save(target);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T typed) yield return typed;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    private static void RecordTransition(CardWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable("MEMO_CAPTURE_SLIDE") != "1") { Pump(280); return; }
        for (int i = 0; i < 10; i++)
        {
            Pump(14);
            Snap(window, $"{name}-{i:00}", 1.25);
        }
        Pump(150);
    }
    private static void Roll(CardWindow window, int delta) => window.RaiseEvent(
        new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
            { RoutedEvent = Mouse.PreviewMouseWheelEvent });
    private static void Press(TextBox box, Key key)
    {
        box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box),
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--preview"))
        {
            var preview = new GesturePreview();
            preview.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/备忘录;component/Themes/Light.xaml", UriKind.Relative) });
            preview.Resources.MergedDictionaries.Add(new ResourceDictionary
                { Source = new Uri("/备忘录;component/Styles.xaml", UriKind.Relative) });
            return preview.Run();
        }
        string root = Directory.CreateTempSubdirectory("MemoCheck-").FullName;
        output = args.FirstOrDefault(p => !p.StartsWith("--")) ?? root;
        Directory.CreateDirectory(output);
        var app = new App(Path.Combine(root, "integration"));
        app.InitializeComponent();
        try
        {
            Pump(300);
            using (var sqlite = new SqliteConnection("Data Source=:memory:"))
            {
                sqlite.Open();
                Check(Version.Parse(sqlite.ServerVersion) >= new Version(3,35), "Bundled SQLite " + sqlite.ServerVersion + " supports DROP COLUMN");
                Check(System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
                    .Any(m => string.Equals(m.ModuleName, "e_sqlite3.dll", StringComparison.OrdinalIgnoreCase)),
                    "Private SQLite native module loaded");
            }
            if (args.Contains("--preview-home") || args.Contains("--capture-home"))
            {
                PreviewHome(app, args.Contains("--preview-home"));
                return 0;
            }
            if (args.Contains("--media-only"))
            {
                TestMediaAndTrash(app, Path.Combine(root, "integration"));
                return 0;
            }
            if (args.Contains("--format-only"))
            {
                TestLiveFormatting(app, Path.Combine(root, "integration"));
                return 0;
            }
            if (!args.Contains("--notebook"))
            {
                Run(app, root, args.Contains("--desktop"));
                TestMultiple(app, Path.Combine(root, "integration"));
                TestLegacyUpgrade(root);
                TestLargeStack(root);
            }
            TestAppearance(app, Path.Combine(root, "integration"));
            TestThemes(app, Path.Combine(root, "integration"));
            TestNotebook(app, Path.Combine(root, "integration"));
            TestLiveFormatting(app, Path.Combine(root, "integration"));
            TestMediaAndTrash(app, Path.Combine(root, "integration"));
            TestNotebookUpdates(app, Path.Combine(root, "integration"));
            Console.WriteLine($"Passed: {passed}. Images: {output}");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            foreach (var window in app.Windows.OfType<NoteWindow>().ToList()) window.Close();
            foreach (var window in app.Windows.OfType<NotebookWindow>().ToList()) window.Close();
            foreach (var window in app.Windows.OfType<CardWindow>().ToList()) window.Dismiss();
            app.Shutdown();
            Pump(10);
            if (output != root)
            {
                File.Delete(Path.Combine(root, "memo.db"));
                var inner = Path.Combine(root, "integration");
                File.Delete(Path.Combine(inner, "memo.db"));
                if (Directory.Exists(inner) && !Directory.EnumerateFileSystemEntries(inner).Any()) Directory.Delete(inner);
                if (!Directory.EnumerateFileSystemEntries(root).Any()) Directory.Delete(root);
            }
        }
    }

    private static void WithPicker(App app, NotebookWindow home, Action<ThemePicker> test)
    {
        Exception? failure = null;
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            ThemePicker? picker = null;
            try
            {
                picker = app.Windows.OfType<ThemePicker>().Single();
                test(picker);
            }
            catch (Exception ex) { failure = ex; }
            finally { if (picker?.IsVisible == true) picker.Close(); }
        }));
        Click(home.ThemesButton);
        if (failure != null) throw new Exception("Theme picker failed", failure);
    }

    private static void TestThemes(App app, string directory)
    {
        static Color C(Brush brush) => ((SolidColorBrush)brush).Color;
        var home = app.OpenNotebook();
        var initial = app.Preference;
        var previousFamily = app.Family;
        var card = app.Windows.OfType<CardWindow>().First(w => w.IsVisible);
        var page = card.Card;
        var window = app.OpenSeparate(page)!;
        var originalPosition = Desktop.Pixels(card.Handle);
        var text = page.Body;
        var modified = page.Updated;
        using var store = new MemoStore(directory);
        Check(ThemeCatalog.Parse("future-value") == ThemeFamily.Original && ThemeCatalog.Parse(null) == ThemeFamily.Original,
            "Old or unknown theme values fall back to the original");
        var distinct = new HashSet<(Color,Color)>();
        foreach (var theme in ThemeCatalog.All)
        foreach (var mode in new[] { Appearance.Light, Appearance.Dark })
        {
            app.SetTheme(theme.Id, mode);
            Pump(24);
            var res = app.Resources.MergedDictionaries[0];
            Color Get(string key) => C((Brush)res[key]);
            var banner = (LinearGradientBrush)res["Banner"];
            bool ContrastOk(string fg, string bg) => ThemePalette.Contrast(Get(fg), Get(bg)) >= 4.5;
            Check(ContrastOk("TextMain","WindowSurface") && ContrastOk("BodyText","TileSurface") &&
                ContrastOk("Ink","Paper") && ContrastOk("Pencil","Paper") && ContrastOk("Gold","Band") &&
                ContrastOk("OnHoney","Honey") && banner.GradientStops.All(s => ThemePalette.Contrast(s.Color,Get("BannerText")) >= 4.5),
                $"{theme.Name} {mode} contrast for text, checklists, buttons and date");
            Check(app.IsDark == (mode == Appearance.Dark) && C(home.Shell.Background) == Get("WindowSurface") &&
                C(window.CanvasRoot.Background) == Get("WindowSurface") && C(card.PaperSheet.Background) == Get("Paper") &&
                store.LoadTheme() == theme.Id && store.LoadAppearance() == mode, $"{theme.Name} {mode} applied to all surfaces and persisted");
            distinct.Add((Get("WindowSurface"), Get("Honey")));
        }
        Check(distinct.Count == ThemeCatalog.All.Count * 2, "Every preset has a distinct light and dark palette");
        Check(page.Body == text && page.Updated == modified && Desktop.Pixels(card.Handle) == originalPosition,
            "Theme changes preserve notes, modification dates and card geometry");
        app.SetTheme(ThemeFamily.Nord, Appearance.Light);
        WithPicker(app, home, picker =>
        {
            Check(picker.Choices.Children.Count == ThemeCatalog.All.Count, "Gallery lists every theme");
            Click(picker.Choices.Children.OfType<ThemeOption>().Single(t => t.Choice.Id == ThemeFamily.RosePine));
            Click(picker.ModeButtons.Children.OfType<Button>().Single(b => (Appearance)b.Tag == Appearance.Dark));
            Pump();
            Check(app.IsDark && app.RenderedFamily == ThemeFamily.RosePine &&
                C(home.Shell.Background) == Color.FromRgb(0x19,0x17,0x24), "Gallery previews before committing");
            app.Flush();
            Check(store.LoadTheme() == ThemeFamily.Nord && store.LoadAppearance() == Appearance.Light,
                "Autosave during preview keeps committed settings");
            Click(picker.Cancel);
        });
        Check(app.RenderedFamily == ThemeFamily.Nord && !app.IsDark && app.Preference == Appearance.Light,
            "Cancel restores previous family and mode");
        WithPicker(app, home, picker =>
        {
            picker.SelectFamily(ThemeFamily.Solarized);
            picker.SelectMode(Appearance.Dark);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker),
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            picker.RaiseEvent(escape);
            Check(escape.Handled && !picker.IsVisible, "Escape closes the theme picker");
        });
        Check(app.RenderedFamily == ThemeFamily.Nord && !app.IsDark && store.LoadTheme() == ThemeFamily.Nord,
            "Escape discards the preview without overwriting preferences");
        WithPicker(app, home, picker =>
        {
            picker.SelectFamily(ThemeFamily.Catppuccin);
            picker.SelectMode(Appearance.System);
            Click(picker.Apply);
        });
        app.RefreshAppearance(true);
        Check(store.LoadTheme() == ThemeFamily.Catppuccin && store.LoadAppearance() == Appearance.System &&
            C(home.Shell.Background) == Color.FromRgb(0x1E,0x1E,0x2E), "Apply saves family independently of follow-system mode");
        app.RefreshAppearance(false);
        Check(C(home.Shell.Background) == Color.FromRgb(0xEF,0xF1,0xF5), "Follow-system switches to the matching light variant");
        app.ToggleNight();
        Check(app.Family == ThemeFamily.Catppuccin && app.IsDark, "Night shortcut retains the current theme");
        app.SetTheme(previousFamily, initial);
        window.Close();
        home.Close();
    }

    private static void TestAppearance(App app, string directory)
    {
        static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
        static double Luminance(Brush brush)
        {
            var c = ColorOf(brush);
            return .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
        }
        static double Contrast(Brush a, Brush b)
        {
            var x = Luminance(a); var y = Luminance(b);
            return (Math.Max(x,y) + .05) / (Math.Min(x,y) + .05);
        }
        var home = app.OpenNotebook();
        var initial = app.Preference;
        // Exercise the actual home view before switching to the editor.
        app.SetAppearance(Appearance.Light);
        Pump(80);
        var art = Descendants<NotebookArt>(home.Shell).Single();
        var day = art.Illustration.Template;
        var daySize = art.RenderSize;
        Check(day != null && daySize.Width > 0 && daySize.Height > 0, "Home has a daytime book illustration");
        app.SetAppearance(Appearance.Dark);
        Pump(80);
        Check(art.Illustration.Template != null && !ReferenceEquals(art.Illustration.Template, day)
            && art.RenderSize == daySize, "Night uses separate artwork without resizing the header");
        var banner = (LinearGradientBrush)home.FindResource("Banner");
        Check(banner.GradientStops.All(stop => Contrast(new SolidColorBrush(stop.Color), home.DateLine.Foreground) >= 4.5),
            "Date remains legible across the night header");
        app.SetAppearance(Appearance.Light);
        Pump(80);
        Check(ReferenceEquals(art.Illustration.Template, home.FindResource("NotebookArtwork"))
            && art.RenderSize == daySize, "Switching back to light restores the day template");
        var card = app.Windows.OfType<CardWindow>().First(w => w.IsVisible && !w.Card.IsList);
        var page = card.Card;
        var other = app.OpenSeparate(page)!;
        string oldText = page.Body;
        home.OpenPage(page);
        var editor = home.Document;
        editor.Body.Text = "预览主题 · 文字与选区保持不变";
        editor.Body.Select(2,2);
        Click(other.Document.PreviewButton);
        Pump(120);
        var position = Desktop.Pixels(card.Handle);
        var revision = page.Updated;
        app.SetAppearance(Appearance.Light);
        Pump();
        var lightPaper = ColorOf(card.PaperSheet.Background);
        var lightBackground = ColorOf(home.Shell.Background);
        var lightKeys = app.Resources.MergedDictionaries[0].Keys.Cast<object>().ToHashSet();
        Check(lightBackground == Colors.White && !app.IsDark && home.NightSwitch.IsChecked == false,
            "Light mode reaches the notebook");
        home.NightSwitch.IsChecked = true;
        Click(home.NightSwitch);
        Pump(100);
        Check(app.Preference == Appearance.Dark && app.IsDark && ColorOf(home.Shell.Background) != lightBackground,
            "Night switch changes the active palette");
        Check(lightKeys.SetEquals(app.Resources.MergedDictionaries[0].Keys.Cast<object>()),
            "Both appearance dictionaries expose the same resources");
        Check(ColorOf(card.PaperSheet.Background) != lightPaper && Luminance(card.PaperSheet.Background) < .1,
            "Visible desktop card changes to dark paper");
        Check(ColorOf(other.CanvasRoot.Background) == ColorOf(home.Shell.Background) &&
            Luminance(home.Shell.Background) < .1, "Detached editor updates without reopening");
        Check(ReferenceEquals(editor.Page, page) && editor.Body.SelectedText == "主题" &&
            page.Updated == revision && position == Desktop.Pixels(card.Handle),
            "Selection, timestamps, identity and desktop layout unchanged by theme");
        Check(Contrast(card.Editor.NoteText.Foreground,card.PaperSheet.Background) >= 4.5 &&
            Contrast(editor.Body.Foreground, home.Shell.Background) >= 4.5 &&
            Contrast(other.Document.Blocks.Children.OfType<TextBlock>().First().Foreground,other.CanvasRoot.Background) >= 4.5,
            "Dark text contrast on cards, editing and preview");
        using (var read = new MemoStore(directory))
            Check(read.LoadAppearance() == Appearance.Dark && read.Load().Single(p => p.Id == page.Id).Body == editor.Body.Text,
                "Manual appearance and pending text persist together");
        app.RefreshAppearance(false);
        Check(app.IsDark, "Manual mode ignores a system light-mode event");
        app.SetAppearance(Appearance.System);
        app.RefreshAppearance(false);
        Pump();
        Check(!app.IsDark && ColorOf(card.PaperSheet.Background) == lightPaper,
            "System light mode restores original desktop colors");
        app.RefreshAppearance(true);
        Pump();
        Check(app.IsDark && home.NightSwitch.IsChecked == true, "System dark event toggles all windows");
        using (var read = new MemoStore(directory))
            Check(read.LoadAppearance() == Appearance.System, "Persist follow-system preference, not resolved color");
        app.ToggleNight();
        Check(!app.IsDark && app.Preference == Appearance.Light, "Quick toggle can leave automatic mode");
        app.SetAppearance(Appearance.Dark);
        editor.Body.Text = oldText;
        other.Close();
        home.Close();
        var again = app.OpenNotebook();
        Check(again.NightSwitch.IsChecked == true && Luminance(again.Shell.Background) < .1, "Reopened windows use active mode");
        app.SetAppearance(initial);
        again.Close();
    }

    private static void TestNotebookUpdates(App app, string directory)
    {
        using var reader = new MemoStore(directory);
        var library = app.OpenNotebook();
        var initial = app.DefaultBook;
        var note = app.CreatePage(false, initial);
        note.Title = "清晨的海岸";
        note.Body = "早上六点到达灯塔，沿着石阶往下走。\r\n海面上还有一层薄雾。";
        app.EditPage(note, true);
        var checklist = app.CreatePage(true, initial);
        checklist.Title = "出差清单";
        checklist.Tasks.Add(new Todo { Text = "订车票" });
        app.EditPage(checklist, true);
        var archived = app.CreatePage(false, initial);
        archived.Title = "上个月的草稿";
        app.TrashPage(archived);
        library.Navigate(Shelf.Book,initial);
        Pump(90);
        Check(library.BookMenu.IsVisible && library.Results().Contains(note), "The original notebook can be managed");
        Check(app.ChangeBook(initial, "随身手记") && app.DefaultBook == "随身手记", "Rename the original notebook");
        Check(note.Book == "随身手记" && archived.Book == note.Book && checklist.Book == note.Book,
            "Notebook rename includes active and archived notes");
        Check(reader.LoadBooks().Contains("随身手记") && !reader.LoadBooks().Contains(initial)
              && reader.Load().Single(p => p.Id == archived.Id).Book == note.Book, "Renamed notebook persists");
        Check(!app.ChangeBook(note.Book, "  ") && !app.ChangeBook(note.Book, "项目记录"), "Reject empty or duplicate names");
        library.Home();
        library.Create(false);
        Check(library.Current!.Book == "随身手记", "Home creates notes in the renamed notebook");
        library.OpenPage(note);
        Click(library.Document.OpenWindow);
        Pump(120);
        var first = app.Windows.OfType<NoteWindow>().Single(w => w.Page == note);
        Check(first.Owner == null && first.ShowInTaskbar && first.Document.Body.Text == note.Body,
            "Independent note window shows the selected page");
        var standalone = app.OpenSeparate(checklist)!;
        Check(standalone != first && standalone.IsVisible && first.IsVisible, "Two independent editors can be open together");
        first.WindowState = WindowState.Minimized;
        Check(app.OpenSeparate(note) == first && first.WindowState != WindowState.Minimized, "Reopen raises the same editor");
        app.SetDesktop(note, true);
        var card = app.Windows.OfType<CardWindow>().Single(w => w.Host == note);
        first.Document.Body.Text += "\r\n十分钟后，太阳出来了。";
        Check(library.Document.Body.Text == note.Body && card.Editor.NoteText.Text == note.Body,
            "Independent edits reach notebook and desktop");
        library.Document.PageName.Text = "灯塔旁的日出";
        Check(first.Title.Contains(note.Title) && first.Document.PageName.Text == note.Title,
            "Renaming updates the independent window title");
        card.Editor.NoteText.Text += "\r\n下次记得带上相机。";
        Check(first.Document.Body.Text == note.Body, "Card edits update an independent editor");
        card.Editor.NoteText.Text = "沿着灯塔旁的小路慢慢走。\r\n\r\n海面上还浮着薄雾，太阳刚从地平线升起来。";
        app.Flush();
        CaptureVisual(first.CanvasRoot, "standalone-note");
        library.Close();
        Check(first.IsVisible && standalone.IsVisible, "Closing the library keeps independent editors");
        first.Document.Body.Text += "\r\n回去整理照片。";
        standalone.Document.NewItem.Text = "带充电器";
        Click(standalone.Document.SubmitTask);
        Pump(520);
        var reopened = reader.Load();
        Check(reopened.Single(p => p.Id == note.Id).Body == note.Body &&
              reopened.Single(p => p.Id == checklist.Id).Tasks.Count == 2, "Independent autosave without library");
        Click(first.BackToBook);
        library = app.Windows.OfType<NotebookWindow>().Single();
        Check(library.Current == note && library.Document.Body.Text == note.Body, "Return from window to its notebook page");
        app.TrashPage(checklist);
        Check(!standalone.IsVisible && app.OpenSeparate(checklist) == null, "Trash closes that editor and blocks stale open");
        first.Close();
        Check(card.IsVisible && library.IsVisible, "Closing a detached window does not remove the page");
        library.Navigate(Shelf.Trash);
        library.Search.Text = checklist.PageTitle;
        CaptureLibrary(library, "trash-preview");
        var trashButton = Descendants<Button>(library.Tiles)
            .Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "永久删除");
        Click(trashButton);
        Check(library.Dialog.IsVisible && library.DialogText.Text.Contains(checklist.Title) &&
            app.Pages.Contains(checklist), "Permanent deletion requires confirmation for the named note");
        CaptureLibrary(library, "trash-confirm");
        Click(library.CancelAction);
        Check(app.Pages.Contains(checklist) && !library.Dialog.IsVisible, "Cancel leaves trash unchanged");
        Check(!app.PurgeTrash([note,checklist], out _), "Reject a mixed live and archived selection");
        Click(trashButton);
        Click(library.ConfirmAction);
        Check(!app.Pages.Contains(checklist) && reader.Load().All(p => p.Id != checklist.Id) &&
              app.Pages.Contains(archived), "Individual purge removes only the targeted note and its tasks");
        app.RestorePage(checklist);
        Check(!app.Pages.Contains(checklist) && !app.Windows.OfType<CardWindow>().Any(w => w.Host == checklist),
            "Purged note cannot be restored by a stale action");
        var keep = app.CreatePage(false, app.DefaultBook);
        app.TrashPage(keep);
        library.Search.Text = archived.Title;
        Pump(240);
        int count = app.Pages.Count(m => m.Deleted != null);
        Click(library.EmptyTrash);
        Check(library.DialogText.Text.Contains($"全部 {count} ") && library.Results().Count() < count,
            "Filtered trash warns about total scope");
        app.RestorePage(keep);
        Click(library.ConfirmAction);
        Check(library.Dialog.IsVisible && app.Pages.Contains(archived), "Stale confirmation cannot purge changed trash");
        Click(library.CancelAction);
        library.Search.Clear();
        Pump(230);
        var protectedIds = app.Pages.Where(m => m.Deleted == null).Select(m => m.Id).ToHashSet();
        Click(library.EmptyTrash);
        Click(library.ConfirmAction);
        Check(!library.EmptyTrash.IsEnabled && !library.Results().Any() &&
            reader.Load().Select(m => m.Id).ToHashSet().SetEquals(protectedIds), "Clear trash preserves every live page");
        Check(reader.Initialized, "Completed first launch recorded");
        foreach (var live in app.Pages.ToList()) app.TrashPage(live);
        var all = app.Pages.ToArray();
        var stale = new Memo { Id = all.Last().Id, Deleted = DateTimeOffset.Now.AddDays(-1) };
        bool refused = false;
        try { reader.Purge([all.First(), stale]); }
        catch (InvalidOperationException) { refused = true; }
        Check(refused && reader.Load().Count == all.Length, "Stale database entry rolls back the entire purge");
        Check(app.PurgeTrash(all, out _) && reader.Load().Count == 0, "Clear all archived notes including final entry");
        using var empty = new MemoStore(directory);
        Check(empty.Initialized && empty.Load().Count == 0 && empty.LoadBooks().Contains("随身手记"),
            "Reopen an empty library without recreating notes or discarding notebook names");
        library.Close();
    }

    private static void PreviewHome(App app, bool interactive)
    {
        const string work = "工作记录", trips = "旅行手记", ideas = "灵感收集";
        foreach (var name in new[]{ work, trips, ideas }) app.ChangeBook(null, name);
        var note = app.Pages.Single(p => !p.IsList);
        var list = app.Pages.Single(p => p.IsList);
        var now = DateTimeOffset.Now;
        void Fill(Memo page, string name, string title, string body, int minutes, bool favorite = false)
        {
            page.Title = title;
            page.Book = name;
            page.Favorite = favorite;
            page.Updated = now.AddMinutes(-minutes);
            if (page.IsList)
                foreach (var item in body.Split('|')) page.Tasks.Add(new Todo { Text = item.TrimStart('+'), Done = item.StartsWith('+') });
            else page.Body = body.ReplaceLineEndings("\r\n");
            app.EditPage(page,true,false);
        }
        Fill(note, ideas, "冬日光影", "午后的阳光落在书桌上，给窗边的植物拍一组照片。\n\n## 画面细节\n- 玻璃杯在桌上的投影\n- 叶子边缘的透光感\n\n> 留出一点空白，让光影成为主角。", 2, true);
        Fill(list, work, "本周待办", "+整理会议纪要|确认画册的封面|周五前完成初稿", 16);
        Fill(app.CreatePage(false,trips), trips, "海边散步", "沿着海岸线往南走，路过一座白色灯塔。回程去码头旁的咖啡店。", 63);
        Fill(app.CreatePage(false,work), work, "设计讨论", "首页保留足够的留白，缩短从打开页面到开始记录的路径。", 1281);
        Fill(app.CreatePage(true,trips), trips, "出行清单", "+预订车票|给相机充电|带上速写本和铅笔", 1430, true);
        Fill(app.CreatePage(false,ideas), ideas, "阅读随记", "记录喜欢的句子，也记下读到那一页时，脑海里浮现的画面。", 5200);
        var home = app.OpenNotebook();
        var time = DateTime.UtcNow.AddMinutes(4);
        if (interactive)
        {
            home.Title = "笔记本预览 · 临时测试数据";
            Console.WriteLine("Notebook preview is open");
            while (home.IsVisible && DateTime.UtcNow < time) Pump(100);
        }
        else
        {
            app.SetTheme(ThemeFamily.Original, Appearance.Light);
            WithPicker(app, home, picker =>
            {
                CaptureVisual(picker.PickerSurface, "theme-gallery-light");
                picker.SelectFamily(ThemeFamily.Catppuccin);
                picker.SelectMode(Appearance.Dark);
                CaptureVisual(picker.PickerSurface, "theme-gallery-dark");
                Click(picker.Cancel);
            });
            if (Environment.GetEnvironmentVariable("MEMO_THEME_SAMPLES") == "1")
            {
                foreach (var theme in ThemeCatalog.All)
                foreach (var mode in new[] { Appearance.Light, Appearance.Dark })
                {
                    app.SetTheme(theme.Id, mode);
                    CaptureLibrary(home, $"sample-{theme.Id}-{mode}");
                    Snap(app.Windows.OfType<CardWindow>().Single(), $"card-{theme.Id}-{mode}");
                }
            }
            app.SetTheme(ThemeFamily.Original, Appearance.Light);
            CaptureLibrary(home, "demo-home");
            app.SetAppearance(Appearance.Dark);
            CaptureLibrary(home, "demo-night");
            double regularWidth = home.Width;
            home.Width = home.MinWidth;
            CaptureLibrary(home, "demo-night-narrow");
            home.Width = regularWidth;
            Pump(70);
            var card = app.Windows.OfType<CardWindow>().Single();
            // Use enough height to show the sample checklist without clipping.
            card.Height = 232;
            Pump(100);
            Snap(card, "night-note", 1.25);
            card.Slide(new Vector(0, -1));
            Pump(260);
            Snap(card, "night-checklist", 1.25);
            card.Slide(new Vector(0, -1));
            Pump(260);
            home.OpenPage(note);
            Click(home.Document.PreviewButton);
            CaptureLibrary(home,"demo-note");
            var separate = app.OpenSeparate(note)!;
            CaptureVisual(separate.CanvasRoot, "night-separate");
            separate.Close();
            home.OpenPage(list);
            CaptureLibrary(home,"demo-tasks");
            app.SetAppearance(Appearance.Light);
            CaptureLibrary(home,"demo-light-tasks");
        }
        home.Close();
    }

    private static void CaptureLibrary(NotebookWindow home, string name)
    {
        CaptureVisual(home.Shell, name);
    }

    private static void CaptureVisual(FrameworkElement visual, string name)
    {
        Pump(250);
        visual.UpdateLayout();
        var image = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight,
            96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var destination = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(destination);
    }

    private static void TestNotebook(App app, string directory)
    {
        CardWindow? CardFor(Memo page) => app.Windows.OfType<CardWindow>().SingleOrDefault(w => w.Host == page.Owner);
        var home = app.OpenNotebook();
        Check(home.IsVisible && home.Current == null, "Open notebook home");
        Check(home.Results().Count() == app.Pages.Count(p => p.Deleted == null), "All active cards are notebook pages");
        CaptureLibrary(home, "notebook-start");
        int before = app.Pages.Count;
        Check(app.ChangeBook(null, "工作笔记") && app.ChangeBook(null, "旅行手记"), "Create notebooks");
        Check(!app.ChangeBook(null, "工作笔记"), "Duplicate notebook names are rejected");
        home.Navigate(Shelf.Book,"工作笔记");
        home.Create(false);
        var page = home.Current!;
        var doc = home.Document;
        Check(page.Book == "工作笔记" && !page.OnDesktop && CardFor(page) == null, "A new page stays off the desktop");
        doc.PageName.Text = "周五创意会";
        doc.Body.Text = "讨论清单\r\n- 画册的封面配色\r\n- 二月的展览安排\r\n\r\n> 空出半天，去街上收集一些色彩。\r\n\r\n- [ ] 确认样纸";
        doc.Body.CaretIndex = 1;
        doc.ApplyFormat("h1");
        Check(page.Body.StartsWith("# 讨论清单"), "Heading formatting");
        Click(doc.PreviewButton);
        Pump();
        Check(doc.Reader.IsVisible && doc.Blocks.Children.Count >= 6, "Readable note blocks");
        var box = Descendants<CheckBox>(doc.Blocks).Single();
        box.IsChecked = true;
        Click(box);
        Check(page.Body.Contains("- [x] 确认样纸"), "Interactive checkboxes write back to source text");
        Click(doc.Star);
        Click(doc.DesktopButton);
        var card = CardFor(page)!;
        Pump(100);
        Check(page.OnDesktop && page.Favorite && card.IsVisible && card.Editor.NoteText.Text == page.Body &&
            app.Pages.Count == before + 1, "Place one note on the desktop without copying it");
        CaptureLibrary(home, "notebook-reader");
        Click(doc.PreviewButton);
        card.Editor.NoteText.Text += "\r\n和印厂预约打样";
        card.Editor.Heading.Text = "周五创意会 · 会议纪要";
        Check(doc.Body.Text == page.Body && doc.PageName.Text == page.Title, "Card edits reach open notebook");
        doc.Body.Text += "\r\n- 已收到色卡";
        Check(card.Editor.NoteText.Text == page.Body, "Notebook edits reach open card");
        CaptureLibrary(home, "notebook-editor");
        Click(doc.DesktopButton);
        app.RevealAll();
        Check(!page.OnDesktop && CardFor(page) == null && app.Pages.Contains(page) && page.Deleted == null,
            "Unlink preserves the note and tray recall does not republish it");
        home.Navigate(Shelf.Favorites);
        Check(home.Results().Contains(page), "Favorite filter");
        home.Navigate(Shelf.Desktop);
        Check(!home.Results().Contains(page), "Desktop filter");
        home.Search.Text = "和印厂预约";
        Check(home.Results().Single() == page, "Search body across notebooks");
        home.Navigate(Shelf.Book, "旅行手记");
        home.Create(true);
        var tasks = home.Current!;
        doc.PageName.Text = "旅行前的准备";
        foreach (string text in new[] { "把相机电池充满", "预订返程车票", "整理城市地图" })
        {
            doc.NewItem.Text = text;
            Click(doc.SubmitTask);
        }
        Click(doc.DesktopButton);
        Pump(100);
        var list = CardFor(tasks)!;
        Check(list.Editor.ListHeading.Text == tasks.Title && list.Editor.Rows.Items.Count == 3,
            "Named checklist on both surfaces");
        var check = Descendants<CheckBox>(doc.TaskRows).First();
        check.IsChecked = true;
        Click(check);
        Pump(90);
        Check(Descendants<CheckBox>(list.Editor.Rows).First().IsChecked == true, "Notebook completion updates desktop");
        var item = Descendants<CheckBox>(list.Editor.Rows).Last();
        item.IsChecked = true;
        Click(item);
        list.Editor.Draft.Text = "准备一张备用存储卡";
        Pump(70);
        Check(doc.NewItem.Text == tasks.Draft && Descendants<CheckBox>(doc.TaskRows).Last().IsChecked == true,
            "Desktop draft and completion reach notebook");
        CaptureLibrary(home, "notebook-list");
        home.Home();
        Click(list.OpenNote);
        Check(home.Current == tasks && app.Windows.OfType<NotebookWindow>().Count() == 1, "Open a specific page from its card");
        app.HandleRequest(tasks, CardAction.AppendNote);
        var partner = list.Card;
        list.Editor.Heading.Text = "清晨的湖边";
        list.Editor.NoteText.Text = "日出前到达观景平台，用长焦镜头记录水面的薄雾。";
        app.HandleRequest(tasks, CardAction.AppendList);
        var last = list.Card;
        app.SetDesktop(partner, false);
        Check(tasks.Count == 2 && tasks.Front == last && !partner.OnDesktop && partner.Deleted == null,
            "Unlink a non-front stacked page without disturbing its neighbors");
        app.SetDesktop(tasks, false);
        Check(!tasks.OnDesktop && last.Owner == last && CardFor(last)!.IsVisible, "Unlink a stack owner without closing other pages");
        app.TrashPage(last);
        Check(last.Deleted != null && CardFor(last) == null, "Trash a linked note");
        app.TrashPage(page);
        app.RestorePage(page);
        Check(page.Deleted == null && !page.OnDesktop && CardFor(page) == null, "Restore a notebook-only page without a card");
        Check(app.ChangeBook("工作笔记", "项目记录") && page.Book == "项目记录", "Renaming a notebook preserves its pages");
        Check(app.ChangeBook("旅行手记", null) && tasks.Book == app.DefaultBook && tasks.Tasks.Count == 3, "Removing notebook preserves checklists");
        app.SetDesktop(page, true);
        home.Home();
        CaptureLibrary(home, "notebook-home");
        home.Width = 860;
        home.Height = 570;
        Click(home.ListMode);
        CaptureLibrary(home, "notebook-compact");
        home.Navigate(Shelf.Trash);
        Check(home.Results().Contains(last) && !home.Results().Contains(page), "Trash filter");
        home.Close();
        Check(CardFor(page)!.IsVisible, "Close notebook without exiting desktop cards");
        using var read = new MemoStore(directory);
        var loaded = read.Load();
        var stored = loaded.Single(p => p.Id == page.Id);
        Check(stored.OnDesktop && stored.Favorite && stored.Body == page.Body && stored.Book == page.Book &&
            read.LoadBooks().Contains("项目记录"), "Persist pages, desktop links, favorites, notebooks and text");
    }

    private static void TestMultiple(App app, string directory)
    {
        CardWindow[] Windows() => app.Windows.OfType<CardWindow>().ToArray();
        CardWindow Create(bool list)
        {
            var before = Windows();
            app.HandleRequest(before[0].Host, list ? CardAction.NewList : CardAction.NewNote);
            return Windows().Except(before).Single();
        }
        using var read = new MemoStore(directory);
        var window = Create(false);
        var first = window.Host;
        window.Editor.Heading.Text = "创作灵感";
        window.Editor.NoteText.Text = "拍一组午后窗边的光影。";
        app.HandleRequest(first, CardAction.AppendNote);
        var second = window.Card;
        window.Editor.Heading.Text = "周末计划";
        window.Editor.NoteText.Text = "周六沿着河边骑车，去旧书店。";
        Check(first.Count == 2 && !second.IsList && first.Title != second.Title, "Stack two independent notes");
        var tasks = Create(true);
        var third = tasks.Host;
        tasks.Editor.Draft.Text = "买一束向日葵";
        Click(tasks.Editor.Plus);
        app.HandleRequest(third, CardAction.AppendList);
        var fourth = tasks.Card;
        tasks.Editor.Draft.Text = "挑选照片";
        Click(tasks.Editor.Plus);
        tasks.Editor.Draft.Text = "整理相册";
        Click(tasks.Editor.Plus);
        Pump(100);
        var toggle = Descendants<CheckBox>(tasks.Editor.Rows).Last();
        toggle.IsChecked = true;
        Click(toggle);
        Check(third.Count == 2 && third.Tasks.Count == 1 && fourth.Tasks.Count == 2 &&
            !third.Tasks.First().Done && fourth.Tasks.Last().Done, "Two lists keep their own tasks and check marks");
        int beforeMerge = Windows().Length;
        Desktop.Move(tasks.Handle, Desktop.Pixels(window.Handle));
        Check(app.TryStack(tasks) && Windows().Length == beforeMerge - 1, "Merge two whole stacks on drop");
        var pages = new[] { first, second, third, fourth };
        Check(first.Count == 4 && first.Front == fourth && pages.All(p => p.Owner == first) &&
            pages.SequenceEqual(Enumerable.Range(0, 4).Select(first.Page)), "Merged order and visible page");
        var saved = read.Load().Single(c => c.Id == first.Id);
        Check(saved.Count == 4 && saved.SelectedIndex == 3 && saved.Front.Tasks.Last().Done &&
            saved.Page(1).Body == second.Body && saved.Page(2).Tasks.Count == 1, "Reopen four pages in order, with their content");
        for (int i = 0; i < 4; i++)
        {
            if (i == 3) window.Slide(new Vector(-1, 0));
            else window.Slide(new Vector(0, -1));
            window.Tools.Opacity = 1;
            RecordTransition(window, $"slide-{i}");
            Check(window.Card == pages[i] && window.Counter.Text == $"{i+1} / 4", $"Forward page {i+1} and counter");
            Check(window.Card.IsList ? window.Editor.Rows.ItemsSource == pages[i].Tasks :
                window.Editor.NoteText.Text == pages[i].Body, $"Editor shows page {i+1} only");
            Snap(window, $"page-{i}", 1.25);
        }
        window.Slide(new Vector(0, 1));
        Pump(230);
        Check(window.Card == third, "Reverse navigation");
        app.Reveal(first);
        Pump(230);
        window.Slide(new Vector(1, 0));
        Pump(230);
        Check(window.Card == fourth, "Previous from first wraps to last");
        app.Reveal(second);
        Pump(230);
        Check(window.Card == second && window.Editor.Heading.Text == second.Title, "Direct selection from tray");
        app.HandleRequest(second, CardAction.Detach);
        Check(first.Count == 3 && first.Front == third && second.Owner == second &&
            Windows().Any(w => w.Host == second && !w.StackPeek.IsVisible), "Detach middle page without breaking the rest");
        var position = Desktop.Pixels(window.Handle);
        app.Reveal(first);
        Pump(240);
        app.HandleRequest(first, CardAction.Detach);
        var survivor = Windows().Single(w => w.Host == third);
        Check(third.Count == 2 && third.Page(1) == fourth && first.Count == 1 &&
            Desktop.Pixels(survivor.Handle) == position, "Detach owner promotes next page and retains placement");
        var reloaded = read.Load().Single(c => c.Id == third.Id);
        Check(reloaded.Page(1).Id == fourth.Id && reloaded.Front.Id == third.Id, "Promotion persisted");
        app.HandleRequest(third, CardAction.AppendNote);
        app.HandleRequest(third, CardAction.AppendList);
        var added = survivor.Card;
        app.Reveal(fourth);
        Pump(230);
        app.HandleRequest(fourth, CardAction.Delete);
        Check(fourth.Deleted.HasValue && third.Count == 3 && third.Page(2) == added, "Delete one page in a larger stack");
        app.HandleRequest(third, CardAction.Split);
        Check(!third.HasStack && added.Owner == added && Windows().Count(w => w.Host == added) == 1,
            "Split all leaves separate cards");
        Check(read.Load().Where(c => pages.Any(p => p.Id == c.Id)).All(c => !c.HasStack),
            "No old membership after splitting and deleting");
    }

    private static void TestLargeStack(string directory)
    {
        var cards = Enumerable.Range(0, 512).Select(i => new Memo { Title = $"Card {i}", IsList = i % 3 == 0 }).ToArray();
        var root = cards[0];
        foreach (var card in cards.Skip(1)) root.Append(card, true);
        using (var db = new MemoStore(directory)) db.Save(cards);
        using var storage = new MemoStore(directory);
        var loaded = storage.Load().Single(m => m.Id == root.Id);
        Check(loaded.Count == cards.Length && loaded.SelectedIndex == 511 && loaded.Next(1) == 0 &&
            Enumerable.Range(0, cards.Length).All(i => loaded.Page(i).Id == cards[i].Id), "512-page round trip without a fixed cap");
    }

    private static void TestLegacyUpgrade(string root)
    {
        var file = Path.Combine(root, "memo.db");
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                DROP TABLE stack_members;
                ALTER TABLE cards DROP COLUMN selected_index;
                DROP TABLE notebooks;
                ALTER TABLE cards DROP COLUMN notebook;
                ALTER TABLE cards DROP COLUMN favorite;
                ALTER TABLE cards DROP COLUMN on_desktop;
                ALTER TABLE cards DROP COLUMN source_list;
                ALTER TABLE cards DROP COLUMN source_position;
                DROP TABLE note_images;
                ALTER TABLE todos DROP COLUMN remark;
                UPDATE cards SET hidden=0,deleted=NULL;
                PRAGMA user_version=0;
                """;
            cmd.ExecuteNonQuery();
        }
        using var upgraded = new MemoStore(root);
        var records = upgraded.Load();
        var note = records.Single(m => !m.IsList);
        var list = records.Single(m => m.IsList);
        Check(note.Count == 2 && note.Page(1) == list && note.Front == note, "Version 1 upgrade pairs a note with a task list once");
        Check(note.Title.Contains("回家买花") && list.Tasks.Count == 2 && list.Draft == "稍后再写",
            "Upgrade preserves existing text, tasks, and drafts");
        note.Disband();
        upgraded.Save([note]);
        using var reopened = new MemoStore(root);
        Check(reopened.Load().All(m => !m.HasStack), "Reopening a split legacy pair leaves it split");
    }

    // Expose the actual card to desktop accessibility tools without touching the
    // installed app, user's notes, notification area, or single-instance signal.
    private sealed class GesturePreview : App
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            var host = new Memo { Title = "滑动测试" };
            host.Append(new Memo { Title = "第二张便签" }, false);
            host.Append(new Memo { IsList = true, Draft = "第三张待办" }, false);
            host.Append(new Memo { IsList = true, Draft = "第四张待办" }, false);
            Desktop.ChooseSpot(host, []);
            host.X = Math.Max(0, host.X - 470);
            var preview = new CardWindow(host) { ShowInTaskbar = true, ShowActivated = true };
            preview.PreviewKeyDown += (_, key) => { if (key.Key == Key.Escape) preview.Dismiss(); };
            preview.Closed += (_, _) => Shutdown();
            preview.Present(true);
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
            timeout.Tick += (_, _) => { timeout.Stop(); preview.Dismiss(); };
            timeout.Start();
        }
    }

    private static void Run(App app, string directory, bool desktop)
    {
        var opened = app.Windows.OfType<CardWindow>().ToList();
        Check(opened.Count == 1, "First launch shows one stack");
        var note = opened.Single();
        var a = note.Host;
        var b = note.Host.Page(1);
        Check(!a.IsList && b.IsList && note.StackPeek.IsVisible, "Note and tasks share a real stack");
        Snap(note,"blank");
        note.Editor.Heading.Text = "创作灵感";
        note.Editor.NoteText.Text = "收集窗边的光影，做一组冬日照片。\r\n第一张就从书桌开始。";
        Pump(550);
        using (var reader = new MemoStore(Path.Combine(directory,"integration")))
            Check(reader.Load().First().Title == a.Title, "Actual delayed autosave");
        Snap(note, "stack-note", 1.25);
        var rect = Desktop.Pixels(note.Handle);
        Roll(note, -120);
        Roll(note, -120);
        RecordTransition(note, "up");
        Check(note.Card == b && note.Editor.ListView.IsVisible && !note.Editor.NoteView.IsVisible, "One wheel gesture selects tasks once");
        Check(Desktop.Pixels(note.Handle) == rect, "Both pages use identical geometry");
        Snap(note, "stack-list", 1.25);
        using (var read = new MemoStore(Path.Combine(directory, "integration")))
        {
            var saved = read.Load();
            Check(saved[0].Front == saved[1] && saved[1].Owner == saved[0], "Remember active page on restart");
        }
        app.RevealAll();
        Check(note.Card == b, "Tray recall preserves selected page");
        note.Editor.Draft.Text = "留在待办里的草稿";
        Roll(note, 120);
        Pump(270);
        Check(note.Card == a && note.Editor.NoteView.IsVisible && a.Draft == "" && b.Title == "" &&
              b.Draft == "留在待办里的草稿" && a.Body.Contains("收集"), "Independent note and task edits");
        app.HandleRequest(a, CardAction.Split);
        Pump(100);
        var todo = app.Windows.OfType<CardWindow>().Single(w => w.Card == b);
        Check(!note.StackPeek.IsVisible && !todo.StackPeek.IsVisible && !a.HasStack, "No rear edge on single cards");
        using (var read = new MemoStore(Path.Combine(directory, "integration")))
            Check(read.Load().All(c => !c.HasStack), "Explicit split persists");
        Roll(note, -120);
        Check(note.Card == a, "Wheel does not change a standalone card");
        todo.Editor.Draft.Clear();
        var old = Desktop.Pixels(todo.Handle);
        Desktop.Move(todo.Handle, rect);
        Check(app.TryStack(todo), "Drop on the note stacks opposite types");
        Pump(80);
        Check(app.Windows.OfType<CardWindow>().Count() == 1 && note.Card == b && note.StackPeek.IsVisible, "Dropped card is on top");
        note.Slide(new Vector(-1,0));
        Pump(260);
        Check(note.Card == a && note.Editor.NoteView.IsVisible, "Horizontal slide");
        app.HandleRequest(a, CardAction.Split);
        Pump(60);
        todo = app.Windows.OfType<CardWindow>().Single(w => w.Card == b);
        Check(Desktop.Pixels(todo.Handle) == old, "Split restores previous location");
        Check(a.X != b.X || a.Y != b.Y, "Cards have separate initial positions");
        using (var db = new MemoStore(directory))
        {
            Check(db.Load().Count == 0, "Empty Windows SQLite database");
            db.Save([a, b]);
        }
        using var store = new MemoStore(directory);
        var list = store.Load();
        Check(list.Count == 2 && list[0].Body == a.Body && list[1].IsList, "Content after reopening database");
        Pump(280);
        Console.WriteLine($"Note={Desktop.Pixels(note.Handle)}, todo={Desktop.Pixels(todo.Handle)}");
        Check(note.IsVisible && todo.IsVisible && Desktop.Pixels(note.Handle) != Desktop.Pixels(todo.Handle), "Separate native windows");
        foreach (double scale in new double[] { 1, 1.25, 1.5 })
        {
            Snap(note, $"note-{scale * 100}", scale);
            Snap(todo, $"todo-{scale * 100}", scale);
        }
        Check(todo.Editor.Watermark.IsVisible && !todo.Editor.TaskScroll.IsVisible, "Empty task decoration");
        note.Editor.Heading.Text = "回家买花 🌸";
        note.Editor.NoteText.Text += "\r\n保存换行和中文";
        Check(a.Title == note.Editor.Heading.Text && a.Body.EndsWith("中文"), "Chinese and emoji input");
        Click(note.Editor.NotePin);
        Check(note.Topmost && a.Pinned, "Pin on");
        Click(note.Editor.NotePin);
        Check(!note.Topmost && !a.Pinned, "Pin off");
        todo.Editor.Draft.Text = "  ";
        Click(todo.Editor.Plus);
        Check(b.Tasks.Count == 0, "No empty task");
        todo.Editor.Draft.Text = "拍摄书桌上的光影";
        Press(todo.Editor.Draft, Key.ImeProcessed);
        Check(b.Tasks.Count == 0, "IME key not treated as Enter");
        Press(todo.Editor.Draft, Key.Enter);
        Check(b.Tasks.Count == 1 && todo.Editor.Draft.Text == "", "Enter adds a task");
        todo.Editor.Draft.Text = "把照片发给朋友";
        Click(todo.Editor.Plus);
        Pump();
        Check(b.Tasks.Count == 2 && !todo.Editor.Watermark.IsVisible, "Add button and task visibility");
        var check = Descendants<CheckBox>(todo.Editor.Rows).Last();
        check.IsChecked = true; Click(check);
        Pump();
        Check(b.Tasks.Last().Done, "Task completion");
        Snap(todo, "checked");
        check.IsChecked = false; Click(check);
        Check(!b.Tasks.Last().Done, "Undo completion");
        check.IsChecked = true; Click(check);
        b.Hidden = true;
        b.Pinned = true;
        a.Deleted = DateTimeOffset.Now;
        todo.Editor.Draft.Text = "稍后再写";
        store.Save([a,b]);
        using (var reopened = new MemoStore(directory))
        {
            var restored = reopened.Load();
            Check(restored[0].Deleted.HasValue && restored[1].Hidden && restored[1].Pinned, "Hidden, deleted and pinned states");
            Check(restored[1].Tasks.Count == 2 && restored[1].Tasks.Last().Done && restored[1].Draft == "稍后再写", "Preserve tasks and draft");
            restored[0].Deleted = null;
            reopened.Save([restored[0]]);
            Check(store.Load()[0].Deleted == null && store.Load()[0].Title == a.Title, "Restore deleted card without loss");
        }
        using (var lockDb = new SqliteConnection($"Data Source={Path.Combine(directory, "memo.db")};Pooling=False"))
        {
            lockDb.Open();
            using var tx = lockDb.BeginTransaction();
            bool locked = false;
            try { store.Save([a]); } catch (SqliteException) { locked = true; }
            Check(locked, "Locked database detected");
            tx.Rollback();
        }
        a.Deleted = null; b.Hidden = false; b.Pinned = false;
        store.Save([a,b]);
        Check(store.Load()[1].Tasks.Count == 2, "Retry after database unlock");
        Click(Descendants<Button>(todo.Editor.Rows).First());
        Pump();
        Check(b.Tasks.Count == 1, "Task removal");
        a.X = -780; a.Y = 8000; a.Width = 3200; a.Height = 2800;
        foreach (double scale in new double[] { 1, 1.25, 1.5 })
        {
            var area = new System.Drawing.Rectangle(-1920, 0, 1920, 1040);
            Check(area.Contains(Desktop.Fit(a, area, scale)), $"Screen clamping at {scale:P0}");
        }
        Desktop.Remember(note.Handle, a);
        a.Width = 281; a.Height = 139;
        Desktop.Restore(note.Handle, a);
        Pump();
        Check(Math.Abs(note.ActualWidth - 301) < 2 && Math.Abs(note.ActualHeight - 165) < 2, "Native window sizing");
        note.Editor.NoteText.Text = string.Concat(Enumerable.Repeat("一行测试，文字换行与滚动。\r\n", 12));
        Pump();
        Snap(note, "small");
        if (desktop) TestDesktop(note);
        app.HandleRequest(a, CardAction.Hide);
        Check(!note.IsVisible && a.Hidden, "Hide from desktop");
        app.RevealAll();
        Check(note.IsVisible && !a.Hidden, "Tray recall");
        app.HandleRequest(a, CardAction.Delete);
        Check(a.Deleted != null && !note.IsVisible, "Delete from desktop");
        var menu = (System.Windows.Forms.ContextMenuStrip)typeof(App)
            .GetField("trayMenu", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(app)!;
        var where = Desktop.Pixels(todo.Handle).Location;
        menu.Show(where);
        Pump(90);
        var recent = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(m => m.Text == "最近删除");
        Check(recent.DropDownItems.Count == 2, "Trash in the tray contains a note and a removed task");
        recent.DropDownItems.Cast<System.Windows.Forms.ToolStripItem>().Single(i => i.Text!.Contains(a.Label)).PerformClick();
        menu.Close();
        Pump(80);
        var restoredNote = app.Windows.OfType<CardWindow>().Single(w => w.Card == a);
        Check(a.Deleted == null && restoredNote.IsVisible && restoredNote.Editor.NoteText.Text == note.Editor.NoteText.Text, "Recover from recently deleted");
        menu.Show(where);
        Pump();
        menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(m => m.Text == "新建待办").PerformClick();
        menu.Close();
        Pump();
        Check(app.Windows.OfType<CardWindow>().Count() == 3, "New card from menu");
        Click(restoredNote.More);
        Pump();
        var popup = PresentationSource.CurrentSources.Cast<PresentationSource>().Select(p => p.RootVisual)
            .OfType<FrameworkElement>().SelectMany(v => Descendants<ContextMenu>(v)).FirstOrDefault(m => m.IsOpen);
        Check(popup != null && popup.Items.Count >= 6, "Card action menu opens");
        popup!.IsOpen = false;
        app.HandleRequest(a, CardAction.Merge);
        Check(a.HasStack && restoredNote.StackPeek.IsVisible, "Stack via card menu");
        var pair = a.Page(1);
        app.Reveal(pair);
        Pump(240);
        Check(restoredNote.Card == pair, "Tray selects desired page");
        app.HandleRequest(pair, CardAction.Hide);
        Check(!restoredNote.IsVisible && a.Hidden, "Hide both pages");
        app.RevealAll();
        Check(restoredNote.IsVisible && restoredNote.Card == pair, "Show stack after hiding");
        app.HandleRequest(pair, CardAction.Delete);
        Check(pair.Deleted != null && a.Deleted == null && !a.HasStack &&
              !restoredNote.StackPeek.IsVisible && restoredNote.Editor.NoteView.IsVisible, "Delete visible partner only");
        app.Reveal(pair);
        app.HandleRequest(a, CardAction.Merge);
        pair = a.Page(1);
        app.HandleRequest(a, CardAction.Delete);
        Check(pair.Deleted == null && a.Deleted.HasValue && app.Windows.OfType<CardWindow>()
            .Any(w => w.Card == pair && !w.StackPeek.IsVisible), "Delete host keeps other page intact");
    }

    private static void TestDesktop(CardWindow note)
    {
        var rect = Desktop.Pixels(note.Handle);
        var pt = new System.Drawing.Point(rect.Left + 60, rect.Top + 60);
        var cover = new Window { Title = "桌面显示测试", Width = rect.Width + 40, Height = rect.Height + 40,
            Left = note.Left - 20, Top = note.Top - 20, ShowInTaskbar = true };
        cover.Show(); cover.Activate();
        Desktop.Lower(note.Handle);
        Pump(220);
        Check(WindowFromPoint(pt) != note.Handle, "Application covers the unpinned card");
        Console.WriteLine($"Before: foreground={ClassName(GetForegroundWindow())} hit={ClassName(WindowFromPoint(pt))}, bounds={rect}");
        bool visible, minimized;
        bool sent = false;
        try
        {
            ShowDesktopShortcut();
            sent = true;
            Pump(900);
            minimized = IsIconic(new System.Windows.Interop.WindowInteropHelper(cover).Handle);
            Console.WriteLine($"Desktop active={Desktop.IsDesktopActive()}, cover minimized={minimized}, card hit={WindowFromPoint(pt) == note.Handle}, fg={ClassName(GetForegroundWindow())}, hit={ClassName(WindowFromPoint(pt))}");
            Pump(160);
            visible = WindowFromPoint(pt) == note.Handle;
            Check((GetStyle(note.Handle,-20) & 8)==0, "Desktop card never stays topmost");
            Console.WriteLine($"After: {Inspect(note.Handle)} / {Inspect(GetShellWindow())} / hit={ClassName(WindowFromPoint(pt))}");
        }
        finally
        {
            if (sent) ShowDesktopShortcut();
            Pump(800);
            Check(WindowFromPoint(pt) != note.Handle, "Card no longer covers applications after Win+D is reversed");
            cover.Close();
        }
        Check(minimized || visible, "Show desktop reached");
        Check(visible, "Card receives pointer hits on the desktop");
    }
}

using System.Globalization;
using System.Windows.Controls.Primitives;

namespace DesktopMemo;

internal enum Shelf { Home, Desktop, Favorites, Book, Trash }

public partial class NotebookWindow : Window
{
    private readonly App app;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMinutes(1) };
    private string book = "";
    private Shelf shelf;
    private bool listMode, navigating;
    private int type, sort;
    private string? renameFrom;
    private bool deletingBook, moveAfterCreate;
    private Dictionary<Memo,DateTimeOffset?>? pendingPurge;
    private bool emptyingTrash;
    internal Memo? Current => Document.Page;
    internal NotebookWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        ShowAppearance();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Document.Attach(app);
        clickTimer.Tick += CompleteSingleClick;
        refresh.Tick += (_, _) => RefreshLibrary();
        clock.Tick += (_, _) => { if (Current == null) RefreshLibrary(); };
        clock.Start();
        Closed += (_, _) => { CancelPendingOpen(); refresh.Stop(); clock.Stop(); Document.ClearPage(); };
        SaveStatus(app.CurrentSaveStatus);
    }

    private static string NameOf(Shelf target, string notebook) => target switch
    {
        Shelf.Desktop => "桌面卡片",
        Shelf.Favorites => "我的收藏",
        Shelf.Book => notebook.Length == 0 ? Memo.Unfiled : notebook,
        Shelf.Trash => "回收站",
        _ => "首页"
    };

    internal void Home() => Navigate(Shelf.Home);

    internal void ShowAppearance()
    {
        NightSwitch.IsChecked = app.IsDark;
        NightSwitch.ToolTip = app.ToggleLabel + "（Ctrl+Shift+L）";
        AppearancePicker.ToolTip = "外观 · " + App.AppearanceLabel(app.Preference);
        ThemesButton.ToolTip = $"主题 · {ThemeCatalog.Get(app.RenderedFamily).Name}（Ctrl+Shift+T）";
    }

    private void BrowseThemes(object sender, RoutedEventArgs e) => app.OpenThemes(this);

    private void NightClicked(object sender, RoutedEventArgs e) =>
        app.SetAppearance(NightSwitch.IsChecked == true ? Appearance.Dark : Appearance.Light);

    private void ChooseAppearance(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(AppearancePicker);
        foreach (var choice in Enum.GetValues<Appearance>())
            MenuAction(menu, App.AppearanceLabel(choice), app.Preference == choice ? "\uE73E" : "",
                () => app.SetAppearance(choice));
        menu.IsOpen = true;
    }

    internal void Navigate(Shelf target, string notebook = "")
    {
        if (Dialog.Visibility == Visibility.Visible) return;
        CancelPendingOpen();
        navigating = true;
        Document.ClearPage();
        app.Flush();
        Search.Clear();
        shelf = target;
        book = notebook;
        type = 0;
        navigating = false;
        Browse();
    }

    private void Browse()
    {
        Document.ClearPage();
        Document.Visibility = Visibility.Collapsed;
        LibraryView.Visibility = Visibility.Visible;
        Back.Visibility = Visibility.Collapsed;
        PageCrumb.Text = "";
        SetCrumb();
        CollectionScroll.ScrollToHome();
        RefreshLibrary();
    }

    internal void OpenPage(Memo page)
    {
        CancelPendingOpen();
        if (Dialog.Visibility == Visibility.Visible || !app.Pages.Contains(page)) return;
        if (page.Deleted != null) { app.RestorePage(page); RefreshLibrary(); return; }
        if (page != Current) app.Flush();
        Back.Visibility = Visibility.Visible;
        SetCrumb();
        LibraryView.Visibility = Visibility.Collapsed;
        Document.Visibility = Visibility.Visible;
        Document.LoadPage(page);
        RefreshLibrary();
        if (MatchingRemark(page) is { } item) Document.OpenRemark(item);
    }

    private Todo? MatchingRemark(Memo page)
    {
        string term = Search.Text.Trim();
        if (!page.IsList || term.Length == 0 || page.Deleted != null) return null;
        return page.Tasks.FirstOrDefault(t => t.Remark.Contains(term, StringComparison.CurrentCultureIgnoreCase));
    }

    internal void ShowDocumentStatus()
    {
        if (Current is not { } page) return;
        PageCrumb.Text = " /   " + page.PageTitle;
        var summary = page.Summary;
        Status.Text = $"{summary}     ·     编辑于 {page.Updated.ToLocalTime():M月d日 HH:mm}";
    }

    private void SetCrumb()
    {
        var title = NameOf(shelf, book);
        Crumb.Content = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis };
        Crumb.ToolTip = title;
    }

    internal void PageChanged(Memo page)
    {
        if (Current == page && page.Deleted == null)
        {
            Document.SyncContent();
            ShowDocumentStatus();
        }
        SaveStatus(app.CurrentSaveStatus);
        refresh.Stop();
        refresh.Start();
    }

    internal void SaveStatus(string text)
    {
        SaveLabel.Text = text;
        SaveDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            text.Contains("失败") ? "StatusFail" : text.Contains("正在") ? "StatusSaving" : "StatusSaved");
    }

    internal IEnumerable<Memo> Results()
    {
        var query = Search.Text.Trim();
        bool trash = shelf == Shelf.Trash;
        IEnumerable<Memo> items = app.Pages.Where(p => p.Deleted.HasValue == trash);
        if (query.Length != 0)
        {
            bool Has(string s) => s.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            items = items.Where(p => Has(p.PageTitle) || Has(p.PlainBody) || Has(p.Draft) || Has(p.BookName)
                || p.IsRemovedTask && Has(app.SourceName(p))
                || p.Tasks.Any(t => Has(t.Text) || Has(t.Remark)));
        }
        else items = shelf switch
        {
            Shelf.Desktop => items.Where(p => p.OnDesktop),
            Shelf.Book => items.Where(p => p.Book == book),
            Shelf.Favorites => items.Where(p => p.Favorite),
            _ => items
        };
        if (type != 0) items = items.Where(p => p.IsList == (type == 2));
        return sort switch
        {
            1 => items.OrderBy(p => p.PageTitle, StringComparer.CurrentCultureIgnoreCase),
            2 => items.OrderBy(p => trash ? p.Deleted : p.Updated),
            _ => items.OrderByDescending(p => trash ? p.Deleted : p.Updated)
        };
    }

    private void RefreshLibrary()
    {
        refresh.Stop();
        if (Current?.Deleted != null) { Browse(); return; }
        UpdateNavigation();
        if (Current != null)
        {
            Document.SyncContent();
            ShowDocumentStatus();
            return;
        }
        var results = Results().ToList();
        bool searching = !string.IsNullOrWhiteSpace(Search.Text);
        bool trash = shelf == Shelf.Trash;
        string caption = shelf == Shelf.Home ? "我的笔记" : NameOf(shelf, book);
        ViewTitle.Text = searching ? "搜索结果" : caption;
        ViewTitle.ToolTip = ViewTitle.Text;
        DateLine.Text = searching ? (trash ? "搜索回收站" : "在全部笔记中搜索") :
            DateTime.Now.ToString("yyyy年M月d日   dddd", CultureInfo.GetCultureInfo("zh-CN"));
        BookMenu.Visibility = shelf == Shelf.Book && !searching ? Visibility.Visible : Visibility.Collapsed;
        CreateTools.Visibility = trash ? Visibility.Collapsed : Visibility.Visible;
        TrashTools.Visibility = trash ? Visibility.Visible : Visibility.Collapsed;
        EmptyTrash.IsEnabled = trash && app.Pages.Any(p => p.Deleted != null);
        var filters = new[] { AllTypes, NoteType, ListType };
        for (int i = 0; i < filters.Length; i++)
        {
            SetActive(filters[i], i == type);
            filters[i].SetResourceReference(ForegroundProperty, i == type ? "TextMain" : "SoftText");
            filters[i].FontWeight = i == type ? FontWeights.SemiBold : FontWeights.Normal;
        }
        var orderBy = new StackPanel { Orientation = Orientation.Horizontal };
        orderBy.Children.Add(Label(sort == 1 ? "标题排序" : sort == 2 ? "最早优先" : trash ? "最近删除" : "最近编辑"));
        var chevron = Symbol("\uE70D", 10);
        chevron.Margin = new Thickness(7,0,0,0);
        orderBy.Children.Add(chevron);
        Order.Content = orderBy;
        SetActive(GridMode, !listMode);
        SetActive(ListMode, listMode);
        Empty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = searching ? "没有找到匹配的笔记" : type > 0 ? "没有这类笔记" : shelf switch
        {
            Shelf.Desktop => "桌面上还没有卡片", Shelf.Favorites => "还没有收藏", Shelf.Trash => "回收站是空的",
            _ => "这里还没有笔记"
        };
        EmptyGlyph.Text = searching ? "\uE721" : shelf == Shelf.Trash ? "\uE74D" : "\uE8A5";
        EmptyDetail.Text = searching ? "试试标题、正文或待办中的其他关键词" : type > 0 ? "点击「全部」查看其他类型" : shelf switch
        {
            Shelf.Desktop => "打开一篇笔记，点击「放到桌面」", Shelf.Favorites => "点击笔记旁的星标，即可在这里快速打开",
            Shelf.Trash => "删除的笔记和待办会保留在这里", _ => "点击上方的「新建笔记」开始记录"
        };
        Status.Text = $"共 {results.Count} {(trash ? "项" : "篇")}     ·     本地笔记本";
        Tiles.Children.Clear();
        foreach (var page in results) Tiles.Children.Add(BuildTile(page, listMode));
        LayoutTiles();
    }

    private static void SetActive(Button button, bool active)
    {
        if (active) button.SetResourceReference(BackgroundProperty, "ActiveFill");
        else button.ClearValue(BackgroundProperty);
    }

    private void LayoutTiles()
    {
        if (Tiles == null) return;
        int max = Math.Max(1, Tiles.Children.Count);
        int fit = Math.Max(1, (int)(CollectionScroll.ActualWidth / 275));
        Tiles.Columns = listMode ? 1 : Math.Min(Math.Max(2, max), Math.Min(4, fit));
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (ClearSearch == null) return;
        CancelPendingOpen();
        ClearSearch.Visibility = Search.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchKeys.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (navigating) return;
        if (Current != null) { app.Flush(); Browse(); }
        CollectionScroll.ScrollToHome();
        refresh.Stop();
        refresh.Start();
    }

    private void ClearQuery(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    private void CollectionSizeChanged(object sender, SizeChangedEventArgs e) => LayoutTiles();
    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        type = sender == NoteType ? 1 : sender == ListType ? 2 : 0;
        CollectionScroll.ScrollToHome();
        RefreshLibrary();
    }
    private void ChangeLayout(object sender, RoutedEventArgs e)
    {
        listMode = sender == ListMode;
        CollectionScroll.ScrollToHome();
        RefreshLibrary();
    }

    private void ChooseOrder(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(Order);
        string[] options = [shelf == Shelf.Trash ? "最近删除" : "最近编辑", "标题排序", "最早优先"];
        for (int i = 0; i < options.Length; i++)
        {
            int current = i;
            MenuAction(menu, options[i], sort == i ? "\uE73E" : "", () => { sort = current; RefreshLibrary(); });
        }
        menu.IsOpen = true;
    }

    internal static ContextMenu MenuFor(FrameworkElement target) => new()
    {
        PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 4
    };
    internal static void MenuAction(ContextMenu menu, string title, string glyph, Action action)
    {
        var item = new MenuItem
        {
            Header = new TextBlock { Text = title, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis },
            Icon = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"), FontSize = 14, Text = glyph }
        };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void AddBook(object sender, RoutedEventArgs e) => ShowBookDialog(null, false, false);
    internal void CreateBookForPage() => ShowBookDialog(null, false, true);
    private void ManageBook(object sender, RoutedEventArgs e) => BookOptions(BookMenu, book);
    private void BookOptions(FrameworkElement target, string name)
    {
        var menu = MenuFor(target);
        MenuAction(menu,"导入笔记…", "\uE8B5", () => app.ImportNotes(this,name));
        MenuAction(menu,"导出笔记本…", "\uE8B7", () => app.ExportNotes(this,name));
        menu.Items.Add(new Separator());
        MenuAction(menu, "重命名笔记本", "\uE8AC", () => ShowBookDialog(name, false, false));
        if (name != "") MenuAction(menu, "移除笔记本", "\uE74D", () => ShowBookDialog(name, true, false));
        menu.IsOpen = true;
    }
    private void ShowBookDialog(string? name, bool delete, bool move)
    {
        CancelPendingOpen();
        pendingPurge = null;
        renameFrom = name;
        deletingBook = delete;
        moveAfterCreate = move;
        DialogTitle.Text = delete ? "移除笔记本" : name == null ? "新建笔记本" : "重命名笔记本";
        var destination = NameOf(Shelf.Book, app.DestinationAfterRemoval(name ?? ""));
        DialogText.Text = delete ? $"「{name}」中的笔记会移到「{destination}」，桌面卡片也会保留。" : "";
        DialogText.SetResourceReference(TextBlock.ForegroundProperty, "SoftText");
        BookInput.Text = name == null ? "" : NameOf(Shelf.Book, name);
        ConfirmAction.Content = delete ? "移除" : name == null ? "创建" : "保存";
        ConfirmAction.ClearValue(BackgroundProperty);
        ConfirmAction.ClearValue(ForegroundProperty);
        NameBorder.Visibility = delete ? Visibility.Collapsed : Visibility.Visible;
        Dialog.Visibility = Visibility.Visible;
        if (!delete) { BookInput.Focus(); BookInput.SelectAll(); }
        else CancelAction.Focus();
    }

    private void EmptyTrashClick(object sender, RoutedEventArgs e) => ConfirmPurge(null);

    private void ConfirmPurge(Memo? page)
    {
        CancelPendingOpen();
        var targets = app.Pages.Where(p => p.Deleted != null && (page == null || page == p)).ToArray();
        if (targets.Length == 0) return;
        pendingPurge = targets.ToDictionary(p => p, p => p.Deleted);
        emptyingTrash = page == null;
        DialogTitle.Text = emptyingTrash ? "清空回收站？" : page!.IsRemovedTask ? "永久删除这条待办？" : "永久删除这篇笔记？";
        DialogText.Text = page == null
            ? $"将永久删除回收站中的全部 {targets.Length} 个条目，包括未显示的内容。此操作无法撤销。"
            : $"「{page.PageTitle}」及其内容将被永久删除，此操作无法撤销。";
        DialogText.SetResourceReference(TextBlock.ForegroundProperty, "DialogText");
        NameBorder.Visibility = Visibility.Collapsed;
        ConfirmAction.SetResourceReference(BackgroundProperty, "DangerFill");
        ConfirmAction.Foreground = Brushes.White;
        ConfirmAction.Content = emptyingTrash ? "确认清空" : "永久删除";
        Dialog.Visibility = Visibility.Visible;
        CancelAction.Focus();
    }

    private void CancelDialog(object sender, RoutedEventArgs e)
    {
        pendingPurge = null;
        Dialog.Visibility = Visibility.Collapsed;
    }

    private void SubmitDialog(object sender, RoutedEventArgs e)
    {
        if (pendingPurge != null)
        {
            // Do not broaden the user's confirmation if the trash changes from another window.
            if (pendingPurge.Any(kv => kv.Key.Deleted != kv.Value) ||
                (emptyingTrash && pendingPurge.Count != app.Pages.Count(p => p.Deleted != null)))
            {
                DialogText.Text = "回收站内容已变化。请取消，再重新选择要删除的条目。";
                return;
            }
            if (!app.PurgeTrash(pendingPurge.Keys, out string error))
            {
                DialogText.Text = error;
                return;
            }
            CancelDialog(sender,e);
            RefreshLibrary();
            return;
        }
        string? name = deletingBook ? null : BookInput.Text.Trim();
        if (!app.ChangeBook(renameFrom, name))
        {
            DialogText.Text = "请填写一个未使用的笔记本名称。";
            BookInput.Focus();
            return;
        }
        Dialog.Visibility = Visibility.Collapsed;
        if (moveAfterCreate && Current != null && name != null)
        {
            Current.Book = name;
            app.EditPage(Current, true, false);
            RefreshLibrary();
        }
        else if (name == null) Navigate(Shelf.Home);
        else Navigate(Shelf.Book, name);
    }

    internal void Create(bool isList)
    {
        var parent = Current?.Book ?? (shelf == Shelf.Book ? book : app.DefaultBook);
        if (shelf == Shelf.Trash) Home();
        var page = app.CreatePage(isList, parent);
        OpenPage(page);
        Document.FocusTitle();
    }
    private void NewNote(object sender, RoutedEventArgs e) => Create(false);
    private void NewList(object sender, RoutedEventArgs e) => Create(true);
    internal void ReturnToShelf() { app.Flush(); Browse(); }
    private void NavigateBack(object sender, RoutedEventArgs e)
    {
        if (Current != null) ReturnToShelf();
        else Navigate(shelf, book);
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (App.HandleAppearanceKey(e)) return;
        if (Dialog.IsVisible)
        {
            if (e.Key == Key.Enter && BookInput.IsKeyboardFocused) { SubmitDialog(this, e); e.Handled = true; }
            if (e.Key == Key.Escape) { CancelDialog(this, e); e.Handled = true; }
            return;
        }
        if (e.Key == Key.Escape)
        {
            if (Document.CloseFind()) { e.Handled = true; return; }
            if (Document.CloseFocusedRemark()) { e.Handled = true; return; }
            if (Current != null) ReturnToShelf();
            else if (Search.Text.Length > 0) Search.Clear();
            else return;
            e.Handled = true;
            return;
        }
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        switch (e.Key)
        {
            case Key.N: Create(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); break;
            case Key.M when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                app.ImportNotes(this,Current?.Book ?? (shelf == Shelf.Book ? book : app.DefaultBook)); break;
            case Key.S when Current != null && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                app.ExportNote(this,Current); break;
            case Key.F when Current != null: Document.ShowFind(); break;
            case Key.K:
            case Key.F:
                Document.CloseFind(false);
                if (SideWidth.Width.Value == 0) ToggleSidebar(this, e);
                Search.Focus(); Search.SelectAll(); break;
            case Key.S: app.Flush(); break;
            case Key.O when Current != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):
                app.OpenSeparate(Current); break;
            case Key.H: Home(); break;
            default: return;
        }
        e.Handled = true;
    }
    private void ToggleSidebar(object sender, RoutedEventArgs e)
    {
        bool show = SideWidth.Width.Value == 0;
        Sidebar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        SideWidth.Width = new GridLength(show ? 222 : 0);
    }
    private void ChromeChanged(object? sender, EventArgs e)
    {
        if (Shell == null) return;
        var max = WindowState == WindowState.Maximized;
        Shell.Margin = max ? new Thickness(7) : new Thickness(0);
        MaxButton.Content = max ? "\uE923" : "\uE922";
    }
    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseLibrary(object sender, RoutedEventArgs e) => Close();
    private void DeactivatedWindow(object? sender, EventArgs e)
    {
        CancelPendingOpen();
        app.Flush();
    }
}

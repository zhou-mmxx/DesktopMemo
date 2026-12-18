using System.Windows.Automation;

namespace DesktopMemo;

public partial class NotebookWindow
{
    private readonly DispatcherTimer clickTimer = new()
        { Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime) };
    private Memo? pendingOpen;

    private void CancelPendingOpen()
    {
        clickTimer.Stop();
        pendingOpen = null;
    }

    private void CompleteSingleClick(object? sender, EventArgs e)
    {
        var page = pendingOpen;
        CancelPendingOpen();
        if (page != null && page.Deleted == null && IsVisible) OpenPage(page);
    }

    // Keep the tile in place until Windows can distinguish a click from a
    // double-click. Keyboard activation and accessibility invocations open immediately.
    private void WirePageButton(Button button, Memo page)
    {
        bool pointer = false;
        button.ToolTip = $"{page.PageTitle}\n单击阅读，双击在独立窗口打开";
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            pointer = true;
            if (e.ClickCount != 2 || pendingOpen != page) return;
            pointer = false;
            CancelPendingOpen();
            e.Handled = true;
                var editor = app.OpenSeparate(page);
                if (MatchingRemark(page) is { } item) editor?.Document.OpenRemark(item);
        };
        button.Click += (_, _) =>
        {
            if (!pointer) { OpenPage(page); return; }
            pointer = false;
            CancelPendingOpen();
            pendingOpen = page;
            clickTimer.Start();
        };
        button.PreviewMouseRightButtonUp += (_, e) =>
        {
            CancelPendingOpen();
            PageMenu(app, page, button, true);
            e.Handled = true;
        };
    }

    private static TextBlock Label(string value, double size = 13, string color = "BodyText")
    {
        var label = new TextBlock
        {
            Text = value, FontSize = size,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }
    private static TextBlock Symbol(string value, double size = 16, string color = "ControlText")
    {
        var icon = Label(value, size, color);
        icon.FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons");
        icon.TextAlignment = TextAlignment.Center;
        return icon;
    }
    private Button Tool(string icon, string hint, Action action, string color)
    {
        var button = new Button { Style = (Style)FindResource("SmallIcon"), Content = icon,
            ToolTip = hint, FontSize = 15 };
        button.SetResourceReference(ForegroundProperty, color);
        AutomationProperties.SetName(button, hint);
        button.Click += (_, _) => action();
        return button;
    }
    private static void DockIn(DockPanel panel, FrameworkElement child, Dock where)
    {
        DockPanel.SetDock(child, where);
        panel.Children.Add(child);
    }

    private Button SideItem(Panel target, string title, string glyph, bool chosen, Action? click,
        int? number = null, string color = "NavIcon")
    {
        var line = new DockPanel();
        var icon = Symbol(glyph, 16, chosen ? "NavActiveIcon" : color);
        icon.Width = 18;
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockIn(line, icon, Dock.Left);
        if (number != null)
        {
            var n = Label(number.Value.ToString(), 12, chosen ? "NavActiveIcon" : "MutedText");
            n.Margin = new Thickness(5,0,0,0);
            DockIn(line, n, Dock.Right);
        }
        var name = Label(title, 13.5, chosen ? "NavActiveText" : "NavText");
        if (chosen) name.FontWeight = FontWeights.SemiBold;
        line.Children.Add(name);
        var button = new Button
        {
            Style = (Style)FindResource("SideButton"), Content = line
        };
        if (chosen) button.SetResourceReference(BackgroundProperty, "NavActive");
        if (title.Length > 10) button.ToolTip = title;
        AutomationProperties.SetName(button, title);
        if (click != null) button.Click += (_, _) => click();
        target.Children.Add(button);
        return button;
    }

    private void UpdateNavigation()
    {
        Navigation.Children.Clear();
        Bookshelf.Children.Clear();
        Recent.Children.Clear();
        BottomNav.Children.Clear();
        bool location(Shelf tab) => Current == null && shelf == tab && Search.Text.Trim().Length == 0;
        var all = app.Pages.Where(p => p.Deleted == null).OrderByDescending(p => p.Updated).ToList();
        SideItem(Navigation, "首页", "\uE80F", location(Shelf.Home), Home, all.Count);
        SideItem(Navigation, "桌面卡片", "\uE7F4", location(Shelf.Desktop), () => Navigate(Shelf.Desktop), all.Count(p => p.OnDesktop));
        SideItem(Navigation, "我的收藏", "\uE734", location(Shelf.Favorites), () => Navigate(Shelf.Favorites), all.Count(p => p.Favorite));
        var transfer = SideItem(BottomNav, "导入与导出", "\uE8AB", false, null);
        transfer.Click += (_, _) => FileMenu(transfer);
        transfer.ToolTip = "导入 Markdown 或文本，导出笔记和图片";
        SideItem(BottomNav, "回收站", "\uE74D", location(Shelf.Trash), () => Navigate(Shelf.Trash),
            app.Pages.Count(p => p.Deleted != null));
        string[] colors = ["BookGold", "BookGreen", "BookBlue", "BookRed", "BookPurple"];
        int index = 0;
        foreach (string name in app.VisibleBooks)
        {
            var button = SideItem(Bookshelf, NameOf(Shelf.Book, name), "\uE82D",
                location(Shelf.Book) && book == name, () => Navigate(Shelf.Book, name),
                all.Count(p => p.Book == name), colors[index++ % colors.Length]);
            button.PreviewMouseRightButtonUp += (_, e) => { BookOptions(button, name); e.Handled = true; };
        }
        RecentLabel.Visibility = all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var page in all.Take(5))
        {
            var button = SideItem(Recent, page.PageTitle, page.IsList ? "\uE73A" : "\uE8A5", page == Current,
                null, null, "MutedText");
            WirePageButton(button, page);
        }
    }

    internal void FileMenu(FrameworkElement target)
    {
        var menu = MenuFor(target);
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        var destination = Current?.Book ?? (shelf == Shelf.Book ? book : app.DefaultBook);
        MenuAction(menu,"导入笔记…", "\uE8B5", () => app.ImportNotes(this,destination));
        menu.Items.Add(new Separator());
        if (Current is { } page)
            MenuAction(menu, "导出当前笔记…", "\uE74E", () => app.ExportNote(this,page));
        if (Current != null || shelf == Shelf.Book)
            MenuAction(menu, "导出当前笔记本…", "\uE8DE", () => app.ExportNotes(this,destination));
        MenuAction(menu, "导出全部笔记…", "\uE8B7", () => app.ExportNotes(this,null));
        menu.IsOpen = true;
    }

    private static string TimeLabel(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        if (local.Date == DateTime.Today) return $"今天 {local:HH:mm}";
        if (local.Date == DateTime.Today.AddDays(-1)) return $"昨天 {local:HH:mm}";
        return local.ToString(local.Year == DateTime.Today.Year ? "M月d日" : "yyyy年M月d日");
    }

    private UIElement BuildTile(Memo page, bool compact)
    {
        bool trash = page.Deleted != null;
        var tile = new Grid { Margin = new Thickness(7, compact ? 4 : 7, 7, compact ? 4 : 7), Height = compact ? 69 : 185 };
        var inside = new Grid { Margin = new Thickness(17, compact ? 8 : 15, 16, compact ? 8 : 14) };
        inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(35) });
        inside.RowDefinitions.Add(new RowDefinition());
        if (!compact) inside.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });

        var top = new DockPanel { Margin = new Thickness(0, 0, 63, 0) };
        var icon = new Border
        {
            CornerRadius = new CornerRadius(8),
            Width = 32, Height = 32, Margin = new Thickness(0,0,11,0),
            Child = Symbol(page.IsList ? "\uE73A" : "\uE8A5", 17, page.IsList ? "ListIcon" : "NoteIcon")
        };
        icon.SetResourceReference(Border.BackgroundProperty, page.IsList ? "ListTint" : "NoteTint");
        DockIn(top, icon, Dock.Left);
        if (compact)
        {
            var meta = Label($"{page.BookName}    ·    {TimeLabel(page.Deleted ?? page.Updated)}",12,"SoftText");
            meta.MaxWidth = 225;
            meta.Margin = new Thickness(8,0,12,0);
            DockIn(top, meta, Dock.Right);
        }
        var title = Label(page.PageTitle, compact ? 15 : 16, "TextMain");
        title.FontWeight = FontWeights.SemiBold;
        top.Children.Add(title);
        inside.Children.Add(top);
        var summary = new StackPanel { Margin = new Thickness(compact ? 43 : 1, compact ? 0 : 12, 3, 0) };
        Grid.SetRow(summary, 1);
        inside.Children.Add(summary);
        if (page.IsRemovedTask)
        {
            var origin = app.SourceName(page);
            var state = page.Tasks.FirstOrDefault()?.Done == true ? "已完成" : "未完成";
            var detail = Label(compact ? $"单条待办 · {state}  /  来自「{origin}」" : $"单条待办 · {state}",
                compact ? 12 : 13, "TextSecond");
            detail.ToolTip = $"来自「{origin}」";
            summary.Children.Add(detail);
            if (!compact)
            {
                var original = app.Pages.FirstOrDefault(p => p.Id == page.SourceListId);
                var source = Label($"来自「{origin}」", 13, "TextSecond");
                source.Margin = new Thickness(0,5,0,0);
                source.ToolTip = origin;
                summary.Children.Add(source);
                var hint = Label(original == null ? "原清单已永久删除，恢复后新建清单" :
                    original.Deleted != null ? "恢复时将同时还原原清单" : "恢复到原清单", 12, "MutedText");
                hint.ToolTip = hint.Text;
                hint.Margin = new Thickness(0,6,0,0);
                summary.Children.Add(hint);
            }
        }
        else if (MatchingRemark(page) is { } matched)
        {
            if (!compact) summary.Children.Add(Label(matched.Text, 13.5, "TextSecond"));
            var line = Label("备注 · " + matched.RemarkPreview, compact ? 12 : 13, "SoftText");
            line.Margin = new Thickness(0, compact ? 0 : 5, 0, 0);
            summary.Children.Add(line);
        }
        else if (!page.IsList || compact || page.Tasks.Count == 0)
        {
            string text = !page.IsList ? Snippet(page.PlainBody) : page.Tasks.Count > 0 ?
                string.Join("　", page.Tasks.Take(3).Select(t => (t.Done ? "✓ " : "○ ") + t.Text)) : page.Draft;
            bool empty = string.IsNullOrWhiteSpace(text);
            if (empty) text = page.IsList ? "还没有待办事项" : "还没有正文";
            var preview = Label(text, compact ? 12 : 13.5, empty ? "MutedText" : "TextSecond");
            if (compact) preview.Text = preview.Text.ReplaceLineEndings(" ");
            else
            {
                preview.TextWrapping = TextWrapping.Wrap;
                preview.LineHeight = 22;
                preview.MaxHeight = 66;
            }
            var first = !compact && !page.IsList ? NotePicture.Placeholder.Match(page.Body) : null;
            if (first?.Success == true && page.Pictures.TryGetValue(first.Groups[1].Value, out var photo))
            {
                var row = new DockPanel();
                try
                {
                    var thumb = new Image { Source = photo.Decode(192), Width = 75, Height = 60,
                        Stretch = Stretch.UniformToFill, Margin = new Thickness(0,1,10,0),
                        Clip = new RectangleGeometry(new Rect(0,0,75,60),5,5) };
                    DockIn(row, thumb, Dock.Left);
                }
                catch (Exception e) when (PictureView.IsPictureError(e)) { /* Keep the text preview available. */ }
                preview.VerticalAlignment = VerticalAlignment.Top;
                row.Children.Add(preview);
                summary.Children.Add(row);
            }
            else summary.Children.Add(preview);
        }
        else
        {
            foreach (var task in page.Tasks.Take(3))
            {
                var row = new DockPanel { Height = 23 };
                var check = Symbol(task.Done ? "\uE73A" : "\uE739", 13, task.Done ? "Good" : "MutedText");
                check.Margin = new Thickness(0,0,8,0);
                DockIn(row, check, Dock.Left);
                var text = Label(task.Text, 13.5, task.Done ? "Completed" : "BodyText");
                if (task.Done) text.TextDecorations = TextDecorations.Strikethrough;
                row.Children.Add(text);
                summary.Children.Add(row);
            }
        }
        if (!compact)
        {
            var foot = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom };
            var stamp = Label(TimeLabel(page.Deleted ?? page.Updated), 12, "SoftText");
            stamp.Margin = new Thickness(10,0,0,0);
            DockIn(foot, stamp, Dock.Right);
            var bookIcon = Symbol("\uE82D", 13, "SoftText");
            bookIcon.Margin = new Thickness(0,0,6,0);
            DockIn(foot, bookIcon, Dock.Left);
            foot.Children.Add(Label(page.BookName,12,"SoftText"));
            Grid.SetRow(foot, 2);
            inside.Children.Add(foot);
        }
        var open = new Button { Style = (Style)FindResource("PageTile"), Content = inside };
        if (page.PageTitle.Length > 7) open.ToolTip = page.PageTitle;
        AutomationProperties.SetName(open, (trash ? "恢复 " : "打开 ") + page.PageTitle);
        string restore = page.IsRemovedTask ? "恢复待办" : "恢复笔记";
        if (trash)
        {
            open.Click += (_, _) => OpenPage(page);
            open.PreviewMouseRightButtonUp += (_, e) =>
            {
                var menu = MenuFor(open);
                MenuAction(menu, restore, "\uE7A7", () => OpenPage(page));
                MenuAction(menu, "永久删除", "\uE74D", () => ConfirmPurge(page));
                menu.IsOpen = true;
                e.Handled = true;
            };
        }
        else WirePageButton(open, page);
        tile.Children.Add(open);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0,compact ? 11 : 18,11,0)
        };
        if (trash)
        {
            actions.Children.Add(Tool("\uE7A7", restore, () => OpenPage(page), "Good"));
            actions.Children.Add(Tool("\uE74D", "永久删除", () => ConfirmPurge(page), "Danger"));
        }
        else
        {
            actions.Children.Add(Tool(page.Favorite ? "\uE735" : "\uE734", page.Favorite ? "取消收藏" : "收藏",
                () => app.ToggleFavorite(page), page.Favorite ? "Favorite" : "MutedText"));
            actions.Children.Add(Tool("\uE7F4", page.OnDesktop ? "从桌面移除，保留笔记" : "放到桌面",
                () => app.SetDesktop(page, !page.OnDesktop), page.OnDesktop ? "NoteIcon" : "MutedText"));
            if (page.OnDesktop) ((Button)actions.Children[1]).SetResourceReference(BackgroundProperty, "NoteTint");
        }
        tile.Children.Add(actions);
        return tile;
    }

    private static string Snippet(string source)
    {
        if (source.Length > 450) source = source[..(char.IsHighSurrogate(source[449]) ? 449 : 450)];
        return source.Trim();
    }

    internal static void BookPicker(App app, FrameworkElement anchor, Memo page)
    {
        var menu = MenuFor(anchor);
        foreach (var name in app.VisibleBooks)
            MenuAction(menu, NameOf(Shelf.Book, name), page.Book == name ? "\uE73E" : "\uE82D",
                () => { page.Book = name; app.EditPage(page, true, false); });
        menu.Items.Add(new Separator());
        MenuAction(menu, "新建笔记本", "\uE710", () => app.OpenNotebook(page).CreateBookForPage());
        menu.IsOpen = true;
    }

    internal static void PageMenu(App app, Memo page, FrameworkElement anchor, bool tile = false)
    {
        if (page.Deleted != null) return;
        var menu = MenuFor(anchor);
        var owner = GetWindow(anchor);
        bool separate = owner is NoteWindow;
        if (tile || separate)
            MenuAction(menu, "在笔记本中打开", "\uE8A7", () => app.OpenNotebook(page));
        if (!separate)
            MenuAction(menu, "在独立窗口打开", "\uE8A7", () => app.OpenSeparate(page));
        menu.Items.Add(new Separator());
        if (page.OnDesktop)
            MenuAction(menu, "定位桌面卡片", "\uE7F4", () => app.Reveal(page));
        MenuAction(menu, page.OnDesktop ? "从桌面移除" : "放到桌面", "\uE8C8", () => app.SetDesktop(page, !page.OnDesktop));
        MenuAction(menu, page.Favorite ? "取消收藏" : "收藏", "\uE734", () => app.ToggleFavorite(page));
        if (page.IsList && app.LastRemoval(page) is { } removed)
            MenuAction(menu, "撤销移除待办", "\uE7A7", () => app.RestorePage(removed));
        menu.Items.Add(new Separator());
        if (!tile) MenuAction(menu,"导入笔记…", "\uE8B5", () => app.ImportNotes(owner,page.Book));
        MenuAction(menu, "导出当前笔记…", "\uE74E", () => app.ExportNote(owner,page));
        if (separate)
        {
            MenuAction(menu, "主题与外观…", "\uE790", () => anchor.Dispatcher.BeginInvoke(() => app.OpenThemes(GetWindow(anchor))));
            MenuAction(menu, app.ToggleLabel, app.IsDark ? "\uE706" : "\uE708", app.ToggleNight);
        }
        menu.Items.Add(new Separator());
        MenuAction(menu, "移到回收站", "\uE74D", () => app.TrashPage(page));
        menu.IsOpen = true;
    }
}

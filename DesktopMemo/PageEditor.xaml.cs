using System.Text.RegularExpressions;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace DesktopMemo;

public partial class PageEditor : UserControl
{
    private App app = null!;
    private bool updating, preview;
    internal Memo? Page { get; private set; }
    public PageEditor() => InitializeComponent();

    internal void Attach(App app, bool separate = false)
    {
        this.app = app;
        if (separate) OpenWindow.Visibility = Visibility.Collapsed;
    }

    internal void ClearPage()
    {
        CloseFind(false);
        updating = true;
        Page = null;
        Body.BindPage(null);
        TaskRows.ItemsSource = null;
        Blocks.Children.Clear();
        paragraphs.Clear();
        updating = false;
    }

    internal void LoadPage(Memo page)
    {
        if (Page == page) { SyncContent(); return; }
        if (IsKeyboardFocusWithin) Keyboard.ClearFocus();
        ClearPage();
        Page = page;
        updating = true;
        Body.BindPage(page);
        updating = false;
        preview = false;
        PageName.Tag = page.IsList ? "全部待办" : "无标题笔记";
        KindChip.SetResourceReference(Border.BackgroundProperty, page.IsList ? "ListTint" : "NoteTint");
        KindIcon.SetResourceReference(TextBlock.ForegroundProperty, page.IsList ? "ListIcon" : "NoteIcon");
        KindText.SetResourceReference(TextBlock.ForegroundProperty, page.IsList ? "ListIcon" : "NoteIcon");
        KindIcon.Text = page.IsList ? "\uE73A" : "\uE8A5";
        KindText.Text = page.IsList ? "待办清单" : "笔记";
        TaskArea.Visibility = page.IsList ? Visibility.Visible : Visibility.Collapsed;
        OpenTasksOnly = false;
        TaskScroller.ScrollToHome();
        TaskRows.ItemsSource = page.IsList ? page.Tasks : null;
        SyncContent();
        foreach (var field in new[] { PageName, NewItem })
        {
            field.IsUndoEnabled = false;
            field.IsUndoEnabled = true;
            field.CaretIndex = 0;
            field.ScrollToHome();
        }
        ShowMode();
    }

    internal void SyncContent()
    {
        if (Page is not { } page) return;
        updating = true;
        try
        {
            if (PageName.Text != page.Title) PageName.Text = page.Title;
            if (Body.Text != page.Body)
            {
                Body.Text = page.Body;
                if (preview) RenderBlocks();
            }
            if (NewItem.Text != page.Draft) NewItem.Text = page.Draft;
            BookLabel.Text = page.BookName;
            Star.Content = page.Favorite ? "\uE735" : "\uE734";
            Star.SetResourceReference(ForegroundProperty, page.Favorite ? "Favorite" : "MutedText");
            Star.ToolTip = page.Favorite ? "取消收藏" : "收藏笔记";
            DesktopLabel.Text = page.OnDesktop ? "从桌面移除" : "放到桌面";
            DesktopButton.ToolTip = page.OnDesktop ? "只移除桌面卡片，保留笔记" : "在桌面显示这篇笔记";
            DesktopButton.SetResourceReference(BackgroundProperty, page.OnDesktop ? "ActiveFill" : "Honey");
            DesktopButton.SetResourceReference(ForegroundProperty, page.OnDesktop ? "TextMain" : "OnHoney");
            Progress.Text = page.OnDesktop ? page.Owner.Hidden ? "桌面卡片已隐藏" :
                page.Owner.HasStack ? $"桌面叠放 · 第 {page.Owner.IndexOf(page) + 1} 张，共 {page.Owner.Count} 张" :
                "已放到桌面" : "";
            RefreshTaskStatus();
        }
        finally { updating = false; }
    }

    internal void FocusTitle() => Dispatcher.BeginInvoke(() => { PageName.Focus(); PageName.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    private void NameChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || Page == null) return;
        Page.Title = PageName.Text;
        app.EditPage(Page);
    }
    private void BodyChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || Page == null || Body.Text == Page.Body) return;
        Page.Body = Body.Text;
        if (preview) RenderBlocks();
        app.EditPage(Page);
    }
    private void TitleKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Page == null || preview) return;
        if (Page.IsList) NewItem.Focus();
        else { preview = false; ShowMode(); Body.Focus(); }
        e.Handled = true;
    }
    private void OpenWindowClick(object sender, RoutedEventArgs e) { if (Page != null) app.OpenSeparate(Page); }
    private void DesktopClick(object sender, RoutedEventArgs e) { if (Page != null) app.SetDesktop(Page, !Page.OnDesktop); }
    private void FavoriteClick(object sender, RoutedEventArgs e) { if (Page != null) app.ToggleFavorite(Page); }
    private void SelectBook(object sender, RoutedEventArgs e) { if (Page != null) NotebookWindow.BookPicker(app, ChooseBook, Page); }
    private void OptionsClick(object sender, RoutedEventArgs e) { if (Page != null) NotebookWindow.PageMenu(app, Page, PageOptions); }

    private void DraftChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || Page == null) return;
        Page.Draft = NewItem.Text;
        app.EditPage(Page);
    }
    private void NewItemKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        AddTask(sender, e);
        e.Handled = true;
    }
    private void AddTask(object sender, RoutedEventArgs e)
    {
        if (Page == null) return;
        string task = NewItem.Text.Trim();
        if (task.Length != 0)
        {
            app.AddTodo(Page, new Todo { Text = task });
            NewItem.Clear();
            NewItem.IsUndoEnabled = false;
            NewItem.IsUndoEnabled = true;
            app.EditPage(Page, true);
            TaskScroller.ScrollToHome();
        }
        NewItem.Focus();
    }
    private void ItemChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || Page == null || sender is not TextBox { IsKeyboardFocusWithin: true, DataContext: Todo task } field) return;
        task.Text = field.Text;
        app.EditPage(Page);
    }
    private void FinishItem(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Page != null && sender is TextBox { DataContext: Todo task } field &&
            Page.Tasks.Contains(task) && string.IsNullOrWhiteSpace(field.Text))
        {
            task.Text = "未命名待办";
            app.EditPage(Page);
        }
    }
    private void ItemKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers == ModifierKeys.Control && sender is TextBox { DataContext: Todo item })
        {
            OpenRemark(item);
            return;
        }
        NewItem.Focus();
    }
    private void DoneClick(object sender, RoutedEventArgs e)
    {
        if (Page == null || sender is not CheckBox { DataContext: Todo task } box) return;
        task.Done = box.IsChecked == true;
        app.EditPage(Page, true);
    }
    private void RemoveTask(object sender, RoutedEventArgs e)
    {
        if (Page == null || sender is not Button { DataContext: Todo task }) return;
        app.TrashTodo(Page, task);
    }

    private void PageKey(object sender, KeyEventArgs e)
    {
        if (FindBar.IsVisible && e.Key == Key.Escape) { e.Handled = CloseFind(); return; }
        if (FindBar.IsVisible && (e.Key == Key.F3 || e.Key == Key.Enter && FindText.IsKeyboardFocused))
        {
            FindMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
            e.Handled = true;
            return;
        }
        if (Page is { IsList: false } && !preview && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.I)
        {
            e.Handled = true;
            Body.ChooseImages();
            return;
        }
        if (Page == null || Page.IsList || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.E) TogglePreview(this, e);
        else if (!preview && e.Key == Key.V && PageName.IsKeyboardFocused && Body.PastePictureFromTitle()) e.Handled = true;
        else if (!preview && Body.IsKeyboardFocused && e.Key is Key.B or Key.I)
            ApplyFormat(e.Key == Key.B ? "bold" : "italic");
        else return;
        e.Handled = true;
    }
    private void TogglePreview(object sender, RoutedEventArgs e)
    {
        if (Page is not { IsList: false } note) return;
        CloseFind(false);
        double distance = preview ? Reader.ScrollableHeight : Body.ExtentHeight - Body.ViewportHeight;
        double offset = preview ? Reader.VerticalOffset : Body.VerticalOffset;
        double fraction = distance > 0 ? Math.Clamp(offset / distance, 0, 1) : 0;
        preview = !preview;
        ShowMode();
        if (preview) Reader.Focus();
        else Body.Focus();
        bool reading = preview;
        Dispatcher.BeginInvoke(() =>
        {
            if (Page != note || reading != preview) return;
            if (reading) Reader.ScrollToVerticalOffset(fraction * Reader.ScrollableHeight);
            else Body.ScrollToVerticalOffset(fraction * Math.Max(0, Body.ExtentHeight - Body.ViewportHeight));
        }, DispatcherPriority.Loaded);
    }
    private void ShowMode()
    {
        bool isNote = Page?.IsList == false;
        FormatBar.Visibility = isNote && !preview ? Visibility.Visible : Visibility.Collapsed;
        PreviewButton.Visibility = isNote ? Visibility.Visible : Visibility.Collapsed;
        PageName.IsReadOnly = preview;
        ModeLabel.Text = preview ? "编辑" : "预览";
        ModeIcon.Text = preview ? "\uE70F" : "\uE890";
        System.Windows.Automation.AutomationProperties.SetName(PreviewButton, ModeLabel.Text);
        Body.Visibility = isNote && !preview ? Visibility.Visible : Visibility.Collapsed;
        Reader.Visibility = isNote && preview ? Visibility.Visible : Visibility.Collapsed;
        if (preview) RenderBlocks();
        else { Blocks.Children.Clear(); paragraphs.Clear(); }
    }

    private static readonly Dictionary<string, string> Prefixes = new()
    {
        ["h1"] = "# ", ["h2"] = "## ", ["task"] = "- [ ] ", ["bullets"] = "- ", ["quote"] = "> "
    };
    private static readonly Regex PrefixPattern = new(@"^(?:- \[[ xX]\] |##? |- |> )");
    private string CurrentLinePrefix()
    {
        int cursor = Body.SelectionStart;
        int start = cursor == 0 ? 0 : Body.Text.LastIndexOf('\n', cursor - 1) + 1;
        return Body.Text[start..cursor];
    }
    private void BodyKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || Body.SelectionLength != 0) return;
        string line = CurrentLinePrefix();
        string prefix = PrefixPattern.Match(line).Value;
        if (prefix.Length == 0 || prefix[0] == '#') return;
        if (prefix == line)
        {
            Body.Select(Body.CaretIndex - prefix.Length, prefix.Length);
            Body.SelectedText = "";
        }
        else
        {
            int offset = Body.CaretIndex;
            string next = "\r\n" + (prefix.StartsWith("- [") ? "- [ ] " : prefix);
            Body.SelectedText = next;
            Body.CaretIndex = offset + next.Length;
        }
        e.Handled = true;
    }
    private void OnBodyInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Text != "/" || Body.SelectionLength > 0 || CurrentLinePrefix().Length != 0) return;
        e.Handled = true;
        FormatMenu(Body);
    }
    private void MoreFormatsClick(object sender, RoutedEventArgs e) => FormatMenu(MoreFormats);
    private void FormatMenu(FrameworkElement anchor)
    {
        var menu = NotebookWindow.MenuFor(anchor);
        if (anchor == Body)
        {
            var caret = Body.GetRectFromCharacterIndex(Body.CaretIndex);
            if (caret.IsEmpty) caret = new Rect(0,0,1,25);
            menu.Placement = PlacementMode.RelativePoint;
            menu.PlacementRectangle = new Rect(caret.Left, caret.Bottom + 2, 1, 1);
        }
        foreach (var (label, key, icon) in new[] { ("一级标题", "h1", "\uE8D2"), ("二级标题", "h2", "\uE8D2"),
                 ("项目列表", "bullets", "\uE8FD"), ("复选框", "task", "\uE73A"), ("引用", "quote", "\uE8F2"),
                 ("图片", "image", "\uEB9F"), ("分隔线", "line", "\uE738"), ("插入斜杠 /", "slash", "\uE8AC") })
            NotebookWindow.MenuAction(menu, label, icon, () => ApplyFormat(key));
        menu.IsOpen = true;
    }
    private void FormatClick(object sender, RoutedEventArgs e) => ApplyFormat((string)((Button)sender).Tag);
    internal void ApplyFormat(string key)
    {
        if (key == "image") { Body.ChooseImages(); return; }
        Body.Focus();
        int index = Body.SelectionStart;
        string text = Body.SelectedText;
        if (key is "bold" or "italic")
        {
            string marker = key == "bold" ? "**" : "*";
            if (text.Length == 0) text = key == "bold" ? "粗体文字" : "斜体文字";
            Body.SelectedText = marker + text + marker;
            Body.Select(index + marker.Length, text.Length);
        }
        else if (key is "line" or "slash")
        {
            string token = key == "slash" ? "/" : (CurrentLinePrefix().Length > 0 ? "\r\n" : "") + "---\r\n";
            Body.SelectedText = token;
            Body.CaretIndex = index + token.Length;
        }
        else if (Prefixes.TryGetValue(key, out var prefix))
        {
            int from = index - CurrentLinePrefix().Length;
            int to = index + text.Length;
            string selected = Body.Text[from..to];
            string[] lines = selected.ReplaceLineEndings("\n").Split('\n');
            bool remove = lines.All(s => s.StartsWith(prefix, StringComparison.Ordinal));
            string replacement = string.Join("\r\n", lines.Select(s => (remove ? "" : prefix) + PrefixPattern.Replace(s, "")));
            Body.Select(from, to - from);
            Body.SelectedText = replacement;
            Body.CaretIndex = from + replacement.Length;
        }
    }

    // Only render the supported plain-text markup. Never load HTML, XAML or remote resources.
    private void RenderBlocks()
    {
        paragraphs.Clear();
        Blocks.Children.Clear();
        if (Page == null) return;
        if (Page.Body.Length == 0)
        {
            var empty = new TextBlock { Text = "还没有正文" };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "SoftText");
            Blocks.Children.Add(empty);
            return;
        }
        var lines = Page.Body.ReplaceLineEndings("\n").Split('\n');
        int imageNumber = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string source = lines[i];
            if (source == "---")
            {
                var divider = new Border { Height = 1, Margin = new Thickness(0,15,0,15) };
                divider.SetResourceReference(Border.BackgroundProperty, "Divider");
                Blocks.Children.Add(divider);
                continue;
            }
            string prefix = PrefixPattern.Match(source).Value;
            var block = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = prefix == "# " ? 26 : prefix == "## " ? 21 : 16, LineHeight = prefix.StartsWith('#') ? 37 : 27,
                FontWeight = prefix.StartsWith('#') ? FontWeights.Bold : FontWeights.Normal,
                Margin = new Thickness(0, prefix.StartsWith('#') ? 9 : 1, 0, 3)
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "BodyText");
            paragraphs.Add(block);
            if (prefix == "- ") block.Inlines.Add(new Run("•   "));
            foreach (var (span, placement) in PicturePlacement.Split(source[prefix.Length..], Page))
            {
                if (placement != null)
                {
                    int index = imageNumber++;
                    var picture = new PictureView(placement, Reader, 490)
                    {
                        ResizePicture = width => Body.ResizeAt(index, width),
                        Gallery = () => Body.Gallery(index)
                    };
                    block.Inlines.Add(new InlineUIContainer(picture));
                    continue;
                }
                foreach (var part in Regex.Split(span, @"(\*\*[^*]+\*\*|\*[^*]+\*)"))
                {
                    if (part.Length >= 5 && part.StartsWith("**") && part.EndsWith("**")) block.Inlines.Add(new Bold(new Run(part[2..^2])));
                    else if (part.Length >= 3 && part.StartsWith('*') && part.EndsWith('*')) block.Inlines.Add(new Italic(new Run(part[1..^1])));
                    else if (part.Length != 0) block.Inlines.Add(new Run(part));
                }
            }
            if (prefix == "> ")
            {
                var quote = new Border { BorderThickness = new Thickness(3,0,0,0),
                    Padding = new Thickness(13,3,0,3), Margin = new Thickness(0,5,0,5), Child = block };
                quote.SetResourceReference(Border.BorderBrushProperty, "Quote");
                Blocks.Children.Add(quote);
            }
            else if (prefix.StartsWith("- ["))
            {
                var row = new DockPanel();
                bool done = prefix[3] != ' ';
                var check = new CheckBox { Style = (Style)FindResource("TaskCheck"), IsChecked = done,
                    Margin = new Thickness(0,0,8,0), VerticalAlignment = VerticalAlignment.Top };
                if (done) block.TextDecorations = TextDecorations.Strikethrough;
                int line = i;
                check.Click += (_, _) =>
                {
                    if (Page == null) return;
                    lines[line] = (check.IsChecked == true ? "- [x] " : "- [ ] ") + source[prefix.Length..];
                    Page.Body = string.Join("\r\n", lines);
                    app.EditPage(Page, true);
                };
                row.Children.Add(check);
                row.Children.Add(block);
                Blocks.Children.Add(row);
            }
            else Blocks.Children.Add(block);
        }
    }
}

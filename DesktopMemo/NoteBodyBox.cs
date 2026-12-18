using System.Text;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace DesktopMemo;

// RichTextBox serializes visuals for Undo. Keep the view out of XAML and
// let the inline carry the actual picture along with the edit history.
public sealed class NoteInlineHost : FrameworkElement
{
    internal FrameworkElement? Child { get; private set; }
    internal void Attach(FrameworkElement picture)
    {
        Child = picture;
        AddLogicalChild(picture);
        AddVisualChild(picture);
        InvalidateMeasure();
    }
    protected override int VisualChildrenCount => Child == null ? 0 : 1;
    protected override System.Windows.Media.Visual GetVisualChild(int index) =>
        index == 0 && Child != null ? Child : throw new ArgumentOutOfRangeException(nameof(index));
    protected override Size MeasureOverride(Size availableSize)
    {
        Child?.Measure(availableSize);
        return Child?.DesiredSize ?? default;
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}

// Selection offsets refer to visible runs, not to the Markdown delimiters in
// Text. Pictures retain their existing opaque reference for clipboard mapping.
public sealed partial class NoteBodyBox : RichTextBox
{
    private Memo? page;
    private string? cached, visible;
    private bool loading;
    internal Func<IDataObject?> ReadClipboard { get; set; } = Clipboard.GetDataObject;
    internal Action<IDataObject> WriteClipboard { get; set; } = data => Clipboard.SetDataObject(data, true);
    private const string Break = "\r\n";
    private readonly record struct Part(TextPointer Start, TextPointer End, string Value,
        bool Plain = false, int Style = 0, bool Prefix = false);
    public static readonly DependencyProperty IsBlankProperty =
        DependencyProperty.Register(nameof(IsBlank), typeof(bool), typeof(NoteBodyBox), new PropertyMetadata(true));
    public bool IsBlank => (bool)GetValue(IsBlankProperty);

    public NoteBodyBox()
    {
        Document.PagePadding = new Thickness(2,0,2,0);
        Document.TextAlignment = TextAlignment.Left;
        IsDocumentEnabled = true;
        AllowDrop = false;
        InitializeFormatting();
        CommandManager.AddPreviewExecutedHandler(this, InterceptClipboard);
        CommandManager.AddPreviewCanExecuteHandler(this, ClipboardAvailable);
        // Native imports of HTML, XAML and RTF must not bypass the image reader.
        DataObject.AddPastingHandler(this, (_, e) => e.CancelCommand());
        ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;
            OpenEditMenu();
        };
    }

    internal void BindPage(Memo? value)
    {
        if (page == value) return;
        page = value;
        Text = value?.Body ?? "";
        CaretIndex = 0;
        ScrollToHome();
    }

    protected override void OnTextChanged(TextChangedEventArgs e)
    {
        visible = null;
        if (!loading) cached = null;
        SetValue(IsBlankProperty, Text.Length == 0);
        base.OnTextChanged(e);
        if (!loading && !formatting && e.UndoAction is not (UndoAction.Undo or UndoAction.Redo) &&
            CaretPosition?.Paragraph is { } current &&
            (CaretPosition.Parent is Run { Text: var text } && text.EndsWith('*') ||
             current.Inlines.FirstInline is Run candidate && NoteMarkup.Line(candidate.Text).Kind.Length != 0 ||
             Kind(current) == NoteMarkup.Bullet && current.Inlines.FirstInline?.NextInline is Run item && item.Text.EndsWith(' ')))
            ScheduleRender(current, true);
        if (!loading) FormatChanged?.Invoke();
    }

    private IEnumerable<Part> Parts()
    {
        TextPointer? priorEnd = null;
        var p = Document.ContentStart;
        while (p != null && p.CompareTo(Document.ContentEnd) < 0)
        {
            var next = p.GetNextContextPosition(LogicalDirection.Forward);
            if (next == null) break;
            var context = p.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.Text)
                yield return new Part(p,next,p.GetTextInRun(LogicalDirection.Forward),true, Emphasis(p));
            else if (context == TextPointerContext.ElementStart)
            {
                switch (p.GetAdjacentElement(LogicalDirection.Forward))
                {
                    case Paragraph paragraph:
                        if (priorEnd != null) yield return new Part(priorEnd, ContentStart(paragraph), Break);
                        if (Kind(paragraph) is { Length: > 0 } kind)
                            yield return new Part(paragraph.ContentStart, ContentStart(paragraph), kind, Prefix:true);
                        priorEnd = paragraph.ContentEnd;
                        break;
                    case LineBreak line:
                        yield return new Part(line.ElementStart, line.ElementEnd, Break);
                        next = line.ElementEnd;
                        break;
                    case InlineUIContainer { Tag: string marker, Child: Grid decoration } control:
                        if (decoration.Children.Count != 1 || decoration.Children[0] is not NoteInlineHost { Child: not null })
                            AttachMarker(decoration, control, marker);
                        next = control.ElementEnd;
                        break;
                    case InlineUIContainer { Tag: PicturePlacement placement, Child: Grid grid } inline:
                        // WPF may replace a custom visual with an empty Grid on undo.
                        if (grid.Children.Count != 1 || grid.Children[0] is not NoteInlineHost { Child: not null })
                        {
                            grid.Children.Clear();
                            AttachView(grid, inline, placement);
                        }
                        page?.Pictures.TryAdd(placement.Photo.Id, placement.Photo);
                        yield return new Part(inline.ElementStart, inline.ElementEnd, placement.Token);
                        next = inline.ElementEnd;
                        break;
                }
            }
            p = next;
        }
    }

    internal string VisibleText => visible ??= string.Concat(Parts().Where(p => !p.Prefix).Select(p => p.Value));

    private string Source(int from = 0, int to = int.MaxValue)
    {
        var value = new StringBuilder();
        int offset = 0, style = 0;
        void Switch(int desired)
        {
            if (style != desired) value.Append('*', style ^ desired);
            style = desired;
        }
        foreach (var part in Parts())
        {
            if (offset >= to) break;
            if (part.Prefix)
            {
                if (offset >= from) { Switch(0); value.Append(part.Value); }
                continue;
            }
            int end = offset + part.Value.Length;
            if (end > from)
            {
                var segment = part.Value.AsSpan(Math.Max(0,from-offset), Math.Min(end,to) - Math.Max(offset,from));
                if (part.Style == 0) { Switch(0); value.Append(segment); }
                else
                {
                    var trimmed = segment.Trim();
                    if (trimmed.Length == 0) value.Append(segment);
                    else
                    {
                        int left = segment.Length - segment.TrimStart().Length;
                        value.Append(segment[..left]);
                        Switch(part.Style);
                        value.Append(trimmed);
                        if (left + trimmed.Length < segment.Length)
                        {
                            Switch(0);
                            value.Append(segment[(left+trimmed.Length)..]);
                        }
                    }
                }
            }
            offset = end;
        }
        Switch(0);
        return value.ToString();
    }

    public string Text
    {
        get => cached ??= Source();
        set
        {
            // A whole-document replacement comes from navigation or another
            // window. Do not put stale snapshots of the other editor in Undo.
            loading = true;
            IsUndoEnabled = false;
            try
            {
                using var change = DeclareChangeBlock();
                Document.Blocks.Clear();
                foreach (var line in value.ReplaceLineEndings("\n").Split('\n'))
                {
                    var paragraph = new Paragraph { Margin = new Thickness(0) };
                    var (kind, content) = NoteMarkup.Line(line);
                    SetKind(paragraph, kind);
                    if (kind == NoteMarkup.Code) paragraph.Inlines.Add(new Run(content));
                    else foreach (var inline in ReadInlines(content)) paragraph.Inlines.Add(inline);
                    Document.Blocks.Add(paragraph);
                }
                cached = value;
                visible = null;
            }
            finally { IsUndoEnabled = true; loading = false; }
            FormatChanged?.Invoke();
        }
    }

    private int Offset(TextPointer point)
    {
        int offset = 0;
        foreach (var part in Parts())
        {
            if (part.Prefix) continue;
            if (point.CompareTo(part.Start) <= 0) break;
            if (point.CompareTo(part.End) < 0)
                return offset + (part.Plain ? part.Start.GetOffsetToPosition(point) : 0);
            offset += part.Value.Length;
        }
        return offset;
    }

    private TextPointer At(int index)
    {
        int remaining = Math.Max(index, 0);
        foreach (var part in Parts())
        {
            if (part.Prefix) continue;
            if (remaining == 0) return part.Start;
            if (remaining <= part.Value.Length)
                return part.Plain ? part.Start.GetPositionAtOffset(remaining) : part.End;
            remaining -= part.Value.Length;
        }
        return Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
    }

    public int SelectionStart => Offset(Selection.Start);
    public int SelectionLength => Offset(Selection.End) - SelectionStart;
    public int CaretIndex
    {
        get => Offset(CaretPosition);
        set => Select(value, 0);
    }
    public string SelectedText
    {
        get => VisibleText.Substring(SelectionStart, SelectionLength);
        set => Replace(value);
    }
    public void Select(int start, int length) => Selection.Select(At(start), At(start+length));
    public Rect GetRectFromCharacterIndex(int index) => At(index).GetCharacterRect(LogicalDirection.Forward);
    public int GetCharacterIndexFromPoint(Point position, bool snap)
    {
        var point = GetPositionFromPoint(position, snap);
        return point == null ? -1 : Offset(point);
    }

    private InlineUIContainer MakeInline(PicturePlacement picture, TextPointer? at = null)
    {
        var host = new Grid();
        var container = at == null ? new InlineUIContainer(host) : new InlineUIContainer(host, at);
        container.Tag = picture;
        container.BaselineAlignment = BaselineAlignment.Center;
        AttachView(host, container, picture);
        return container;
    }

    private void AttachView(Grid grid, InlineUIContainer container, PicturePlacement picture)
    {
        var element = new PictureView(picture, this, FontSize < 16 ? 190 : 430);
        element.Gallery = () => Gallery(Images().IndexOf(container));
        if (FontSize >= 16)
            element.ResizePicture = width => ResizePicture(container, width);
        var host = new NoteInlineHost();
        host.Attach(element);
        grid.Children.Add(host);
        element.SelectPicture = () =>
        {
            Focus();
            Selection.Select(container.ElementStart, container.ElementEnd);
        };
        element.RemovePicture = () =>
        {
            element.SelectPicture();
            Replace("");
        };
    }

    private List<InlineUIContainer> Images() => Parts()
        .Where(p => !p.Prefix && !p.Plain && p.Value != Break)
        .Select(p => p.Start.GetAdjacentElement(LogicalDirection.Forward))
        .OfType<InlineUIContainer>().ToList();

    internal (List<NotePicture> Photos, int Index) Gallery(int index) =>
        (Images().Select(i => ((PicturePlacement)i.Tag).Photo).ToList(), index);

    internal void ResizeAt(int index, int width)
    {
        if (Images().ElementAtOrDefault(index) is { } container) ResizePicture(container, width);
    }

    private void ResizePicture(InlineUIContainer container, int width)
    {
        if (container.Tag is not PicturePlacement placement || container.Parent == null || placement.Width == width) return;
        var oldOffset = VerticalOffset;
        Selection.Select(container.ElementStart, container.ElementEnd);
        Replace((placement with { Width = width }).Token);
        if (IsVisible) ScrollToVerticalOffset(oldOffset);
    }

    private void Replace(string value)
    {
        using (DeclareChangeBlock())
        {
            Selection.Text = "";
            foreach (var (text, picture) in PicturePlacement.Split(value, page))
            {
                if (picture == null)
                {
                    // TextRange.Text can silently discard a trailing line break
                    // at the end of a document. Insert paragraph breaks explicitly.
                    var lines = text.ReplaceLineEndings("\n").Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (i > 0)
                        {
                            var next = Selection.End.InsertParagraphBreak();
                            Selection.Select(next, next);
                        }
                        if (lines[i].Length == 0) continue;
                        Selection.Text = lines[i];
                        Selection.Select(Selection.End, Selection.End);
                    }
                }
                else
                {
                    var inline = MakeInline(picture, Selection.End);
                    Selection.Select(inline.ElementEnd, inline.ElementEnd);
                }
            }
        }
    }

    internal void InsertPictures(IReadOnlyList<NotePicture> images)
    {
        if (page == null || page.IsList || images.Count == 0) return;
        string source = VisibleText;
        int start = SelectionStart;
        int end = start + SelectionLength;
        foreach (var picture in images) page.Pictures.TryAdd(picture.Id, picture);
        string prefix = start > 0 && source[start-1] != '\n' ? Break : "";
        string suffix = end < source.Length && source[end] is '\n' or '\r' ? "" : Break;
        Replace(prefix + string.Join(Break, images.Select(p => p.Token)) + suffix);
        Focus();
        CaretPosition.Paragraph?.BringIntoView();
    }

    internal void ChooseImages()
    {
        if (page == null || page.IsList) return;
        var picker = new OpenFileDialog { Title = "插入图片", Filter = NotePicture.FileFilter, Multiselect = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true)
            PictureView.TryAction(() => InsertPictures(picker.FileNames.Select(NotePicture.FromFile).ToList()));
    }

    internal bool PasteFrom(IDataObject data, bool requirePicture = false)
    {
        if (page == null || page.IsList) return false;
        var (text, pictures) = PictureClipboard.Read(data);
        if (pictures.Count == 0 && (requirePicture || text.Length == 0)) return false;
        if (text == "") InsertPictures(pictures);
        else
        {
            foreach (var image in pictures) page.Pictures.TryAdd(image.Id, image);
            PasteMarkup(text);
        }
        return true;
    }

    internal void PasteContent() => PictureView.TryAction(() =>
    {
        if (ReadClipboard() is { } data) PasteFrom(data);
    });

    // A new note initially focuses its title. Route images to the body while
    // leaving ordinary text pastes to the title's normal TextBox command.
    internal bool PastePictureFromTitle()
    {
        bool handled = false;
        PictureView.TryAction(() =>
        {
            if (ReadClipboard() is not { } data) return;
            handled = PasteFrom(data, true);
            if (handled) Focus();
        });
        return handled;
    }

    internal void CopyContent(bool cut)
    {
        if (Selection.IsEmpty || page == null) return;
        PictureView.TryAction(() =>
        {
            WriteClipboard(PictureClipboard.Create(Source(SelectionStart, Offset(Selection.End)), page.Pictures));
            if (cut) Replace("");
        });
    }

    private void ClipboardAvailable(object sender, CanExecuteRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Paste ||
            (e.Command == ApplicationCommands.Copy || e.Command == ApplicationCommands.Cut) && !Selection.IsEmpty)
        {
            e.CanExecute = true;
            e.Handled = true;
        }
    }
    private void InterceptClipboard(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command == ApplicationCommands.Copy) CopyContent(false);
        else if (e.Command == ApplicationCommands.Cut) CopyContent(true);
        else if (e.Command == ApplicationCommands.Paste) PasteContent();
        else return;
        e.Handled = true;
    }

    internal void OpenEditMenu()
    {
        var menu = NotebookWindow.MenuFor(this);
        menu.Placement = PlacementMode.MousePoint;
        if (!Selection.IsEmpty)
        {
            NotebookWindow.MenuAction(menu, "剪切", "\uE8C6", () => CopyContent(true));
            NotebookWindow.MenuAction(menu, "复制", "\uE8C8", () => CopyContent(false));
        }
        NotebookWindow.MenuAction(menu, "粘贴", "\uE77F", PasteContent);
        NotebookWindow.MenuAction(menu, "插入图片…", "\uEB9F", ChooseImages);
        NotebookWindow.MenuAction(menu, "全选", "\uE8B3", SelectAll);
        menu.IsOpen = true;
    }
}

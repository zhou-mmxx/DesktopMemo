using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using static DesktopMemo.NoteMarkup;

namespace DesktopMemo;

public sealed partial class NoteBodyBox
{
    private bool formatting;
    private Paragraph? activeParagraph;
    internal event Action? FormatChanged;
    private static readonly Dictionary<string,string> Kinds = new()
    {
        ["h1"] = Heading, ["h2"] = Subheading, ["bullets"] = Bullet, ["task"] = Task, ["quote"] = Quote
    };

    private static int Emphasis(TextPointer position) =>
        (position.Parent is Run run ? (run.FontWeight == FontWeights.Bold ? NoteMarkup.Bold : 0) |
            (run.FontStyle == FontStyles.Italic ? NoteMarkup.Italic : 0) : 0);

    private static string Kind(Paragraph paragraph) =>
        paragraph.Inlines.FirstInline is InlineUIContainer { Tag: string marker } ? marker :
            paragraph.Tag is string tag && tag != "Done" ? tag : "";

    private static TextPointer ContentStart(Paragraph paragraph) =>
        paragraph.Inlines.FirstInline is InlineUIContainer { Tag: string } marker ?
            marker.ElementEnd : paragraph.ContentStart;

    private IEnumerable<Inline> ReadInlines(string source, Func<TextPointer>? insertAt = null)
    {
        foreach (var (text, picture) in PicturePlacement.Split(source, page))
        {
            if (picture != null) { yield return MakeInline(picture,insertAt?.Invoke()); continue; }
            foreach (var (value, style) in Spans(text))
            {
                var run = insertAt == null ? new Run(value) : new Run(value, insertAt());
                if ((style & NoteMarkup.Bold) != 0) run.FontWeight = FontWeights.Bold;
                if ((style & NoteMarkup.Italic) != 0) run.FontStyle = FontStyles.Italic;
                yield return run;
            }
        }
    }

    private void AttachMarker(Grid grid, InlineUIContainer marker, string kind)
    {
        grid.Children.Clear();
        var host = new NoteInlineHost();
        if (kind == Bullet)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Margin = new Thickness(4,0,10,0) };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, FontSize < 16 ? "Pencil" : "BodyText");
            host.Attach(dot);
        }
        else
        {
            var check = new CheckBox { IsChecked = kind == Checked, Style = (Style)FindResource("TaskCheck"),
                Margin = new Thickness(0,0,6,0), ToolTip = "切换完成状态", Focusable = false };
            System.Windows.Automation.AutomationProperties.SetName(check, "笔记复选框");
            check.Click += (_, _) =>
            {
                if (marker.Parent is not Paragraph line || line.Parent != Document) return;
                using var change = DeclareChangeBlock();
                SetKind(line, check.IsChecked == true ? Checked : Task);
            };
            host.Attach(check);
        }
        grid.Children.Add(host);
    }

    // WPF only tracks certain paragraph property changes for Undo. Swap a
    // formatted block as a unit so its metadata, adornments and runs undo together.
    private Paragraph SetKind(Paragraph line, string kind)
    {
        if (line.Parent == Document)
        {
            var replacement = SetKind(new Paragraph(),kind);
            Document.Blocks.InsertBefore(line,replacement);
            foreach (var inline in line.Inlines.ToArray())
            {
                if (inline is InlineUIContainer { Tag: string }) continue;
                line.Inlines.Remove(inline);
                replacement.Inlines.Add(inline);
            }
            Document.Blocks.Remove(line);
            return replacement;
        }
        bool header = kind.StartsWith('#');
        if (header || kind is Quote or Divider or Code) line.Tag = kind;
        if (header)
        {
            line.FontSize = kind switch
            {
                Heading => FontSize < 16 ? 21 : 26,
                Subheading => FontSize < 16 ? 18 : 21,
                _ => Math.Max(FontSize, FontSize + 6 - kind.Length)
            };
            line.FontWeight = FontWeights.SemiBold;
            line.LineHeight = line.FontSize + 11;
        }
        else
        {
            line.ClearValue(TextElement.FontSizeProperty);
            line.ClearValue(TextElement.FontWeightProperty);
            line.ClearValue(Block.LineHeightProperty);
        }
        line.Margin = kind switch
        {
            Heading or Subheading => new Thickness(0,5,0,4),
            Quote => new Thickness(0,5,0,5),
            Divider => new Thickness(0,1,0,11),
            _ => new Thickness(0)
        };
        line.BorderThickness = kind == Quote ? new Thickness(3,0,0,0) :
            kind == Divider ? new Thickness(0,0,0,1) : new Thickness(0);
        line.Padding = kind == Quote ? new Thickness(13,3,0,3) : new Thickness(0);
        if (kind is Quote or Divider) line.SetResourceReference(Block.BorderBrushProperty, kind == Quote ? "Quote" : "Divider");
        else line.ClearValue(Block.BorderBrushProperty);
        if (kind == Checked)
        {
            line.SetResourceReference(TextElement.ForegroundProperty, FontSize < 16 ? "CardMuted" : "Completed");
            line.Tag = "Done";
        }
        if (kind == Code)
        {
            line.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            line.SetResourceReference(TextElement.BackgroundProperty, "ToolbarSurface");
            line.Padding = new Thickness(10,1,10,1);
        }
        if (kind is Bullet or Task or Checked)
        {
            var grid = new Grid();
            var marker = new InlineUIContainer(grid) { Tag = kind, BaselineAlignment = BaselineAlignment.Center };
            AttachMarker(grid, marker, kind);
            if (line.Inlines.FirstInline is { } first) line.Inlines.InsertBefore(first, marker);
            else line.Inlines.Add(marker);
        }
        return line;
    }

    private void InitializeFormatting()
    {
        SelectionChanged += (_, _) =>
        {
            var previous = activeParagraph;
            activeParagraph = CaretPosition.Paragraph;
            if (loading || formatting) return;
            if (previous != null && previous != activeParagraph) ScheduleRender(previous);
            FormatChanged?.Invoke();
        };
        LostKeyboardFocus += (_, _) => { if (activeParagraph is { } line) ScheduleRender(line); };
        PreviewKeyDown += FormatKey;
    }

    private void ScheduleRender(Paragraph line, bool allowActive = false)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (loading || formatting || line.Parent != Document || !allowActive &&
                IsKeyboardFocusWithin && CaretPosition.Paragraph == line) return;
            CommitMarkup(line);
        }, DispatcherPriority.Background);
    }

    // Convert only complete, newly typed markers in the affected paragraph.
    // Keep the rest of the document, the IME composition and undo history intact.
    internal void CommitMarkup(Paragraph line)
    {
        if (line.Parent != Document || loading || formatting || Kind(line) == Code) return;
        bool bullet = Kind(line) == Bullet;
        var first = (bullet ? line.Inlines.FirstInline?.NextInline : line.Inlines.FirstInline) as Run;
        var (kind, content) = Line((bullet ? Bullet : "") + (first?.Text ?? ""));
        bool convertBlock = first != null && kind.Length != 0 &&
            (Kind(line) == "" || bullet && kind is Task or Checked or Divider) &&
            (kind != Divider || line.Inlines.Count == (bullet ? 2 : 1));
        var runs = line.Inlines.OfType<Run>().Where(r => r.Text.Contains('*') &&
            Spans(r.Text).Any(piece => piece.Style != 0)).ToArray();
        if (!convertBlock && runs.Length == 0) return;
        formatting = true;
        try
        {
            using var change = DeclareChangeBlock();
            bool here = Selection.IsEmpty && CaretPosition.Paragraph == line;
            int offset = here ? Offset(CaretPosition) - Offset(ContentStart(line)) : 0;
            Run? resume = null;
            int removed = convertBlock ? first!.Text.Length - content.Length : 0;
            if (convertBlock)
            {
                first!.Text = content;
                line = SetKind(line, kind);
            }
            foreach (var run in runs)
            {
                int runStart = Offset(run.ContentStart) - Offset(ContentStart(line));
                int count = Math.Clamp(offset - removed - runStart, 0, run.Text.Length);
                removed += count - Spans(run.Text[..count]).Sum(s => s.Text.Length);
                foreach (var (text, style) in Spans(run.Text))
                {
                    var part = new Run(text) { FontWeight = (style & NoteMarkup.Bold) != 0 ? FontWeights.Bold : run.FontWeight,
                        FontStyle = (style & NoteMarkup.Italic) != 0 ? FontStyles.Italic : run.FontStyle };
                    line.Inlines.InsertBefore(run, part);
                }
                if (here && count == run.Text.Length && run.Text.EndsWith('*') && run.NextInline == null)
                {
                    resume = new Run { FontWeight = line.FontWeight, FontStyle = line.FontStyle };
                    line.Inlines.InsertBefore(run,resume);
                }
                line.Inlines.Remove(run);
            }
            if (resume != null)
            {
                var position = resume.ContentStart.GetPositionAtOffset(0, LogicalDirection.Forward);
                Selection.Select(position, position);
                Selection.ApplyPropertyValue(TextElement.FontWeightProperty, line.FontWeight);
                Selection.ApplyPropertyValue(TextElement.FontStyleProperty, line.FontStyle);
            }
            else if (here) Select(Offset(ContentStart(line)) + Math.Max(0,offset-removed), 0);
        }
        finally { formatting = false; FormatChanged?.Invoke(); }
    }

    internal bool Active(string key)
    {
        if (key == "bold") return Equals(Selection.GetPropertyValue(TextElement.FontWeightProperty), FontWeights.Bold);
        if (key == "italic") return Equals(Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic);
        if (CaretPosition?.Paragraph is not { } paragraph || !Kinds.TryGetValue(key, out var desired)) return false;
        var current = Kind(paragraph);
        return current == desired || desired == Task && current == Checked;
    }

    internal void Format(string key)
    {
        Focus();
        if (key is "bold" or "italic")
        {
            if (Selection.IsEmpty && CaretPosition.Paragraph is { } line && IsEmptyLine(line))
            {
                var run = line.Inlines.LastInline as Run ?? new Run();
                if (run.Parent == null) line.Inlines.Add(run);
                if (key == "bold") run.FontWeight = run.FontWeight == FontWeights.Bold ? FontWeights.Normal : FontWeights.Bold;
                else run.FontStyle = run.FontStyle == FontStyles.Italic ? FontStyles.Normal : FontStyles.Italic;
                CaretPosition = run.ContentStart;
                FormatChanged?.Invoke();
                return;
            }
            (key == "bold" ? EditingCommands.ToggleBold : EditingCommands.ToggleItalic).Execute(null, this);
            FormatChanged?.Invoke();
            return;
        }
        if (key == "slash") { SelectedText = "/"; return; }
        if (Selection.Start.GetInsertionPosition(LogicalDirection.Forward)?.Paragraph is not { } first) return;
        using var change = DeclareChangeBlock();
        if (key == "line")
        {
            // A divider gets its own paragraph and never inherits a bullet.
            var rule = SetKind(new Paragraph(), Divider);
            Paragraph next;
            if (IsEmptyLine(first))
            {
                next = SetKind(first, "");
                Document.Blocks.InsertBefore(next, rule);
            }
            else if (Offset(Selection.Start) == Offset(first.ContentEnd))
            {
                Document.Blocks.InsertAfter(first, rule);
                next = new Paragraph { Margin = new Thickness(0) };
                Document.Blocks.InsertAfter(rule, next);
            }
            else
            {
                next = Offset(Selection.Start) == Offset(ContentStart(first)) ? first :
                    Selection.Start.InsertParagraphBreak().Paragraph!;
                Document.Blocks.InsertBefore(next, rule);
            }
            CaretPosition = next.ContentStart;
            return;
        }
        if (!Kinds.TryGetValue(key, out string? desired)) return;
        var affected = new List<Paragraph> { first };
        while (affected[^1].NextBlock is Paragraph row && row.ContentStart.CompareTo(Selection.End) < 0)
            affected.Add(row);
        bool remove = affected.All(row => Kind(row) == desired || desired == Task && Kind(row) == Checked);
        int offset = SelectionStart, length = SelectionLength;
        foreach (var row in affected) SetKind(row, remove ? "" : desired);
        Select(offset, length);
        FormatChanged?.Invoke();
    }

    private static bool IsEmptyLine(Paragraph line) =>
        line.Inlines.All(t => t is Run { Text.Length: 0 } or InlineUIContainer { Tag: string });

    private void FormatKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || !Selection.IsEmpty ||
            CaretPosition.Paragraph is not { } line || e.Key is not (Key.Enter or Key.Back)) return;
        if (e.Key == Key.Enter)
        {
            CommitMarkup(line);
            if (CaretPosition.Paragraph is not { } active) return;
            line = active;
        }
        string kind = Kind(line);
        if (kind == "") return;
        if (e.Key == Key.Back && Offset(CaretPosition) > Offset(ContentStart(line))) return;
        e.Handled = true;
        using var change = DeclareChangeBlock();
        if (e.Key == Key.Back || (IsEmptyLine(line) && kind != Divider))
        {
            line = SetKind(line, "");
            CaretPosition = line.ContentStart;
            return;
        }
        var next = CaretPosition.InsertParagraphBreak().Paragraph!;
        next = SetKind(next, kind switch { Checked or Task => Task, Bullet => Bullet, Quote => Quote, _ => "" });
        CaretPosition = ContentStart(next);
    }

    private void PasteMarkup(string text)
    {
        if (!text.Contains('*') && !text.Contains('\n') && !text.Contains('\r') && Line(text).Kind.Length == 0)
        {
            Replace(text);
            return;
        }
        using var change = DeclareChangeBlock();
        Selection.Text = "";
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var (kind, content) = Line(lines[i]);
            var point = Selection.End;
            if (i > 0 || kind.Length != 0 && point.Paragraph is { } current &&
                Offset(point) != Offset(ContentStart(current))) point = point.InsertParagraphBreak();
            var line = point.Paragraph!;
            if (i > 0 || kind.Length != 0)
            {
                line = SetKind(line,kind);
                point = ContentStart(line);
            }
            Selection.Select(point, point);
            if (kind == Code)
            {
                var raw = new Run(content, point);
                Selection.Select(raw.ElementEnd, raw.ElementEnd);
                continue;
            }
            foreach (var inline in ReadInlines(content, () => Selection.End))
                Selection.Select(inline.ElementEnd, inline.ElementEnd);
        }
    }
}

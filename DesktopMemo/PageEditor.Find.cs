using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace DesktopMemo;

public partial class PageEditor
{
    private readonly List<TextBlock> paragraphs = [];
    private int matchIndex = -1;
    private TextBoxBase? selectedField;
    private Action? clearHighlight;
    private readonly record struct MatchLocation(object Target, int Start, bool Remark = false);

    internal void ShowFind()
    {
        if (Page == null) return;
        var selection = Keyboard.FocusedElement switch
        {
            NoteBodyBox box when box.SelectionLength is > 0 and <= 120 => box.SelectedText,
            TextBox field when field != FindText && field.SelectionLength is > 0 and <= 120 => field.SelectedText,
            _ => ""
        };
        TopTools.Visibility = Visibility.Collapsed;
        FindBar.Visibility = Visibility.Visible;
        FindText.Focus();
        if (!selection.Contains('\n') && !NotePicture.Placeholder.IsMatch(selection) && selection.Length > 0)
            FindText.Text = selection;
        FindText.SelectAll();
        FindMatch(0);
    }

    private void ClearHighlight()
    {
        clearHighlight?.Invoke();
        clearHighlight = null;
        if (selectedField != null)
        {
            selectedField.IsInactiveSelectionHighlightEnabled = false;
            selectedField = null;
        }
    }

    internal bool CloseFind(bool focus = true)
    {
        if (FindBar.Visibility != Visibility.Visible) return false;
        var target = selectedField;
        ClearHighlight();
        FindBar.Visibility = Visibility.Collapsed;
        TopTools.Visibility = Visibility.Visible;
        FindText.Clear();
        FindText.IsUndoEnabled = false;
        FindText.IsUndoEnabled = true;
        matchIndex = -1;
        if (focus)
        {
            if (target?.IsVisible == true) target.Focus();
            else if (Page?.IsList == true) NewItem.Focus();
            else if (preview) Reader.Focus();
            else Body.Focus();
        }
        return true;
    }

    private void FindClick(object sender, RoutedEventArgs e) => ShowFind();
    private void FindClose(object sender, RoutedEventArgs e) => CloseFind();
    private void FindChanged(object sender, TextChangedEventArgs e) => FindMatch(0);
    private void FindPrevious(object sender, RoutedEventArgs e) => FindMatch(-1);
    private void FindNext(object sender, RoutedEventArgs e) => FindMatch(1);

    private static IEnumerable<Run> Runs(InlineCollection content)
    {
        foreach (var inline in content)
        {
            if (inline is Run run) yield return run;
            else if (inline is Span span)
                foreach (var nested in Runs(span.Inlines)) yield return nested;
        }
    }

    private void FindMatch(int step)
    {
        if (FindBar.Visibility != Visibility.Visible || Page == null) return;
        ClearHighlight();
        string query = FindText.Text;
        var matches = new List<MatchLocation>();
        void Scan(object target, string text, int offset = 0, bool remark = false)
        {
            int start = 0;
            while ((start = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                matches.Add(new(target, start + offset, remark));
                start += query.Length;
            }
        }
        if (query.Length != 0)
        {
            Scan(PageName, PageName.Text);
            if (Page.IsList)
            {
                Scan(NewItem, NewItem.Text);
                foreach (var item in Page.Tasks)
                {
                    if (OpenTasksOnly && item.Done) continue;
                    Scan(item, item.Text);
                    Scan(item, item.Remark, remark: true);
                }
            }
            else if (preview)
            {
                foreach (var block in paragraphs)
                    foreach (var run in Runs(block.Inlines)) Scan(run, run.Text);
            }
            else
            {
                int offset = 0;
                foreach (var (text, image) in PicturePlacement.Split(Body.VisibleText, Page))
                {
                    if (image == null) Scan(Body, text, offset);
                    offset += image?.Token.Length ?? text.Length;
                }
            }
        }
        Earlier.IsEnabled = Later.IsEnabled = matches.Count != 0;
        if (matches.Count == 0)
        {
            matchIndex = -1;
            MatchCount.Text = query.Length == 0 ? "" : "未找到";
            return;
        }
        matchIndex = step == 0 ? 0 : (matchIndex + step + matches.Count) % matches.Count;
        MatchCount.Text = $"{matchIndex + 1} / {matches.Count}";
        var match = matches[matchIndex];
        if (match.Target is Run runMatch)
        {
            HighlightRun(runMatch, match.Start, query.Length);
            return;
        }
        if (match.Target is Todo task)
        {
            TaskRows.UpdateLayout();
            if (match.Remark && RowElement<ToggleButton>(task, "RemarkToggle") is { } toggle)
            {
                toggle.IsChecked = true;
                TaskRows.UpdateLayout();
            }
            selectedField = RowElement<TextBox>(task, match.Remark ? "RemarkBox" : "Description");
        }
        else selectedField = match.Target as TextBoxBase;
        if (selectedField == null) return;
        selectedField.IsInactiveSelectionHighlightEnabled = true;
        if (selectedField is NoteBodyBox body)
        {
            body.Select(match.Start, query.Length);
            var location = body.GetRectFromCharacterIndex(match.Start);
            if (!location.IsEmpty)
                body.ScrollToVerticalOffset(Math.Max(0, body.VerticalOffset + location.Y - body.ViewportHeight * .33));
        }
        else if (selectedField is TextBox textBox)
        {
            textBox.Select(match.Start, query.Length);
            textBox.BringIntoView();
            int line = textBox.GetLineIndexFromCharacterIndex(match.Start);
            if (line >= 0) textBox.ScrollToLine(line);
        }
    }

    // Highlight a run in the disposable reading view, leaving the Markdown
    // source, the selection in the editor and its undo history untouched.
    private void HighlightRun(Run run, int offset, int length)
    {
        var inlines = run.SiblingInlines;
        if (inlines == null) return;
        string original = run.Text;
        var hit = new Run(original.Substring(offset, length));
        hit.SetResourceReference(TextElement.BackgroundProperty, "Honey");
        hit.SetResourceReference(TextElement.ForegroundProperty, "OnHoney");
        var end = new Run(original[(offset + length)..]);
        run.Text = original[..offset];
        inlines.InsertAfter(run, hit);
        inlines.InsertAfter(hit, end);
        clearHighlight = () =>
        {
            inlines.Remove(hit);
            inlines.Remove(end);
            run.Text = original;
        };
        hit.BringIntoView();
    }
}

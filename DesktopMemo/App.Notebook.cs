namespace DesktopMemo;

public partial class App
{
    private NotebookWindow? notebook;
    private List<string> books = [];
    private bool booksDirty;
    internal IReadOnlyList<Memo> Pages => cards;
    internal IReadOnlyList<string> Books => books;
    internal string CurrentSaveStatus => hasSaveError ? "保存失败，正在重试" : dirty.Count > 0 ? "正在保存…" : "已保存";

    internal NotebookWindow OpenNotebook(Memo? page = null)
    {
        if (notebook == null)
        {
            notebook = new NotebookWindow(this);
            notebook.Closed += (_, _) => { notebook = null; Flush(); };
        }
        if (page != null && page.Deleted == null) notebook.OpenPage(page);
        else notebook.Home();
        if (notebook.WindowState == WindowState.Minimized) notebook.WindowState = WindowState.Normal;
        if (!notebook.IsVisible) notebook.Show();
        notebook.Activate();
        return notebook;
    }

    internal Memo CreatePage(bool list, string book)
    {
        var page = new Memo { IsList = list, Book = book, OnDesktop = false };
        cards.Add(page);
        MarkChanged(page, true);
        return page;
    }

    internal void EditPage(Memo page, bool immediate = false, bool touch = true)
    {
        if (touch) page.Updated = DateTimeOffset.Now;
        if (windows.TryGetValue(page.Owner, out var window)) window.SyncContent(page);
        MarkChanged(page, immediate);
    }

    internal void SetDesktop(Memo page, bool show)
    {
        if (page.Deleted != null) return;
        if (page.OnDesktop == show)
        {
            if (show) Reveal(page);
            return;
        }
        if (show)
        {
            Desktop.ChooseSpot(page, Hosts());
            page.OnDesktop = true;
            page.Hidden = false;
            ShowCard(page, true);
            MarkChanged(page, true);
        }
        else RemovePage(page, Removal.Unlink);
    }

    internal void TrashPage(Memo page) => RemovePage(page, Removal.Trash);

    internal void RestorePage(Memo page)
    {
        page.Deleted = null;
        if (page.OnDesktop) ShowDetached(page);
        MarkChanged(page, true);
    }

    // Book names are local, and an empty name denotes the built-in notebook.
    internal bool ChangeBook(string? previous, string? next)
    {
        next = next?.Trim();
        if (previous != null && !books.Contains(previous)) return false;
        if (next != null && (next.Length is 0 or > 48 || next == "默认笔记本" ||
            books.Any(b => b != previous && string.Equals(b, next, StringComparison.OrdinalIgnoreCase)))) return false;
        if (previous == null)
        {
            if (next == null) return false;
            books.Add(next);
        }
        else
        {
            if (next == null) books.Remove(previous);
            else books[books.IndexOf(previous)] = next;
            foreach (var page in cards.Where(p => p.Book == previous))
            {
                page.Book = next ?? "";
                dirty.Add(page);
            }
        }
        booksDirty = true;
        Flush();
        return true;
    }
}

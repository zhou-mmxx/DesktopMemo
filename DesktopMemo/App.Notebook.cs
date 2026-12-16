namespace DesktopMemo;

public partial class App
{
    private NotebookWindow? notebook;
    private readonly Dictionary<Memo, NoteWindow> editors = [];
    private List<string> books = [];
    private bool booksDirty;
    internal IReadOnlyList<Memo> Pages => cards;
    internal IReadOnlyList<string> Books => books;
    internal string DefaultBook => books.FirstOrDefault() ?? "";
    internal IEnumerable<string> VisibleBooks => cards.Any(p => p.Book == "" && p.Deleted == null)
        ? books.Append("") : books;
    internal string DestinationAfterRemoval(string name) => books.FirstOrDefault(b => b != name) ?? "";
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

    internal NoteWindow? OpenSeparate(Memo page)
    {
        if (page.Deleted != null || !cards.Contains(page)) return null;
        if (!editors.TryGetValue(page, out var window))
        {
            window = new NoteWindow(this, page, editors.Count);
            editors.Add(page, window);
            window.Closed += (_, _) =>
            {
                editors.Remove(page);
                window.Document.ClearPage();
                Flush();
            };
            window.Show();
        }
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        return window;
    }

    private void UpdateEditors()
    {
        foreach (var window in editors.Values) window.Sync();
    }

    private void NotifySaveStatus(string text)
    {
        notebook?.SaveStatus(text);
        foreach (var window in editors.Values) window.SaveStatus(text);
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
        if (page.Deleted != null || !cards.Contains(page)) return;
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
        if (page.Deleted == null || !cards.Contains(page)) return;
        if (page.IsRemovedTask) { RestoreTodo(page); return; }
        page.Deleted = null;
        if (page.OnDesktop) ShowDetached(page);
        MarkChanged(page, true);
    }

    internal bool PurgeTrash(IReadOnlyCollection<Memo> pages, out string error)
    {
        error = "";
        var selection = pages.ToHashSet();
        if (selection.Count == 0 || selection.Any(p => p.Deleted == null) ||
            cards.Count(selection.Contains) != selection.Count)
        {
            error = "回收站内容已变化，请重新确认。";
            return false;
        }
        if (!Flush())
        {
            error = "尚有内容未保存，请稍后重试。";
            return false;
        }
        try { store.Purge(selection); }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            error = "删除未完成，回收站已保留。请检查磁盘空间或关闭占用数据库的程序后重试。";
            return false;
        }
        dirty.ExceptWith(selection);
        cards.RemoveAll(selection.Contains);
        foreach (var removed in selection.Where(x => x.IsRemovedTask).OrderByDescending(x => x.SourcePosition))
        {
            foreach (var other in cards.Where(c => c.SourceListId == removed.SourceListId && c.SourcePosition > removed.SourcePosition))
                other.SourcePosition--;
        }
        return true;
    }

    internal void ToggleFavorite(Memo page)
    {
        page.Favorite = !page.Favorite;
        EditPage(page, true, false);
    }

    internal bool ChangeBook(string? previous, string? next)
    {
        next = next?.Trim();
        if (previous != null && previous != "" && !books.Contains(previous)) return false;
        if (next != null && (next.Length is 0 or > 48 || next == Memo.Unfiled ||
            books.Any(b => b != previous && string.Equals(b, next, StringComparison.OrdinalIgnoreCase)))) return false;
        if (previous == null)
        {
            if (next == null) return false;
            books.Add(next);
        }
        else
        {
            if (previous == "")
            {
                if (next == null) return false;
                books.Add(next);
            }
            else if (next == null) books.Remove(previous);
            else books[books.IndexOf(previous)] = next;
            foreach (var page in cards.Where(p => p.Book == previous))
            {
                page.Book = next ?? DefaultBook;
                dirty.Add(page);
            }
        }
        booksDirty = true;
        Flush();
        UpdateEditors();
        return true;
    }
}

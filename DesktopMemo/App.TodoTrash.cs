namespace DesktopMemo;

public partial class App
{
    // A removed item is an archive-only record containing exactly one task.
    // Its original position includes the slots occupied by other archived items.
    private readonly HashSet<string> restoredItems = [];

    private IEnumerable<Memo> RemovedItems(Memo list) =>
        cards.Where(c => c.SourceListId == list.Id && c.Deleted.HasValue);

    internal Memo? LastRemoval(Memo list) =>
        RemovedItems(list).OrderByDescending(c => c.Deleted).FirstOrDefault();

    internal void AddTodo(Memo list, Todo item)
    {
        if (!list.IsList || list.Deleted != null) return;
        foreach (var removed in RemovedItems(list))
        {
            removed.SourcePosition++;
            dirty.Add(removed);
        }
        list.Tasks.Insert(0, item);
    }

    internal void TrashTodo(Memo list, Todo item)
    {
        int index = list.Tasks.IndexOf(item);
        if (index < 0 || !list.IsList || list.Deleted != null || !cards.Contains(list)) return;
        int slot = index;
        foreach (var earlier in RemovedItems(list).OrderBy(c => c.SourcePosition))
            if (earlier.SourcePosition <= slot) slot++;
        var now = DateTimeOffset.Now;
        var entry = new Memo
        {
            IsList = true, Title = list.PageTitle, OnDesktop = false, Book = list.Book,
            SourceListId = list.Id, SourcePosition = slot, Deleted = now, Updated = now
        };
        entry.Tasks.Add(new Todo { Text = item.Text, Done = item.Done });
        list.Tasks.RemoveAt(index);
        cards.Add(entry);
        dirty.Add(entry);
        EditPage(list, true);
    }

    internal string SourceName(Memo entry) =>
        cards.FirstOrDefault(c => c.Id == entry.SourceListId)?.PageTitle ?? entry.Title;

    private void RestoreTodo(Memo entry)
    {
        var list = cards.FirstOrDefault(c => c.Id == entry.SourceListId && c.IsList && !c.IsRemovedTask);
        if (list == null)
        {
            // The original list was permanently deleted. Retain the task by
            // promoting its one-task archive record to a notebook-only list.
            entry.SourceListId = null;
            entry.SourcePosition = 0;
            entry.Deleted = null;
            entry.OnDesktop = false;
            entry.Title = string.IsNullOrWhiteSpace(entry.Title) ? "恢复的待办" : entry.Title;
            EditPage(entry, true);
            return;
        }
        int before = RemovedItems(list).Count(c => c.SourcePosition < entry.SourcePosition);
        int target = Math.Clamp(entry.SourcePosition - before, 0, list.Tasks.Count);
        var item = entry.Tasks.Single();
        bool restoreList = list.Deleted.HasValue;
        list.Deleted = null;
        list.Tasks.Insert(target, new Todo { Text = item.Text, Done = item.Done });
        cards.Remove(entry);
        dirty.Remove(entry);
        restoredItems.Add(entry.Id);
        if (restoreList && list.OnDesktop) ShowDetached(list);
        // Consume the archive record and save the restored list in one transaction.
        EditPage(list, true);
    }
}

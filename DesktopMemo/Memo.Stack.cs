namespace DesktopMemo;

// The first page owns the window. A stack is always flat, even after merging
// two stacks. Non-owner pages retain their individual size and location.
internal sealed partial class Memo
{
    private readonly List<Memo> members = [];
    private Memo? parent;
    internal Memo Owner => parent ?? this;
    internal bool HasStack => members.Count != 0;
    internal int Count => members.Count + 1;
    internal int SelectedIndex { get; private set; }
    internal Memo Front => Page(SelectedIndex);
    internal bool MembershipChanged { get; set; }
    internal Memo Page(int index) => index == 0 ? this : members[index - 1];
    internal int IndexOf(Memo page) => page == this ? 0 :
        page.parent == this ? members.IndexOf(page) + 1 : -1;
    internal int Next(int step) => (SelectedIndex + step + Count) % Count;

    internal void Select(int index)
    {
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        SelectedIndex = index;
    }

    internal void Append(Memo incoming, bool bringForward)
    {
        if (parent != null || incoming.parent != null || incoming == this)
            throw new InvalidOperationException("只能合并不同的卡片组。");
        int newIndex = Count + incoming.SelectedIndex;
        members.Add(incoming);
        incoming.parent = this;
        foreach (var page in incoming.members)
        {
            page.parent = this;
            members.Add(page);
        }
        if (incoming.HasStack)
        {
            incoming.members.Clear();
            incoming.SelectedIndex = 0;
            incoming.MembershipChanged = true;
        }
        if (bringForward) Select(newIndex);
        MembershipChanged = true;
    }

    internal Memo[] Disband()
    {
        var pages = members.ToArray();
        foreach (var page in pages) page.parent = null;
        members.Clear();
        SelectedIndex = 0;
        MembershipChanged = true;
        return pages;
    }

    // Remove just the current page. The page after it becomes visible.
    internal Memo? DetachFront()
    {
        if (!HasStack) return null;
        if (SelectedIndex != 0)
        {
            Front.parent = null;
            members.RemoveAt(SelectedIndex - 1);
            SelectedIndex %= Count;
            MembershipChanged = true;
            return this;
        }

        var pages = Disband();
        var next = pages[0];
        for (int i = 1; i < pages.Length; i++) next.Append(pages[i], false);
        (Monitor, next.Monitor) = (next.Monitor, Monitor);
        (X, next.X) = (next.X, X);
        (Y, next.Y) = (next.Y, Y);
        (Width, next.Width) = (next.Width, Width);
        (Height, next.Height) = (next.Height, Height);
        (Pinned, next.Pinned) = (next.Pinned, Pinned);
        return next;
    }
}

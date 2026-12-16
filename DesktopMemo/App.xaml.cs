using System.Threading;
using Microsoft.Win32;
using Microsoft.Data.Sqlite;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using System.Windows.Controls.Primitives;

namespace DesktopMemo;

public partial class App : Application
{
    private readonly string dataFolder;
    public App() : this(MemoStore.DataFolder) { }
    internal App(string dataFolder) => this.dataFolder = dataFolder;

    private readonly Dictionary<Memo, CardWindow> windows = [];
    private readonly HashSet<Memo> dirty = [];
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer desktopTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer layoutTimer = new() { Interval = TimeSpan.FromMilliseconds(550) };
    private EventWaitHandle? wake;
    private RegisteredWaitHandle? listener;
    private MemoStore store = null!;
    private List<Memo> cards = [];
    private Forms.NotifyIcon? tray;
    private Forms.ContextMenuStrip? trayMenu;
    private Drawing.Icon? icon;
    private bool quitting, hasSaveError, desktopActive;
    private const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKey = "DesktopMemo";
    private static string StartupCommand => $"\"{Environment.ProcessPath}\" --startup";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool auto = e.Args.Contains("--startup");
        string instanceName = dataFolder == MemoStore.DataFolder ? @"Local\DesktopMemo.Reveal.68129865" : $"Memo.Tests.{Environment.ProcessId}";
        wake = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName, out bool first);
        if (!first)
        {
            if (!auto) wake.Set();
            Shutdown();
            return;
        }
        try
        {
            store = new MemoStore(dataFolder);
            Preference = store.LoadAppearance();
            Family = store.LoadTheme();
            RefreshAppearance();
            cards = store.Load();
            books = store.LoadBooks();
            CreateTray();
            saveTimer.Tick += (_, _) => Flush();
            layoutTimer.Tick += (_, _) => RestoreLayout();
            desktopTimer.Tick += (_, _) => CheckDesktop();
            SystemEvents.DisplaySettingsChanged += DisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged += UserPreferenceChanged;
            listener = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) =>
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(() => OpenNotebook());
            }, null, Timeout.Infinite, false);

            if (cards.Count == 0 && !store.Initialized)
            {
                var note = MakeCard(false);
                var tasks = MakeCard(true);
                note.Append(tasks, false);
                dirty.Add(note);
                MarkChanged(tasks, true);
                ShowCard(note, !auto);
            }
            else
            {
                foreach (var card in Hosts().Where(m => !m.Hidden))
                    ShowCard(card, !auto);
            }
            if (!auto && dataFolder == MemoStore.DataFolder) OpenNotebook();
            desktopTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法打开备忘录。请检查本地数据目录或磁盘空间。\n\n{ex.Message}\n\n{dataFolder}",
                "桌面备忘录", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void CheckDesktop()
    {
        bool active = Desktop.IsDesktopActive();
        if (active == desktopActive) return;
        desktopActive = active;
        if (!active)
        {
            foreach (var window in windows.Values)
                if (!window.Host.Pinned && !window.IsActive && window.IsVisible) Desktop.Lower(window.Handle);
            return;
        }
        // Explorer can move a tool window behind its icon view during Show Desktop.
        // Reorder once without activating anything, and never reparent to Explorer.
        foreach (var window in windows.Values)
            if (!window.Host.Pinned && !window.Host.Hidden) window.Present(true);
    }

    private void DisplaySettingsChanged(object? sender, EventArgs e) => QueueLayout();

    private void UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.Desktop) QueueLayout();
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.BeginInvoke(() =>
            {
                if ((themePicker?.Mode ?? Preference) == Appearance.System) RefreshAppearance();
            });
    }

    private void QueueLayout()
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() => { layoutTimer.Stop(); layoutTimer.Start(); });
    }

    private void RestoreLayout()
    {
        layoutTimer.Stop();
        foreach (var (card, window) in windows)
        {
            if (!window.IsVisible) continue;
            Desktop.Restore(window.Handle, card);
            dirty.Add(card);
        }
        Flush();
    }

    private IEnumerable<Memo> Hosts() => cards.Where(m => m.OnDesktop && m.Deleted == null && m.Owner == m);

    private Memo MakeCard(bool list)
    {
        var card = new Memo { IsList = list, Book = DefaultBook };
        Desktop.ChooseSpot(card, Hosts());
        cards.Add(card);
        return card;
    }

    private void NewCard(bool list)
    {
        var card = MakeCard(list);
        var window = ShowCard(card, true);
        MarkChanged(card, true);
        window.StartEditing();
    }

    private CardWindow ShowCard(Memo card, bool reveal)
    {
        if (!windows.TryGetValue(card, out var window))
        {
            window = new CardWindow(card);
            window.Changed += MarkChanged;
            window.Requested += HandleRequest;
            window.TryStack = TryStack;
            window.HasMatch = () => Matches(card).Any();
            window.FlushRequested += () => Flush();
            windows.Add(card, window);
        }
        window.Present(reveal);
        return window;
    }

    internal void HandleRequest(Memo card, CardAction action)
    {
        if (action == CardAction.OpenPage) { OpenNotebook(card); return; }
        if (action == CardAction.PopOut) { OpenSeparate(card); return; }
        if (action == CardAction.Library) { OpenNotebook(); return; }
        if (action == CardAction.Unlink) { SetDesktop(card, false); return; }
        card = card.Owner;
        switch (action)
        {
            case CardAction.NewNote: NewCard(false); break;
            case CardAction.NewList: NewCard(true); break;
            case CardAction.Hide: Hide(card); break;
            case CardAction.AppendNote:
            case CardAction.AppendList:
                Join(card, MakeCard(action == CardAction.AppendList), true);
                windows[card].StartEditing();
                break;
            case CardAction.Merge:
                if (Matches(card).FirstOrDefault() is { } other) Join(card, other, false);
                break;
            case CardAction.Split: Split(card); break;
            case CardAction.Detach: RemovePage(card.Front, Removal.Detach); break;
            case CardAction.Delete: RemovePage(card.Front, Removal.Trash); break;
            case CardAction.RestoreDeleted:
                var recent = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = windows[card] };
                foreach (var memo in DeletedCards())
                {
                    var item = new MenuItem { Header = DeletedLabel(memo) };
                    item.Click += (_, _) => Reveal(memo);
                    recent.Items.Add(item);
                }
                if (recent.Items.Count == 0) recent.Items.Add(new MenuItem { Header = "暂无已删除的卡片", IsEnabled = false });
                Dispatcher.BeginInvoke(() => recent.IsOpen = true, DispatcherPriority.Input);
                break;
        }
    }

    private IEnumerable<Memo> Matches(Memo card) =>
        windows.Where(p => p.Key != card && p.Value.IsVisible && !p.Key.Hidden && p.Key.Deleted == null)
            .Select(p => p.Key)
            .OrderByDescending(m => m.Monitor == card.Monitor)
            .ThenBy(m => Math.Pow(m.X - card.X, 2) + Math.Pow(m.Y - card.Y, 2));

    private static double Overlap(CardWindow first, CardWindow second)
    {
        var a = Desktop.Pixels(first.Handle);
        var b = Desktop.Pixels(second.Handle);
        var intersection = System.Drawing.Rectangle.Intersect(a, b);
        return intersection.Width * (double)intersection.Height /
               Math.Max(1, Math.Min(a.Width * (double)a.Height, b.Width * (double)b.Height));
    }

    internal bool TryStack(CardWindow moved)
    {
        var best = Matches(moved.Host).Select(m => (Host: m, Amount: Overlap(moved, windows[m])))
            .OrderByDescending(p => p.Amount).FirstOrDefault();
        if (best.Amount < .5) return false;
        // Before saving the drop position, retain the dragged card's old spot for Split.
        Join(best.Host, moved.Host, true);
        return true;
    }

    private void Join(Memo host, Memo incoming, bool bringForward)
    {
        if (windows.Remove(incoming, out var former)) former.Dismiss();
        host.Append(incoming, bringForward);
        var window = windows[host];
        window.RefreshStack();
        window.Present(true);
        dirty.Add(incoming);
        MarkChanged(host, true);
    }

    private void Split(Memo host)
    {
        if (!host.HasStack) return;
        var pages = host.Disband();
        windows[host].RefreshStack();
        foreach (var page in pages) ShowDetached(page);
        MarkChanged(host, true);
    }

    private void ShowDetached(Memo page)
    {
        page.Hidden = false;
        var other = ShowCard(page, true);
        if (windows.Values.Any(w => w != other && w.IsVisible && Overlap(w, other) > .1))
        {
            Desktop.ChooseSpot(page, windows.Keys.Where(m => m != page));
            Desktop.Restore(other.Handle, page);
        }
        dirty.Add(page);
    }

    private enum Removal { Detach, Unlink, Trash }

    private void RemovePage(Memo removed, Removal operation)
    {
        if (removed.Deleted != null || !cards.Contains(removed)) return;
        if (operation == Removal.Trash && editors.TryGetValue(removed, out var editing)) editing.Close();
        var host = removed.Owner;
        if (operation == Removal.Detach && !host.HasStack) return;
        var previous = host.Front;
        bool wasHidden = host.Hidden;
        host.Select(host.IndexOf(removed));
        var survivor = host.DetachFront();
        if (operation == Removal.Trash) removed.Deleted = DateTimeOffset.Now;
        if (operation == Removal.Unlink) removed.OnDesktop = false;
        removed.Hidden = false;
        if (removed == host && windows.Remove(host, out var old)) old.Dismiss();
        if (survivor != null)
        {
            if (previous != removed) survivor.Select(survivor.IndexOf(previous));
            survivor.Hidden = wasHidden;
            if (!wasHidden) ShowCard(survivor, true).RefreshStack();
            else if (windows.TryGetValue(survivor, out var hidden)) hidden.RefreshStack();
            dirty.Add(survivor);
        }
        if (operation == Removal.Detach) ShowDetached(removed);
        MarkChanged(removed, true);
        if (operation == Removal.Trash && notebook == null && !windows.Values.Any(w => w.IsVisible))
            Hint("已移到回收站", "双击托盘里的黄色图标，可以从笔记本恢复。");
    }

    private IEnumerable<Memo> DeletedCards() => cards.Where(m => m.Deleted != null).OrderByDescending(m => m.Deleted);
    private static string DeletedLabel(Memo card) => $"{card.Label}   {card.Deleted!.Value.ToLocalTime():M月d日 HH:mm}";

    private void Hide(Memo card)
    {
        if (!windows.TryGetValue(card, out var window)) return;
        card.Hidden = true;
        window.Hide();
        MarkChanged(card, true);
        if (!windows.Values.Any(w => w.IsVisible)) Hint("卡片已隐藏", "右键托盘图标，选择「显示全部桌面卡片」。");
    }

    internal void Reveal(Memo card)
    {
        if (!cards.Contains(card)) return;
        if (card.IsRemovedTask) { RestorePage(card); return; }
        if (!card.OnDesktop)
        {
            card.Deleted = null;
            MarkChanged(card, true);
            OpenNotebook(card);
            return;
        }
        var owner = card.Owner;
        var window = RevealHost(owner);
        if (owner.Front != card) window.GoTo(owner.IndexOf(card));
    }

    private CardWindow RevealHost(Memo card)
    {
        bool changed = card.Hidden || card.Deleted != null;
        card.Hidden = false;
        card.Deleted = null;
        var window = ShowCard(card, true);
        if (changed) MarkChanged(card, true);
        return window;
    }

    internal void RevealAll()
    {
        var available = Hosts().ToList();
        foreach (var card in available) RevealHost(card);
        if (available.Count == 0) OpenNotebook();
    }

    private void MarkChanged(Memo card, bool immediate)
    {
        if (!cards.Contains(card)) return;
        dirty.Add(card);
        notebook?.PageChanged(card);
        if (editors.Count != 0)
        {
            foreach (var (page, window) in editors)
                if (page == card || page.Owner == card.Owner || immediate) window.Sync();
        }
        saveTimer.Stop();
        if (immediate) Flush();
        else saveTimer.Start();
    }

    internal bool Flush()
    {
        saveTimer.Stop();
        if (dirty.Count == 0 && !booksDirty && !appearanceDirty && restoredItems.Count == 0) return true;
        try
        {
            store.Save(dirty, booksDirty ? books : null, appearanceDirty ? Preference : null,
                appearanceDirty ? Family : null, restoredItems);
            restoredItems.Clear();
            booksDirty = false;
            appearanceDirty = false;
            dirty.Clear();
            if (hasSaveError) Hint("已恢复保存", "修改已写入本机。");
            hasSaveError = false;
            NotifySaveStatus("已保存");
            saveTimer.Interval = TimeSpan.FromMilliseconds(400);
            return true;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            if (!hasSaveError) Hint("尚未保存，请勿退出", "请检查磁盘空间和数据目录。程序将自动重试，也可按 Ctrl+S。", true);
            hasSaveError = true;
            NotifySaveStatus("保存失败，正在重试");
            saveTimer.Interval = TimeSpan.FromSeconds(6);
            saveTimer.Start();
            return false;
        }
    }

    private void CreateTray()
    {
        icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        trayMenu = new Forms.ContextMenuStrip
        {
            Font = new Drawing.Font("Microsoft YaHei UI", 9.5f), ShowImageMargin = false,
            ShowCheckMargin = true, AutoClose = true
        };
        SetTrayAppearance();
        trayMenu.Opening += (_, e) => { FillMenu(trayMenu); e.Cancel = false; };
        tray = new Forms.NotifyIcon
        {
            Icon = icon ?? Drawing.SystemIcons.Application, ContextMenuStrip = trayMenu,
            Text = "桌面备忘录 · 双击打开笔记本，右键管理卡片", Visible = true
        };
        tray.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenNotebook(); };
    }

    private void FillMenu(Forms.ContextMenuStrip menu)
    {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        Forms.ToolStripMenuItem Add(string label, Action? action = null)
        {
            var item = new Forms.ToolStripMenuItem(label);
            if (action != null) item.Click += (_, _) => Dispatcher.BeginInvoke(action);
            menu.Items.Add(item);
            return item;
        }
        Add("打开笔记本", () => OpenNotebook());
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("新建便签", () => NewCard(false));
        Add("新建待办", () => NewCard(true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("显示全部桌面卡片", RevealAll);
        var active = Add("我的卡片");
        foreach (var card in cards.Where(c => c.OnDesktop && c.Deleted == null))
        {
            var host = card.Owner;
            string prefix = host.Hidden ? "已隐藏 · " : host.Pinned ? "置顶 · " : "";
            if (host.HasStack) prefix += $"{host.IndexOf(card) + 1}/{host.Count} · ";
            active.DropDownItems.Add(prefix + card.Label.Replace("&", "&&"), null, (_, _) => Reveal(card));
        }
        active.Enabled = active.HasDropDownItems;
        var deleted = Add("最近删除");
        foreach (var card in DeletedCards())
            deleted.DropDownItems.Add(DeletedLabel(card).Replace("&", "&&"), null, (_, _) => Reveal(card));
        deleted.Enabled = deleted.HasDropDownItems;
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("主题与外观…", () => OpenThemes());
        AddTrayAppearance(Add("外观"));
        var startup = Add("开机启动", ToggleStartup);
        try { startup.Checked = IsStartupOn(); }
        catch (Exception) { startup.Enabled = false; }
        if (hasSaveError) Add("保存失败 · 立即重试", () => Flush());
        Add("退出备忘录", Quit);
    }

    private static bool IsStartupOn()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunPath);
        return string.Equals(key?.GetValue(RunKey) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
    }

    private void ToggleStartup()
    {
        try
        {
            bool enabled = IsStartupOn();
            using var key = Registry.CurrentUser.CreateSubKey(RunPath);
            if (enabled) key.DeleteValue(RunKey, false);
            else key.SetValue(RunKey, StartupCommand);
            Hint(enabled ? "已关闭开机启动" : "已开启开机启动", enabled ? "下次登录后可手动打开备忘录。" : "登录 Windows 后自动恢复卡片。");
        }
        catch (Exception ex) { Hint("无法修改开机启动", ex.Message, true); }
    }

    private void Hint(string title, string text, bool warning = false) =>
        tray?.ShowBalloonTip(3500, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    private void Quit()
    {
        if (quitting) return;
        if (!Flush() && MessageBox.Show("仍有修改未保存，退出会丢失这些修改。确定退出吗？", "保存失败",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        quitting = true;
        notebook?.Close();
        foreach (var editor in editors.Values.ToArray()) editor.Close();
        foreach (var window in windows.Values.ToArray()) window.Dismiss();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (!Flush()) e.Cancel = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (store != null) Flush();
        saveTimer.Stop();
        desktopTimer.Stop();
        layoutTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= DisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged -= UserPreferenceChanged;
        if (tray != null) tray.Visible = false;
        tray?.Dispose();
        trayMenu?.Dispose();
        icon?.Dispose();
        store?.Dispose();
        listener?.Unregister(null);
        wake?.Dispose();
        base.OnExit(e);
    }
}

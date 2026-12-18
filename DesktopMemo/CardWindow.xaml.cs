using System.ComponentModel;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Bounds = System.Drawing.Rectangle;
using PixelPoint = System.Drawing.Point;
using Forms = System.Windows.Forms;

namespace DesktopMemo;

internal enum CardAction { OpenPage, PopOut, Library, Unlink, NewNote, NewList, Hide, Delete, RestoreDeleted, Merge, Split, Detach, AppendNote, AppendList }

public partial class CardWindow : Window
{
    internal Memo Host { get; }
    internal Memo Card => Host.Front;
    internal Func<CardWindow, bool>? TryStack { get; set; }
    internal Func<bool>? HasMatch { get; set; }
    internal event Action<Memo, bool>? Changed;
    internal event Action<Memo, CardAction>? Requested;
    internal event Action? FlushRequested;
    internal nint Handle { get; private set; }
    private bool closing, moving;
    private (int X, int Y) edge;
    private Bounds startBounds;
    private PixelPoint startMouse;

    internal CardWindow(Memo card)
    {
        Host = card;
        InitializeComponent();
        Editor = FaceA;
        foreach (var face in new[] { FaceA, FaceB })
        {
            face.Changed += (memo, immediate) =>
            {
                if (Card == memo) Title = memo.Label;
                Changed?.Invoke(memo, immediate);
            };
            face.PinRequested += () => PinClick(this, new RoutedEventArgs());
        }
        Width = Math.Max(MinWidth, card.Width + Desktop.FrameWidth);
        Height = Math.Max(MinHeight, card.Height + Desktop.FrameHeight);
        RefreshStack();
        Tools.Opacity = 0;
        MouseEnter += (_, _) => Tools.Opacity = 1;
        MouseLeave += (_, _) => { if (!Tools.IsKeyboardFocusWithin) Tools.Opacity = 0; };
        Tools.IsKeyboardFocusWithinChanged += (_, _) => Tools.Opacity = IsMouseOver || Tools.IsKeyboardFocusWithin ? 1 : 0;
        LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource != this) return;
            FinishSizing();
            CancelSwipe();
        };
        // Use the same edit / card menu in the native text controls and on the paper.
        AddHandler(ContextMenuOpeningEvent, new ContextMenuEventHandler((_, e) => e.Handled = true), true);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Handle = new WindowInteropHelper(this).Handle;
        if (!ShowInTaskbar) Desktop.Configure(Handle);
        HwndSource.FromHwnd(Handle)?.AddHook(WindowMessage);
    }

    private nint WindowMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // A tool window has no useful minimized state and no taskbar button to restore it from.
        if (msg == 0x0112 && (wParam.ToInt64() & 0xfff0) == 0xf020) handled = true;
        if (msg == 0x020E && Host.HasStack) // WM_MOUSEHWHEEL, including precision touchpads
        {
            QueueWheel((short)(wParam.ToInt64() >> 16), true);
            handled = true;
        }
        return 0;
    }

    internal void Present(bool reveal)
    {
        if (!IsVisible)
        {
            new WindowInteropHelper(this).EnsureHandle();
            Desktop.Restore(Handle, Host);
            Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!Host.Pinned)
        {
            if (reveal) Desktop.Raise(Handle);
            else Desktop.Lower(Handle);
        }
    }

    internal void StartEditing()
    {
        Activate();
        if (Card.IsList) Editor.Draft.Focus();
        else Editor.Heading.Focus();
    }

    internal void SyncContent(Memo page)
    {
        FaceA.SyncContent(page);
        FaceB.SyncContent(page);
        UpdateFront();
    }

    internal void Dismiss()
    {
        closing = true;
        Close();
    }

    private void UpdatePin()
    {
        Topmost = Host.Pinned;
        Editor.Display(Card, Host.Pinned, Host.HasStack);
    }

    private void PinClick(object sender, RoutedEventArgs e)
    {
        Host.Pinned = !Host.Pinned;
        UpdatePin();
        Changed?.Invoke(Host, true);
    }

    private void CardDeactivated(object? sender, EventArgs e)
    {
        if (closing) return;
        FlushRequested?.Invoke();
        if (!Host.Pinned && IsVisible && !moving && !Desktop.IsDesktopActive()) Desktop.Lower(Handle);
    }

    private void CardClosing(object? sender, CancelEventArgs e)
    {
        if (closing) return;
        e.Cancel = true;
        Dispatcher.BeginInvoke(() => Requested?.Invoke(Host, CardAction.Hide));
    }

    private static T? ParentOf<T>(object? source) where T : DependencyObject
    {
        for (var current = source as DependencyObject; current != null;
            current = current is Visual ? VisualTreeHelper.GetParent(current) :
                current is FrameworkContentElement content ? content.Parent : null)
            if (current is T match) return match;
        return null;
    }

    private (int X, int Y) EdgeAt(Point p)
    {
        int x = p.X < 16 ? -1 : p.X > ActualWidth - 16 ? 1 : 0;
        int y = p.Y < 19 ? -1 : p.Y > ActualHeight - 17 ? 1 : 0;
        return (x, y);
    }

    private static Cursor CursorFor((int X, int Y) side) => side switch
    {
        (0, _) => Cursors.SizeNS, (_, 0) => Cursors.SizeWE,
        (-1, -1) or (1, 1) => Cursors.SizeNWSE, _ => Cursors.SizeNESW
    };

    private void PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (moving) return;
        if (ParentOf<PictureView>(e.OriginalSource) != null ||
            ParentOf<TextBlock>(e.OriginalSource) is { Name: "RemarkMarker" }) return;
        var position = e.GetPosition(this);
        if (e.ClickCount == 2 && !IsPeek(position) && EdgeAt(position) == default &&
            ParentOf<ButtonBase>(e.OriginalSource) == null && ParentOf<ScrollBar>(e.OriginalSource) == null)
        {
            var field = Editor.NoteText.IsMouseOver ? Editor.NoteText : ParentOf<TextBoxBase>(e.OriginalSource);
            if (field == null || field == Editor.Heading || (field is NoteBodyBox note &&
                (note.Text.Length == 0 || note.GetCharacterIndexFromPoint(e.GetPosition(note), false) < 0)))
            {
                e.Handled = true;
                Requested?.Invoke(Card, CardAction.PopOut);
                return;
            }
        }
        if (TryBeginSwipe(e)) { e.Handled = true; return; }
        var hit = EdgeAt(e.GetPosition(this));
        if (hit != default)
        {
            startMouse = Forms.Cursor.Position;
            startBounds = Desktop.Pixels(Handle);
            if (CaptureMouse()) edge = hit;
            e.Handled = true;
            return;
        }
        if (Editor.NoteText.IsMouseOver || ParentOf<TextBoxBase>(e.OriginalSource) != null || ParentOf<ButtonBase>(e.OriginalSource) != null ||
            ParentOf<ScrollBar>(e.OriginalSource) != null) return;
        var p = e.GetPosition(PaperArea);
        if (Card.IsList && p.Y > 40 && p.Y < PaperArea.ActualHeight - 15)
        {
            Editor.Draft.Focus();
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed) return;
        e.Handled = true;
        moving = true;
        var before = Desktop.Pixels(Handle);
        try { DragMove(); }
        finally { moving = false; }
        if (before.Location != Desktop.Pixels(Handle).Location && TryStack?.Invoke(this) != true)
            RememberPosition();
    }

    private void PointerMove(object sender, MouseEventArgs e)
    {
        if (swipeStart.HasValue)
        {
            MoveSwipe(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (edge == default)
        {
            if (IsPeek(e.GetPosition(this))) { Cursor = Cursors.Hand; return; }
            var side = EdgeAt(e.GetPosition(this));
            if (side != default) Cursor = CursorFor(side);
            else if (e.GetPosition(PaperArea).Y <= 40 && ParentOf<TextBoxBase>(e.OriginalSource) == null
                     && ParentOf<ButtonBase>(e.OriginalSource) == null) Cursor = Cursors.SizeAll;
            else Cursor = null;
            return;
        }
        var pos = Forms.Cursor.Position;
        int dx = pos.X - startMouse.X, dy = pos.Y - startMouse.Y;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int minW = (int)Math.Ceiling(MinWidth * scale), minH = (int)Math.Ceiling(MinHeight * scale);
        int left = startBounds.Left, top = startBounds.Top, right = startBounds.Right, bottom = startBounds.Bottom;
        if (edge.X == -1) left = Math.Min(right - minW, left + dx);
        if (edge.X == 1) right = Math.Max(left + minW, right + dx);
        if (edge.Y == -1) top = Math.Min(bottom - minH, top + dy);
        if (edge.Y == 1) bottom = Math.Max(top + minH, bottom + dy);
        Desktop.Move(Handle, Bounds.FromLTRB(left, top, right, bottom));
        e.Handled = true;
    }

    private void PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (swipeStart.HasValue)
        {
            EndSwipe(e.GetPosition(this));
            e.Handled = true;
            return;
        }
        if (edge != default) { ReleaseMouseCapture(); e.Handled = true; }
    }

    private void FinishSizing()
    {
        if (edge == default) return;
        edge = default;
        Cursor = null;
        RememberPosition();
    }

    private void RememberPosition()
    {
        Desktop.Remember(Handle, Host);
        Desktop.Restore(Handle, Host);
        Changed?.Invoke(Host, true);
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (App.HandleAppearanceKey(e)) return;
        if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            if (Editor.NoteText.IsKeyboardFocusWithin) Editor.NoteText.OpenEditMenu();
            else ShowMenu(Keyboard.FocusedElement as TextBox, false);
            e.Handled = true;
        }
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        switch (e.Key)
        {
            case Key.S when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                ((App)Application.Current).ExportNote(this,Card); break;
            case Key.M when Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift):
                ((App)Application.Current).ImportNotes(this,Card.Book); break;
            case Key.I when !Card.IsList && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):
                Editor.NoteText.ChooseImages(); break;
            case Key.O:
                Requested?.Invoke(Card, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? CardAction.PopOut : CardAction.OpenPage);
                break;
            case Key.H: Requested?.Invoke(Card, CardAction.Library); break;
            case Key.Tab when Host.HasStack:
                Slide(new Vector(0, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : -1));
                break;
            case Key.N:
                Requested?.Invoke(Card, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? CardAction.NewList : CardAction.NewNote);
                break;
            case Key.P: PinClick(this, e); break;
            case Key.S: FlushRequested?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OpenMenu(object sender, RoutedEventArgs e) => ShowMenu(null, false);
    private void OpenInNotebook(object sender, RoutedEventArgs e) => Requested?.Invoke(Card, CardAction.OpenPage);

    private void RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (ParentOf<PictureView>(e.OriginalSource) is { } picture) { picture.PictureMenu(); return; }
        if (Editor.NoteText.IsMouseOver) { Editor.NoteText.OpenEditMenu(); return; }
        ShowMenu(ParentOf<TextBox>(e.OriginalSource), true);
    }

    private void ShowMenu(TextBox? editor, bool atPointer)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = More,
            Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Bottom
        };
        void Add(string label, string glyph, Action action, bool enabled = true)
        {
            var icon = new TextBlock { FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"), Text = glyph, FontSize = 14 };
            var item = new MenuItem { Header = label, Icon = icon, IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (editor != null)
        {
            Add("剪切", "\uE8C6", editor.Cut, editor.SelectionLength > 0);
            Add("复制", "\uE8C8", editor.Copy, editor.SelectionLength > 0);
            Add("粘贴", "\uE77F", editor.Paste);
            Add("全选", "\uE8B3", editor.SelectAll);
            menu.Items.Add(new Separator());
        }
        Add("在笔记本中打开", "\uE8A7", () => Requested?.Invoke(Card, CardAction.OpenPage));
        Add("在独立窗口打开", "\uE8A7", () => Requested?.Invoke(Card, CardAction.PopOut));
        Add("笔记本首页", "\uE80F", () => Requested?.Invoke(Card, CardAction.Library));
        if (!Card.IsList) Add("插入图片…", "\uEB9F", Editor.NoteText.ChooseImages);
        if (Application.Current is App app)
        {
            Add("导出当前笔记…", "\uE74E", () => app.ExportNote(this,Card));
            Add("主题与外观…", "\uE790", () => Dispatcher.BeginInvoke(() => app.OpenThemes()));
            Add(app.ToggleLabel, app.IsDark ? "\uE706" : "\uE708", app.ToggleNight);
        }
        menu.Items.Add(new Separator());
        if (Host.HasStack)
        {
            Add($"下一张  ({Host.SelectedIndex + 1}/{Host.Count})", "\uE8AB", () => Slide(new Vector(0, -1)));
            if (Host.Count > 2)
                Add("取出当前卡片", "\uE8B0", () => Requested?.Invoke(Host, CardAction.Detach));
            Add(Host.Count == 2 ? "拆开卡片" : "全部拆开", "\uE8A7", () => Requested?.Invoke(Host, CardAction.Split));
        }
        Add("叠放新便签", "\uE8A5", () => Requested?.Invoke(Host, CardAction.AppendNote));
        Add("叠放新待办", "\uE9D5", () => Requested?.Invoke(Host, CardAction.AppendList));
        if (HasMatch?.Invoke() == true)
            Add("与最近的卡片叠放", "\uE8C8", () => Requested?.Invoke(Host, CardAction.Merge));
        menu.Items.Add(new Separator());
        if (Card.IsList && Application.Current is App current && current.LastRemoval(Card) is { } removed)
            Add("撤销移除待办", "\uE7A7", () => current.RestorePage(removed));
        Add("新建便签", "\uE710", () => Requested?.Invoke(Card, CardAction.NewNote));
        Add("新建待办", "\uE73A", () => Requested?.Invoke(Card, CardAction.NewList));
        Add(Host.Pinned ? "取消置顶" : "始终置顶", Host.Pinned ? "\uE77A" : "\uE718", () => PinClick(this, new RoutedEventArgs()));
        menu.Items.Add(new Separator());
        Add(!Host.HasStack ? "隐藏卡片" : "隐藏整组", "\uED1A", () => Requested?.Invoke(Host, CardAction.Hide));
        Add("从桌面移除", "\uE738", () => Requested?.Invoke(Card, CardAction.Unlink));
        Add("将笔记移到回收站", "\uE74D", () => Requested?.Invoke(Host, CardAction.Delete));
        Add("最近删除", "\uE81C", () => Requested?.Invoke(Card, CardAction.RestoreDeleted));
        menu.IsOpen = true;
    }
}

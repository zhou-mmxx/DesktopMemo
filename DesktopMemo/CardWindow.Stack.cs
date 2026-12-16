using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace DesktopMemo;

public partial class CardWindow
{
    private Point? swipeStart;
    private bool startedOnPeek;
    private int animationVersion;
    private int wheelDistance;
    private long lastWheel;
    private bool wheelConsumed;
    internal CardFace Editor { get; private set; }
    private CardFace OtherView => Editor == FaceA ? FaceB : FaceA;
    private int previewIndex = -1;

    internal void RefreshStack()
    {
        UpdatePin();
        UpdateFront();
        ResetViews();
    }

    private void UpdateFront()
    {
        Title = Card.Label;
        Tools.Margin = Card.IsList ? new Thickness(0, 7, 45, 0) : new Thickness(0, 8, 11, 0);
        Counter.Text = Host.HasStack ? $"{Host.SelectedIndex + 1} / {Host.Count}" : "";
        StackPeek.Visibility = Host.HasStack ? Visibility.Visible : Visibility.Collapsed;
        var next = Host.Page(Host.Next(1));
        StackPeek.SetResourceReference(Border.BackgroundProperty, next.IsList ? "StackList" : "StackNote");
        StackPeek.ToolTip = $"下一张 · {next.Label}";
        More.ToolTip = !Host.HasStack ? "更多操作（也可右键）" : "滚轮或滑动切换 · 点击管理叠放";
    }

    private void PaperResized(object sender, SizeChangedEventArgs e) =>
        PaperArea.Clip = new RectangleGeometry(new Rect(e.NewSize), 22, 22);

    private void ResetViews()
    {
        ++animationVersion;
        previewIndex = -1;
        FaceA.RenderTransform = FaceB.RenderTransform = Transform.Identity;
        Editor.Visibility = Visibility.Visible;
        Editor.IsHitTestVisible = true;
        KeyboardNavigation.SetTabNavigation(Editor, KeyboardNavigationMode.Continue);
        OtherView.Visibility = Visibility.Collapsed;
        OtherView.IsHitTestVisible = false;
        KeyboardNavigation.SetTabNavigation(OtherView, KeyboardNavigationMode.None);
    }

    private static Vector Axis(Vector delta) => Math.Abs(delta.X) > Math.Abs(delta.Y)
        ? new Vector(Math.Sign(delta.X), 0) : new Vector(0, Math.Sign(delta.Y));

    private static int Step(Vector axis) => axis.X + axis.Y < 0 ? 1 : -1;

    private void Prepare(int index)
    {
        if (previewIndex == index) return;
        OtherView.Display(Host.Page(index), Host.Pinned, true);
        OtherView.IsHitTestVisible = false;
        OtherView.Visibility = Visibility.Visible;
        previewIndex = index;
    }

    internal void Slide(Vector direction)
    {
        if (direction.Length == 0) return;
        var axis = Axis(direction);
        GoTo(Host.Next(Step(axis)), axis);
    }

    internal void GoTo(int index) =>
        GoTo(index, new Vector(0, index < Host.SelectedIndex ? 1 : -1));

    private void GoTo(int index, Vector axis)
    {
        if (!Host.HasStack || index == Host.SelectedIndex || moving || edge != default) return;
        // Keep the next Ctrl+Tab routed to this window after the editor slides away.
        if (IsActive) Keyboard.Focus(Surface);
        var outgoing = Editor;
        var start = outgoing.RenderTransform as TranslateTransform;
        var travel = new Vector(PaperArea.ActualWidth * axis.X, PaperArea.ActualHeight * axis.Y);
        var offset = new Vector(start?.X ?? 0, start?.Y ?? 0);
        if (offset * travel < 0 || previewIndex != index) offset = default;

        Prepare(index);
        Host.Select(index);
        Editor = OtherView;
        previewIndex = -1;
        KeyboardNavigation.SetTabNavigation(outgoing, KeyboardNavigationMode.None);
        KeyboardNavigation.SetTabNavigation(Editor, KeyboardNavigationMode.Continue);
        UpdateFront();
        if (SystemParameters.ClientAreaAnimation && travel.Length > 0)
        {
            int version = ++animationVersion;
            outgoing.IsHitTestVisible = false;
            Editor.Visibility = Visibility.Visible;
            Editor.IsHitTestVisible = true;
            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(205);
            void Animate(CardFace view, Vector from, Vector to, bool final)
            {
                var translation = new TranslateTransform();
                view.RenderTransform = translation;
                var x = new DoubleAnimation(from.X, to.X, duration) { EasingFunction = easing };
                var y = new DoubleAnimation(from.Y, to.Y, duration) { EasingFunction = easing };
                if (final) y.Completed += (_, _) => { if (version == animationVersion) ResetViews(); };
                translation.BeginAnimation(TranslateTransform.XProperty, x);
                translation.BeginAnimation(TranslateTransform.YProperty, y);
            }
            Animate(outgoing, offset, travel, false);
            Animate(Editor, offset - travel, default, true);
        }
        else ResetViews();
        Changed?.Invoke(Host, true);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Host.HasStack || Keyboard.Modifiers != ModifierKeys.None || swipeStart.HasValue) return;
        // Never hijack a scrollable document. Its header and exposed edge remain switch targets.
        if (Editor.NoteText.IsMouseOver && Editor.NoteText.ExtentHeight > Editor.NoteText.ViewportHeight + 1 ||
            Editor.TaskScroll.IsMouseOver && Editor.TaskScroll.ScrollableHeight > 0) return;
        e.Handled = true;
        QueueWheel(e.Delta, false);
    }

    private void QueueWheel(int delta, bool horizontal)
    {
        if (delta == 0 || swipeStart.HasValue) return;
        long now = Environment.TickCount64;
        if (now - lastWheel > 235 || Math.Sign(wheelDistance) != Math.Sign(delta))
        {
            wheelDistance = 0;
            wheelConsumed = false;
        }
        lastWheel = now;
        if (wheelConsumed) return;
        wheelDistance += delta;
        if (Math.Abs(wheelDistance) < 55) return;
        wheelConsumed = true;
        int sign = Math.Sign(wheelDistance);
        Slide(horizontal ? new Vector(-sign, 0) : new Vector(0, sign));
    }

    private bool IsPeek(Point p) => Host.HasStack && p.Y is >= 6 and < 17 &&
        p.X > 27 && p.X < ActualWidth - 27;

    private bool TryBeginSwipe(MouseButtonEventArgs e)
    {
        if (!Host.HasStack || e.LeftButton != MouseButtonState.Pressed) return false;
        var p = e.GetPosition(this);
        startedOnPeek = IsPeek(p);
        if (!startedOnPeek)
        {
            var paper = e.GetPosition(PaperArea);
            if (EdgeAt(p) != default || paper.Y < 40 ||
                ParentOf<ButtonBase>(e.OriginalSource) != null || ParentOf<ScrollBar>(e.OriginalSource) != null) return false;
            var text = Editor.NoteText.IsMouseOver ? Editor.NoteText : ParentOf<TextBoxBase>(e.OriginalSource);
            if (text is TextBox || text is NoteBodyBox note &&
                note.Text.Length != 0 && note.GetCharacterIndexFromPoint(e.GetPosition(note), false) >= 0) return false;
        }
        if (!CaptureMouse()) return false;
        swipeStart = p;
        return true;
    }

    private void MoveSwipe(Point position)
    {
        if (swipeStart is not { } start) return;
        var delta = position - start;
        if (delta.Length < 4) return;
        var axis = Axis(delta);
        var extent = axis.X == 0 ? PaperArea.ActualHeight : PaperArea.ActualWidth;
        var shift = axis * Math.Min(Math.Abs(delta * axis), extent * .8);
        ++animationVersion;
        Prepare(Host.Next(Step(axis)));
        Editor.RenderTransform = new TranslateTransform(shift.X, shift.Y);
        OtherView.RenderTransform = new TranslateTransform(shift.X - extent * axis.X, shift.Y - extent * axis.Y);
    }

    private void EndSwipe(Point position)
    {
        if (swipeStart is not { } start) return;
        var delta = position - start;
        swipeStart = null;
        ReleaseMouseCapture();
        if (Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) >= 28) Slide(delta);
        else if (startedOnPeek && delta.Length < 7) Slide(new Vector(0, -1));
        else
        {
            ResetViews();
            if (delta.Length >= 7) return;
            if (Card.IsList) Editor.Draft.Focus();
            else
            {
                var text = Editor.NoteText;
                text.Focus();
                int index = text.GetCharacterIndexFromPoint(TranslatePoint(position, text), true);
                text.CaretIndex = index < 0 ? text.Text.Length : index;
            }
        }
    }

    private void CancelSwipe()
    {
        if (swipeStart == null) return;
        swipeStart = null;
        ResetViews();
    }
}

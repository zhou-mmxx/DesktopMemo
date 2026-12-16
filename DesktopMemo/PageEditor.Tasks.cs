using System.Windows.Controls.Primitives;

namespace DesktopMemo;

public partial class PageEditor
{
    // This is a view preference. The underlying list and other windows keep
    // their order, even when a checkbox hides its own row in this editor.
    public static readonly DependencyProperty OpenTasksOnlyProperty =
        DependencyProperty.Register(nameof(OpenTasksOnly), typeof(bool), typeof(PageEditor), new PropertyMetadata(false));
    public bool OpenTasksOnly
    {
        get => (bool)GetValue(OpenTasksOnlyProperty);
        private set => SetValue(OpenTasksOnlyProperty, value);
    }

    private void RefreshTaskStatus()
    {
        if (Page is not { IsList: true } list)
        {
            FilterTasks.Visibility = Visibility.Collapsed;
            return;
        }
        int total = list.Tasks.Count;
        int done = list.Tasks.Count(t => t.Done);
        TaskFill.Width = total == 0 ? 0 : 96.0 * done / total;
        TaskCount.Text = $"已完成 {done} / {total}";
        FilterTasks.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterTasks.Content = OpenTasksOnly ? $"显示已完成 ({done})" : "隐藏已完成";
        TaskEmpty.Visibility = total == 0 || (OpenTasksOnly && total == done) ? Visibility.Visible : Visibility.Collapsed;
        TaskEmpty.Text = total == 0 ? "在上方添加第一条待办" : "全部完成了";
    }

    private void FilterClick(object sender, RoutedEventArgs e)
    {
        OpenTasksOnly = !OpenTasksOnly;
        RefreshTaskStatus();
        TaskScroller.ScrollToHome();
    }

    private T? RowElement<T>(Todo item, string name) where T : FrameworkElement
    {
        if (TaskRows.ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter row) return null;
        return row.ContentTemplate?.FindName(name, row) as T;
    }

    internal void OpenRemark(Todo item)
    {
        if (Page is not { IsList: true } list || !list.Tasks.Contains(item)) return;
        if (OpenTasksOnly && item.Done) { OpenTasksOnly = false; RefreshTaskStatus(); }
        // From a desktop card, the separate editor may only just have been shown.
        Dispatcher.BeginInvoke(() =>
        {
            if (Page != list || !list.Tasks.Contains(item) || !IsVisible) return;
            TaskRows.UpdateLayout();
            if (RowElement<ToggleButton>(item, "RemarkToggle") is not { } toggle
                || RowElement<TextBox>(item, "RemarkBox") is not { } box) return;
            toggle.IsChecked = true;
            TaskRows.UpdateLayout();
            box.Focus();
            box.CaretIndex = box.Text.Length;
            box.BringIntoView();
        }, DispatcherPriority.Input);
    }

    private void TaskDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || sender is not TextBox { DataContext: Todo item }) return;
        e.Handled = true;
        OpenRemark(item);
    }

    private void RemarkLineClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Todo item }) return;
        e.Handled = true;
        OpenRemark(item);
    }

    private void RemarkClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: Todo item } toggle) return;
        if (toggle.IsChecked == true) OpenRemark(item);
        else app.Flush();
    }

    private void RemarkChanged(object sender, TextChangedEventArgs e)
    {
        if (updating || Page == null || sender is not TextBox { IsKeyboardFocusWithin: true, DataContext: Todo item } field ||
            !Page.Tasks.Contains(item)) return;
        item.Remark = field.Text;
        app.EditPage(Page);
    }

    internal bool CloseFocusedRemark()
    {
        if (Keyboard.FocusedElement is not TextBox { Name: "RemarkBox", DataContext: Todo item } ||
            RowElement<ToggleButton>(item, "RemarkToggle") is not { IsChecked: true } toggle) return false;
        toggle.IsChecked = false;
        RowElement<TextBox>(item, "Description")?.Focus();
        app.Flush();
        return true;
    }

    private void RemarkKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            e.Handled = CloseFocusedRemark();
    }
}

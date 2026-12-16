namespace DesktopMemo;

// A window owns two reusable surfaces, one for editing and one for the
// adjacent card during a swipe. No window or editor is allocated per page.
public partial class CardFace : UserControl
{
    private bool loaded;
    private Memo Card { get; set; } = null!;
    internal event Action<Memo, bool>? Changed;
    internal event Action? PinRequested;

    public CardFace() => InitializeComponent();

    internal void Display(Memo card, bool pinned, bool stacked)
    {
        if (Card != card)
        {
            loaded = false;
            Card = card;
            Heading.Text = card.Title;
            NoteText.BindPage(card);
            Draft.Text = card.Draft;
            Rows.ItemsSource = card.IsList ? card.Tasks : null;
            foreach (var field in new[] { Heading, Draft })
            {
                field.IsUndoEnabled = false;
                field.IsUndoEnabled = true;
                field.CaretIndex = 0;
                field.ScrollToHome();
            }
            TaskScroll.ScrollToHome();
            loaded = true;
        }
        SyncContent(card);
        NoteView.Visibility = card.IsList ? Visibility.Collapsed : Visibility.Visible;
        ListView.Visibility = card.IsList ? Visibility.Visible : Visibility.Collapsed;
        Heading.Margin = new Thickness(0, 0, stacked ? 108 : 65, 0);
        ListTitleArea.Margin = new Thickness(14, 0, stacked ? 140 : 104, 0);
        NotePin.SetResourceReference(ForegroundProperty, pinned ? "PinOn" : "PinOff");
        NotePin.ToolTip = pinned ? "取消置顶" : "始终置顶";
        ListPin.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void SyncContent(Memo page)
    {
        if (Card != page) return;
        loaded = false;
        if (Heading.Text != page.Title) Heading.Text = page.Title;
        if (NoteText.Text != page.Body) NoteText.Text = page.Body;
        if (Draft.Text != page.Draft) Draft.Text = page.Draft;
        ListHeading.Text = page.PageTitle;
        ListHeading.ToolTip = page.PageTitle;
        RefreshLabels();
        loaded = true;
    }

    private void PinClick(object sender, RoutedEventArgs e) => PinRequested?.Invoke();

    private void RefreshLabels()
    {
        DateLabel.Text = Card.Updated.ToLocalTime().ToString("M月d日");
        bool hasTasks = Card.Tasks.Count > 0;
        Watermark.Visibility = hasTasks ? Visibility.Collapsed : Visibility.Visible;
        TaskScroll.Visibility = hasTasks ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ContentChanged(bool immediate = false)
    {
        Card.Updated = DateTimeOffset.Now;
        RefreshLabels();
        Changed?.Invoke(Card, immediate);
    }

    private void EditChanged(object sender, TextChangedEventArgs e)
    {
        if (!loaded) return;
        if (sender == Draft && Card.IsList) Card.Draft = Draft.Text;
        else if (sender == Heading && !Card.IsList) Card.Title = Heading.Text;
        else if (sender == NoteText && !Card.IsList) Card.Body = NoteText.Text;
        else return;
        ContentChanged();
    }

    private void TitleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && NoteText.PastePictureFromTitle())
            e.Handled = true;
        if (e.Key != Key.Enter) return;
        NoteText.Focus();
        e.Handled = true;
    }

    private void DraftKeyDown(object sender, KeyEventArgs e)
    {
        // WPF reports Key.ImeProcessed while the input method is accepting a candidate.
        if (e.Key != Key.Enter) return;
        AddTaskClick(sender, e);
        e.Handled = true;
    }

    private void AddTaskClick(object sender, RoutedEventArgs e)
    {
        string text = Draft.Text.Trim();
        if (text.Length != 0)
        {
            ((App)Application.Current).AddTodo(Card, new Todo { Text = text });
            Draft.Clear();
            Draft.IsUndoEnabled = false;
            Draft.IsUndoEnabled = true;
            ContentChanged(true);
            TaskScroll.ScrollToHome();
        }
        Draft.Focus();
    }

    private void ToggleTask(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: Todo item } check) return;
        item.Done = check.IsChecked == true;
        ContentChanged(true);
    }

    private void TaskEdited(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { IsKeyboardFocusWithin: true, DataContext: Todo item } box) return;
        item.Text = box.Text;
        ContentChanged();
    }

    private void TaskKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control &&
            sender is TextBox { DataContext: Todo item })
        {
            e.Handled = true;
            ShowTaskRemark(item);
            return;
        }
        if (e.Key == Key.Enter) { e.Handled = true; Draft.Focus(); }
    }

    private void TaskDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) OpenTaskRemark(sender, e);
    }

    private void OpenTaskRemark(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Todo item }) return;
        e.Handled = true;
        ShowTaskRemark(item);
    }

    internal void ShowTaskRemark(Todo item)
    {
        if (Card.Tasks.Contains(item)) ((App)Application.Current).OpenSeparate(Card)?.Document.OpenRemark(item);
    }

    private void OnTaskBlur(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (loaded && sender is TextBox { DataContext: Todo item } box && Card.Tasks.Contains(item) && string.IsNullOrWhiteSpace(box.Text))
        {
            box.SetCurrentValue(TextBox.TextProperty, "未命名待办");
            item.Text = box.Text;
            ContentChanged();
        }
    }

    private void DeleteTask(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Todo item }) return;
        ((App)Application.Current).TrashTodo(Card, item);
    }

}

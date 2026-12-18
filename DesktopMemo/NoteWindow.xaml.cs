namespace DesktopMemo;

// Each editor is a top-level window with its own taskbar entry. Closing the
// notebook must not tear down an open document or detach its desktop card.
public partial class NoteWindow : Window
{
    private readonly App app;
    internal Memo Page { get; }

    internal NoteWindow(App app, Memo page, int position)
    {
        this.app = app;
        Page = page;
        InitializeComponent();
        SourceInitialized += (_, _) => app.UpdateTitleBar(this);
        var area = SystemParameters.WorkArea;
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        double step = 28 * (position % 6);
        Left = area.Left + Math.Min(area.Width - Width, (area.Width - Width) / 2 + step);
        Top = area.Top + Math.Min(area.Height - Height, (area.Height - Height) / 2 + step);
        Document.Attach(app, separate: true);
        Document.LoadPage(page);
        Sync();
        ContentRendered += (_, _) =>
        {
            if (Document.IsKeyboardFocusWithin) return;
            if (page.IsList) Document.NewItem.Focus();
            else if (page.Title.Length == 0 && page.Body.Length == 0) Document.PageName.Focus();
            else Document.Body.Focus();
        };
    }

    internal void Sync()
    {
        Document.SyncContent();
        Title = $"{Page.PageTitle} · 桌面备忘录";
        Summary.Text = Page.Summary;
        SaveStatus(app.CurrentSaveStatus);
    }

    internal void SaveStatus(string text)
    {
        SaveLabel.Text = text;
        SaveDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            text.Contains("失败") ? "StatusFail" : text.Contains("正在") ? "StatusSaving" : "StatusSaved");
    }

    private void BackToLibrary(object sender, RoutedEventArgs e) => app.OpenNotebook(Page);
    private void SaveOnBlur(object? sender, EventArgs e) => app.Flush();

    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (App.HandleAppearanceKey(e)) return;
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key is Key.S or Key.M)
        {
            e.Handled = true;
            if (e.Key == Key.S) app.ExportNote(this,Page);
            else app.ImportNotes(this,Page.Book);
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.W: Close(); break;
            case Key.S: app.Flush(); break;
            case Key.F: Document.ShowFind(); break;
            case Key.O: app.OpenNotebook(Page); break;
            case Key.H: app.OpenNotebook(); break;
            default: return;
        }
        e.Handled = true;
    }
}

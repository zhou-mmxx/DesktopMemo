using System.Windows.Automation;

namespace DesktopMemo;

public partial class ThemePicker : Window
{
    private readonly App app;
    internal ThemeFamily Family { get; private set; }
    internal Appearance Mode { get; private set; }
    private bool? darkPreview;

    internal ThemePicker(App app)
    {
        this.app = app;
        Family = app.Family;
        Mode = app.Preference;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 12);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 12);
        foreach (var option in Enum.GetValues<Appearance>())
        {
            var label = App.AppearanceLabel(option);
            var button = new Button { Tag = option, Content = label, FontSize = 13, Padding = new Thickness(15,6,15,6) };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => SelectMode(option);
            ModeButtons.Children.Add(button);
        }
        foreach (var choice in ThemeCatalog.All)
        {
            var button = new ThemeOption(choice);
            button.Click += (_, _) => SelectFamily(choice.Id);
            Choices.Children.Add(button);
        }
        ShowSelection();
        ContentRendered += (_, _) =>
            Choices.Children.OfType<ThemeOption>().First(option => option.Choice.Id == Family).Focus();
    }

    internal void SelectMode(Appearance mode)
    {
        Mode = mode;
        app.RefreshAppearance();
    }

    internal void SelectFamily(ThemeFamily family)
    {
        Family = family;
        app.RefreshAppearance();
    }

    internal void ShowSelection()
    {
        bool dark = app.IsDark;
        var selected = ThemeCatalog.Get(Family);
        ActiveVariant.Text = $"{selected.Name}  ·  {selected.VariantName(dark)}";
        foreach (Button button in ModeButtons.Children)
        {
            bool active = (Appearance)button.Tag == Mode;
            if (active) button.SetResourceReference(BackgroundProperty, "PanelSurface");
            else button.ClearValue(BackgroundProperty);
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            button.SetResourceReference(ForegroundProperty, active ? "TextMain" : "TextSecond");
        }
        foreach (ThemeOption option in Choices.Children)
        {
            if (darkPreview != dark) option.ShowVariant(dark);
            option.Select(option.Choice.Id == Family);
        }
        darkPreview = dark;
    }

    private void OnPickerKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            return;
        }
        if (e.Key == Key.L && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            SelectMode(app.IsDark ? Appearance.Light : Appearance.Dark);
            e.Handled = true;
        }
    }

    private void ApplyChoice(object sender, RoutedEventArgs e) => DialogResult = true;
    private void Dismiss(object sender, RoutedEventArgs e) => DialogResult = false;
}

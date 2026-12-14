using System.Windows.Automation;

namespace DesktopMemo;

public partial class ThemeOption : Button
{
    internal ThemeChoice Choice { get; }

    internal ThemeOption(ThemeChoice choice)
    {
        Choice = choice;
        InitializeComponent();
        FamilyName.Text = choice.Name;
    }

    internal void ShowVariant(bool dark)
    {
        Sample.Resources = ThemeCatalog.Create(Choice.Id, dark);
        VariantName.Text = Choice.VariantName(dark);
        ToolTip = $"{Choice.Name} · {VariantName.Text}";
    }

    internal void Select(bool chosen)
    {
        BorderThickness = new Thickness(chosen ? 2 : 1);
        OptionContent.Margin = new Thickness(chosen ? 6 : 7);
        SetResourceReference(BorderBrushProperty, chosen ? "NavActiveIcon" : "TileOutline");
        Check.Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(this, $"{Choice.Name} · {VariantName.Text}" + (chosen ? "，当前选择" : ""));
    }
}

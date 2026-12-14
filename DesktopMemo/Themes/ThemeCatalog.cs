namespace DesktopMemo;

// Stable identifiers are persisted separately from the light/dark preference.
internal enum ThemeFamily { Original, GitHub, Nord, Solarized, Catppuccin, RosePine, TokyoNight, Dracula, AtomOne }

internal sealed record ThemeVariant(string Name, uint Background, uint Sidebar, uint Surface, uint Text,
    uint Accent, uint Secondary, uint Green, uint Gold, uint Red, uint Purple);

internal sealed record ThemeChoice(ThemeFamily Id, string Name, ThemeVariant? Day, ThemeVariant? Night)
{
    internal ThemeVariant? Variant(bool dark) => dark ? Night : Day;
    internal string VariantName(bool dark) => Variant(dark)?.Name ?? (dark ? "月夜" : "暖纸");
}

internal static class ThemeCatalog
{
    // Source palettes and their license notices are listed in licenses/Theme-Palettes.txt.
    // Each row is a light/dark pair. Surface tones and the choice of action
    // color are tailored to a writing app rather than syntax highlighting.
    internal static readonly IReadOnlyList<ThemeChoice> All =
    [
        new(ThemeFamily.Original, "原版", null, null),
        new(ThemeFamily.GitHub, "GitHub",
            new("Light", 0xFFFFFF,0xF6F8FA,0xFFFFFF,0x1F2328,0x1A7F37,0x0969DA,0x1A7F37,0x9A6700,0xCF222E,0x8250DF),
            new("Dark", 0x0D1117,0x010409,0x151B23,0xF0F6FC,0x3FB950,0x58A6FF,0x56D364,0xE3B341,0xFF7B72,0xBE8FFF)),
        new(ThemeFamily.Nord, "Nord",
            new("Snow Storm", 0xECEFF4,0xE5E9F0,0xF7F9FC,0x2E3440,0x5E81AC,0x81A1C1,0x659581,0xD08770,0xBF616A,0xB48EAD),
            new("Polar Night", 0x2E3440,0x29303B,0x3B4252,0xECEFF4,0x88C0D0,0x81A1C1,0xA3BE8C,0xEBCB8B,0xBF616A,0xB48EAD)),
        new(ThemeFamily.Solarized, "Solarized",
            new("Light", 0xFDF6E3,0xEEE8D5,0xFFFAEC,0x073642,0x2AA198,0x268BD2,0x859900,0xB58900,0xDC322F,0x6C71C4),
            new("Dark", 0x002B36,0x00232D,0x073642,0xEEE8D5,0x2AA198,0x268BD2,0x859900,0xB58900,0xDC322F,0x6C71C4)),
        new(ThemeFamily.Catppuccin, "Catppuccin",
            new("Latte", 0xEFF1F5,0xE6E9EF,0xFAFBFE,0x4C4F69,0x8839EF,0xEA76CB,0x40A02B,0xDF8E1D,0xD20F39,0x7287FD),
            new("Mocha", 0x1E1E2E,0x181825,0x313244,0xCDD6F4,0xCBA6F7,0xF5C2E7,0xA6E3A1,0xF9E2AF,0xF38BA8,0x89B4FA)),
        new(ThemeFamily.RosePine, "Rosé Pine",
            new("Dawn", 0xFAF4ED,0xF2E9E1,0xFFFAF3,0x464261,0xB4637A,0x907AA9,0x56949F,0xEA9D34,0xB4637A,0x907AA9),
            new("Main", 0x191724,0x16141F,0x1F1D2E,0xE0DEF4,0xEBBCBA,0xC4A7E7,0x9CCFD8,0xF6C177,0xEB6F92,0xC4A7E7)),
        new(ThemeFamily.TokyoNight, "Tokyo Night",
            new("Day", 0xE1E2E7,0xD5D8E3,0xF0F1F6,0x243766,0x3760BF,0x9854F1,0x587539,0xA27629,0xF52A65,0x9854F1),
            new("Night", 0x1A1B26,0x15161E,0x24283B,0xC0CAF5,0x7AA2F7,0xBB9AF7,0x9ECE6A,0xE0AF68,0xF7768E,0xBB9AF7)),
        new(ThemeFamily.Dracula, "Dracula",
            new("Alucard", 0xFFFBEB,0xF4EFDF,0xFFFEF7,0x1F1F1F,0xA3144D,0x644AC9,0x14710A,0xA34D14,0xCB3A2A,0x644AC9),
            new("Dark", 0x282A36,0x21222C,0x343746,0xF8F8F2,0xFF79C6,0xBD93F9,0x50FA7B,0xFFB86C,0xFF5555,0xBD93F9)),
        new(ThemeFamily.AtomOne, "Atom One",
            new("One Light", 0xFAFAFA,0xF0F0F1,0xFFFFFF,0x383A42,0x0184BC,0x4078F2,0x50A14F,0xC18401,0xCA1243,0xA626A4),
            new("One Dark", 0x282C34,0x21252B,0x303640,0xABB2BF,0x61AFEF,0x56B6C2,0x98C379,0xE5C07B,0xE06C75,0xC678DD))
    ];

    internal static ThemeChoice Get(ThemeFamily family) => All.First(c => c.Id == family);
    internal static ThemeFamily Parse(string? value) =>
        All.FirstOrDefault(item => item.Id.ToString() == value)?.Id ?? ThemeFamily.Original;

    internal static ResourceDictionary Create(ThemeFamily family, bool dark)
    {
        var file = dark ? "Dark" : "Light";
        var resources = new ResourceDictionary
        {
            Source = new Uri($"/{typeof(App).Assembly.GetName().Name};component/Themes/{file}.xaml", UriKind.Relative)
        };
        if (Get(family).Variant(dark) is { } colors) ThemePalette.Apply(resources, colors, dark);
        return resources;
    }
}

namespace DesktopMemo;

internal static class ThemePalette
{
    private static Color Rgb(uint hex) => Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
    private static Color Mix(Color from, Color to, double t)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        return Color.FromRgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }

    private static double Luminance(Color c) => .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB;
    internal static double Contrast(Color a, Color b)
    {
        var x = Luminance(a); var y = Luminance(b);
        return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05);
    }

    private static LinearGradientBrush Gradient(Color from, Color to, double slope = .4)
    {
        var gradient = new LinearGradientBrush(from, to, new Point(0,0), new Point(1,slope));
        gradient.Freeze();
        return gradient;
    }

    internal static void Apply(ResourceDictionary target, ThemeVariant v, bool dark)
    {
        var bg = Rgb(v.Background); var side = Rgb(v.Sidebar); var surface = Rgb(v.Surface);
        var text = Rgb(v.Text); var accent = Rgb(v.Accent); var secondary = Rgb(v.Secondary);
        var green = Rgb(v.Green); var gold = Rgb(v.Gold); var red = Rgb(v.Red);
        var contrastEnd = dark ? Colors.White : Colors.Black;
        void Set(Color color, params string[] names)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            foreach (var key in names) target[key] = brush;
        }
        // Syntax colors can be hard to read on tinted controls. Retain their hue
        // while moving toward white or black just far enough for small text.
        Color Readable(Color color, params Color[] surfaces)
        {
            for (int i = 0; i <= 40; i++)
            {
                Color candidate = Mix(color, contrastEnd, i / 40d);
                if (surfaces.All(s => Contrast(candidate, s) >= 4.55)) return candidate;
            }
            return contrastEnd;
        }
        var tint = Mix(surface, accent, dark ? .17 : .12);
        var hover = Mix(surface, accent, dark ? .08 : .045);
        var active = Mix(side, accent, dark ? .22 : .15);
        var goodTint = Mix(surface, green, dark ? .16 : .11);
        var border = Mix(surface, text, dark ? .18 : .16);
        var muted = Readable(Mix(text, bg, .38), bg, surface, side, hover);
        var normal = Readable(text, bg, surface, side, hover, tint);
        var body = Readable(Mix(text, bg, .11), bg, surface, hover);
        var heading = Readable(accent, tint, active, surface, bg, side);
        var onAccent = Contrast(accent, Colors.Black) > Contrast(accent, Colors.White) ? Colors.Black : Colors.White;
        var bannerA = Mix(bg, accent, dark ? .055 : .05);
        var bannerB = Mix(bg, secondary, dark ? .17 : .13);
        var paper = Mix(bg, accent, dark ? .055 : .042);
        var band = Mix(paper, accent, dark ? .27 : .22);
        var tool = Mix(bg, text, dark ? .07 : .055);
        var success = Readable(green, surface, goodTint, bg, hover);

        target["Banner"] = Gradient(bannerA, bannerB);
        Set(bg, "WindowSurface");
        Set(side, "SidebarSurface", "FooterSurface");
        Set(surface, "PanelSurface", "SidebarField", "TileSurface", "MenuSurface");
        Set(hover, "TileHover");
        Set(border, "TileOutline", "FieldOutline", "PanelOutline", "MenuOutline", "Divider");
        Set(Mix(side, text, .15), "Line");
        Set(Mix(bg, text, .11), "FineLine");
        Set(tool, "ToolbarSurface", "InputSurface", "ActiveFill");
        Set(accent, "TileFocus", "Honey", "Quote", "Selection");
        Set(onAccent, "OnHoney");
        Set(Readable(normal, bannerA, bannerB, active), "TextMain");
        Set(body, "BodyText", "DialogText", "NavText");
        Set(Readable(Mix(text, bg, .21), side, surface, bg, hover, tool), "TextSecond", "ControlText", "NavIcon");
        Set(muted, "SoftText", "MutedText", "Completed");
        Set(Readable(muted, paper, surface, bg, tool), "HintText");
        Set(active, "NavActive", "MenuHover");
        Set(heading, "NavActiveText", "NavActiveIcon", "NoteIcon");
        Set(Readable(Mix(text, accent, .35), bannerA, bannerB, bg), "BannerText");
        Set(tint, "NoteTint");
        Set(goodTint, "ListTint");
        Set(success, "ListIcon", "Good", "StatusSaved");
        Set(Readable(gold, bg, surface, hover), "Favorite", "StatusSaving");
        Set(Readable(red, surface, bg, hover), "Danger", "StatusFail");
        Set(Mix(surface, red, .46), "DangerOutline");
        Set(Readable(gold, side), "BookGold");
        Set(Readable(green, side), "BookGreen");
        Set(Readable(secondary, side), "BookBlue");
        Set(Readable(red, side), "BookRed");
        Set(Readable(Rgb(v.Purple), side), "BookPurple");

        Set(paper, "Paper");
        Set(band, "Band");
        Set(Readable(text, paper, active, surface), "Ink");
        Set(Readable(body, paper, surface, bg, tool), "Pencil");
        Set(Readable(accent, paper, band, bg, surface, tool), "Gold", "CardIcon", "PinOn");
        Set(Readable(muted, paper, band), "PinOff", "CardMuted");
        Set(Mix(band, text, .23), "StackList");
        Set(Mix(paper, text, .29), "StackNote");
        Set(Mix(paper, accent, .20), "WatermarkRing");
        Set(Mix(paper, accent, .35), "WatermarkMark");
        Set(Readable(accent, paper, bg), "CheckBorder", "CheckHover", "CheckSelected");
        Set(Color.FromArgb(118, muted.R, muted.G, muted.B), "ScrollThumb");
        Set(Mix(side,text,.30), "ToggleOff");
        Set(dark ? onAccent : Colors.White, "ToggleDot");
        Set(onAccent, "LogoOutline");
        Set(Mix(accent, onAccent, .13), "LogoPaper");

        if (dark)
        {
            var leaf = Mix(bannerA, secondary, .26);
            Set(Mix(leaf, text, .40), "NightOutline");
            Set(Mix(leaf, text, .67), "NightHighlight");
            Set(Mix(leaf, text, .42), "NightRule");
            Set(Mix(bannerA, bg, .55), "NightCover");
            Set(Mix(bannerA, text, .25), "NightOuter");
            Set(Mix(leaf, text, .32), "NightInner", "NightPageEdge");
            Set(leaf, "NightPageBright");
            Set(Mix(leaf, bg, .61), "NightPageDark");
            Set(Mix(accent, text, .30), "NightUnderline");
            Set(Mix(text, gold, .37), "NightMoon");
            Set(Mix(accent, text, .2), "NightStar");
            Set(Mix(secondary, text, .30), "NightStarCool");
            target["Ribbon"] = Gradient(Mix(accent, bg, .33), accent, 2);
            target["NightLeft"] = Gradient(Mix(leaf, text, .12), Mix(leaf, bg, .50), .12);
            target["NightRight"] = Gradient(Mix(leaf, bg, .33), Mix(leaf, text, .10), .12);
        }
        else
        {
            Set(Mix(accent, text, .22), "DayCoverEdge");
            Set(Mix(accent, surface, .22), "DayCover", "DayPencil");
            Set(Mix(accent, text, .60), "DayOutline");
            Set(Mix(accent, text, .64), "DayInk", "DayPencilEdge", "DayTabEdge");
            Set(Mix(accent, text, .22), "DaySpine", "DayPencilShade");
            Set(Mix(green, text, .45), "DayCheck", "DayBookmarkEdge");
            Set(Mix(red, surface, .40), "DayPaperTab");
            Set(Mix(surface,accent,.04), "DayPaper");
            Set(Mix(surface,accent,.15), "DayCrease");
            Set(Mix(accent,text,.30), "DayRuleStrong");
            Set(Mix(accent,bg,.41), "DayRule", "DayDash");
            Set(Mix(secondary,bg,.11), "DayStar");
            Set(Mix(green,text,.32), "DayStem");
            Set(Mix(green,bg,.30), "DayLeaf");
            Set(Mix(green,bg,.48), "DayLightLeaf");
            Set(Mix(secondary,bg,.22), "DayBookmark");
            Set(Mix(red,bg,.46), "DayEraser");
            Set(Mix(gold,bg,.59), "DayWood");
        }
    }
}

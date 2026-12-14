using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DesktopMemo;

internal enum Appearance { System, Light, Dark }

public partial class App
{
    internal Appearance Preference { get; private set; } = Appearance.System;
    internal ThemeFamily Family { get; private set; } = ThemeFamily.Original;
    internal ThemeFamily RenderedFamily { get; private set; } = ThemeFamily.Original;
    internal bool IsDark { get; private set; }
    private bool appearanceDirty;
    private ThemePicker? themePicker;

    internal static string AppearanceLabel(Appearance mode) => mode switch
    {
        Appearance.Dark => "夜间模式",
        Appearance.Light => "浅色模式",
        _ => "跟随系统"
    };

    private static bool SystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    internal void SetAppearance(Appearance mode) => SetTheme(Family, mode);

    internal void SetTheme(ThemeFamily family, Appearance mode)
    {
        if (Preference != mode || Family != family)
        {
            Family = family;
            Preference = mode;
            appearanceDirty = true;
        }
        RefreshAppearance();
        if (appearanceDirty) Flush();
    }

    internal void OpenThemes(Window? owner = null)
    {
        if (themePicker != null) { themePicker.Activate(); return; }
        var picker = new ThemePicker(this);
        if (owner is { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            picker.Owner = owner;
            picker.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        themePicker = picker;
        bool apply = false;
        try { apply = picker.ShowDialog() == true; }
        finally
        {
            themePicker = null;
            if (apply) SetTheme(picker.Family, picker.Mode);
            else RefreshAppearance();
        }
    }

    internal void ToggleNight() => SetAppearance(IsDark ? Appearance.Light : Appearance.Dark);
    internal string ToggleLabel => IsDark ? "切换到浅色模式" : "切换到夜间模式";

    internal void RefreshAppearance(bool? systemDark = null)
    {
        // A preview must not leak into autosave if the editor loses focus.
        var mode = themePicker?.Mode ?? Preference;
        var family = themePicker?.Family ?? Family;
        bool dark = mode == Appearance.Dark ||
                    (mode == Appearance.System && (systemDark ?? SystemIsDark()));
        if (dark != IsDark || RenderedFamily != family)
        {
            // Replace only the palette. All windows keep their editors, scroll offsets,
            // undo stacks, selection, and pending text composition.
            Resources.MergedDictionaries[0] = ThemeCatalog.Create(family, dark);
            RenderedFamily = family;
            IsDark = dark;
            foreach (var window in editors.Values) UpdateTitleBar(window);
            SetTrayAppearance();
        }
        notebook?.ShowAppearance();
        themePicker?.ShowSelection();
    }

    private Drawing.Color ThemeColor(string key)
    {
        var c = ((SolidColorBrush)FindResource(key)).Color;
        return Drawing.Color.FromArgb(c.R, c.G, c.B);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int length);

    internal void UpdateTitleBar(Window window)
    {
        nint hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == 0 || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        int dark = IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int color = !IsDark && RenderedFamily == ThemeFamily.Original
                ? -1 : Drawing.ColorTranslator.ToWin32(ThemeColor("WindowSurface"));
            DwmSetWindowAttribute(hwnd, 35, ref color, sizeof(int));
            int ink = color == -1 ? -1 : Drawing.ColorTranslator.ToWin32(ThemeColor("TextMain"));
            DwmSetWindowAttribute(hwnd, 36, ref ink, sizeof(int));
        }
    }

    private void SetTrayAppearance()
    {
        if (trayMenu == null) return;
        bool native = !IsDark && RenderedFamily == ThemeFamily.Original;
        trayMenu.Renderer = native ? new Forms.ToolStripProfessionalRenderer() : new ThemedMenuRenderer(this);
        trayMenu.ForeColor = native ? Drawing.SystemColors.MenuText : ThemeColor("TextMain");
    }

    private void AddTrayAppearance(Forms.ToolStripMenuItem parent)
    {
        foreach (Appearance option in Enum.GetValues<Appearance>())
        {
            var item = new Forms.ToolStripMenuItem(AppearanceLabel(option)) { Checked = Preference == option };
            item.Click += (_, _) => Dispatcher.BeginInvoke(() => SetAppearance(option));
            parent.DropDownItems.Add(item);
        }
    }

    internal static bool HandleAppearanceKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return false;
        if (e.Key == Key.L) ((App)Current).ToggleNight();
        else if (e.Key == Key.T)
        {
            var owner = e.OriginalSource is DependencyObject node ? Window.GetWindow(node) : null;
            ((App)Current).OpenThemes(owner is CardWindow ? null : owner);
        }
        else return false;
        e.Handled = true;
        return true;
    }

    private sealed class ThemedMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        private readonly Drawing.Color text, disabled, check;
        public ThemedMenuRenderer(App app) : base(new TrayColors(app))
        {
            RoundedEdges = false;
            text = app.ThemeColor("TextMain");
            disabled = app.ThemeColor("MutedText");
            check = app.ThemeColor("NavActiveIcon");
        }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? text : disabled;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = disabled;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using var pen = new Drawing.Pen(check, 2);
            e.Graphics.DrawLines(pen, new Drawing.Point[] {
                new(r.Left+2, r.Top+r.Height/2), new(r.Left+r.Width/3, r.Bottom-3), new(r.Right-2, r.Top+3) });
        }
    }

    private sealed class TrayColors(App app) : Forms.ProfessionalColorTable
    {
        private readonly Drawing.Color Background = app.ThemeColor("MenuSurface");
        private readonly Drawing.Color Hover = app.ThemeColor("MenuHover");
        private readonly Drawing.Color Border = app.ThemeColor("MenuOutline");
        public override Drawing.Color ToolStripDropDownBackground => Background;
        public override Drawing.Color ImageMarginGradientBegin => Background;
        public override Drawing.Color ImageMarginGradientMiddle => Background;
        public override Drawing.Color ImageMarginGradientEnd => Background;
        public override Drawing.Color SeparatorDark => Border;
        public override Drawing.Color SeparatorLight => Background;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color MenuItemBorder => Hover;
    }
}

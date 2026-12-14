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
    internal bool IsDark { get; private set; }
    private bool appearanceDirty;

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

    internal void SetAppearance(Appearance mode)
    {
        if (Preference != mode)
        {
            Preference = mode;
            appearanceDirty = true;
        }
        RefreshAppearance();
        if (appearanceDirty) Flush();
    }

    internal void ToggleNight() => SetAppearance(IsDark ? Appearance.Light : Appearance.Dark);
    internal string ToggleLabel => IsDark ? "切换到浅色模式" : "切换到夜间模式";

    internal void RefreshAppearance(bool? systemDark = null)
    {
        bool dark = Preference == Appearance.Dark ||
                    (Preference == Appearance.System && (systemDark ?? SystemIsDark()));
        if (dark != IsDark)
        {
            // Replace only the palette. All windows keep their editors, scroll offsets,
            // undo stacks, selection, and pending text composition.
            string file = dark ? "Dark" : "Light";
            var palette = new ResourceDictionary
            {
                Source = new Uri($"/{typeof(App).Assembly.GetName().Name};component/Themes/{file}.xaml", UriKind.Relative)
            };
            Resources.MergedDictionaries[0] = palette;
            IsDark = dark;
            foreach (var window in editors.Values) UpdateTitleBar(window);
            SetTrayAppearance();
        }
        notebook?.ShowAppearance();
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
            int color = IsDark ? 0x221C19 : -1; // COLORREF, or restore the Windows caption.
            DwmSetWindowAttribute(hwnd, 35, ref color, sizeof(int));
        }
    }

    private void SetTrayAppearance()
    {
        if (trayMenu == null) return;
        trayMenu.Renderer = IsDark ? new NightMenuRenderer() : new Forms.ToolStripProfessionalRenderer();
        trayMenu.ForeColor = IsDark ? Drawing.Color.FromArgb(240, 240, 241) : Drawing.SystemColors.MenuText;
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
        if (e.Key != Key.L || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) return false;
        ((App)Current).ToggleNight();
        e.Handled = true;
        return true;
    }

    private sealed class NightMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public NightMenuRenderer() : base(new NightTrayColors()) { RoundedEdges = false; }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Drawing.Color.FromArgb(238, 240, 246) : Drawing.Color.FromArgb(143, 152, 172);
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Drawing.Color.Silver;
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using var pen = new Drawing.Pen(Drawing.Color.FromArgb(242, 198, 109), 2);
            e.Graphics.DrawLines(pen, new Drawing.Point[] {
                new(r.Left+2, r.Top+r.Height/2), new(r.Left+r.Width/3, r.Bottom-3), new(r.Right-2, r.Top+3) });
        }
    }

    private sealed class NightTrayColors : Forms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Background = Drawing.Color.FromArgb(39,43,52);
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(72,65,52);
        private static readonly Drawing.Color Border = Drawing.Color.FromArgb(65,71,83);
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

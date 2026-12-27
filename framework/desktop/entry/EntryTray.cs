#nullable enable
// 归序 2.0 · 桌面入口托盘图标、菜单与主题渲染。
using System;
using System.Windows.Media;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;
using Color = System.Windows.Media.Color;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    // ───────────── 托盘 ─────────────

    void EnsureEntryTray()
    {
        if (entryTray != null) return;
        var menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false, ShowCheckMargin = false,
            Font = new Drawing.Font("Microsoft YaHei UI", 9F),
            Padding = new Forms.Padding(2, 3, 2, 3),
        };
        entryTrayMenu = menu;
        menu.Items.Add(EntryTrayItem("显示工作台", () => EntryInvoke(EntryHomePage), bold: true));
        entryTrayTargetItem = EntryTrayItem("", EntryInvokeTarget, bold: false);
        menu.Items.Add(entryTrayTargetItem);
        menu.Items.Add(EntryTrayItem("助手", () => EntryInvoke(EntryAssistantPage), bold: false));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = new Forms.ToolStripMenuItem("退出归序") { Padding = new Forms.Padding(4, 4, 4, 4) };
        exit.Click += (_, _) => EntryRequestExit();
        menu.Items.Add(exit);
        entryTrayIcon = EntryCreateTrayIcon(entryAccent, entryOnAccent);
        entryTray = new Forms.NotifyIcon
        {
            Text = "归序", Icon = entryTrayIcon, ContextMenuStrip = menu, Visible = false,
        };
        entryTray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) EntryInvoke(EntryHomePage); };
        EntryRefreshTray(regenerateIcon: false);
        EntryRefreshTargetControls();
    }

    Forms.ToolStripMenuItem EntryTrayItem(string text, Action activate, bool bold)
    {
        var item = new Forms.ToolStripMenuItem(text) { Padding = new Forms.Padding(4, 4, 4, 4) };
        if (bold)
        {
            entryTrayBoldFont = entryTrayMenu?.Font is { } font ? new Drawing.Font(font, Drawing.FontStyle.Bold) : null;
            if (entryTrayBoldFont != null) item.Font = entryTrayBoldFont;
        }
        item.Click += (_, _) => activate();
        return item;
    }

    void EntryRefreshTray(bool regenerateIcon)
    {
        if (entryTrayMenu != null)
        {
            var table = new EntryTrayColors(entryAccent, EntryMix(EntrySurfaceColor, entryAccent, 0.16), EntrySurfaceColor, EntryLineColor);
            entryTrayMenu.Renderer = new Forms.ToolStripProfessionalRenderer(table) { RoundedEdges = false };
            entryTrayMenu.BackColor = EntryDi(EntrySurfaceColor);
            entryTrayMenu.ForeColor = EntryDi(EntryInkColor);
            foreach (Forms.ToolStripItem item in entryTrayMenu.Items) item.ForeColor = EntryDi(EntryInkColor);
        }
        if (regenerateIcon && entryTray != null)
        {
            var old = entryTrayIcon;
            entryTrayIcon = EntryCreateTrayIcon(entryAccent, entryOnAccent);
            entryTray.Icon = entryTrayIcon;
            old?.Dispose();
        }
    }

    static Drawing.Color EntryDi(Color c) => Drawing.Color.FromArgb(c.R, c.G, c.B);

    // 托盘图标在代码中绘制，不依赖外部资源；强调色/前景对比变化时重建。
    static Drawing.Icon EntryCreateTrayIcon(Color accent, Color on)
    {
        int size = Math.Clamp(Forms.SystemInformation.SmallIconSize.Width, 16, 64);
        using var bitmap = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            float s = size, pad = s * 0.04f;
            using (var fill = new Drawing.SolidBrush(EntryDi(accent)))
                g.FillEllipse(fill, pad, pad, s - pad * 2, s - pad * 2);
            using (var pen = new Drawing.Pen(EntryDi(on), Math.Max(1.3f, s * 0.085f)))
            {
                float inset = s * 0.30f;
                g.DrawEllipse(pen, inset, inset, s - inset * 2, s - inset * 2);
            }
            using (var dot = new Drawing.SolidBrush(EntryDi(on)))
            {
                float d = s * 0.18f;
                g.FillEllipse(dot, (s - d) / 2, (s - d) / 2, d, d);
            }
        }
        IntPtr handle = bitmap.GetHicon();
        try
        {
            var icon = (Drawing.Icon)Drawing.Icon.FromHandle(handle).Clone();
            return icon;
        }
        finally { DestroyIcon(handle); }
    }

    sealed class EntryTrayColors : Forms.ProfessionalColorTable
    {
        readonly Drawing.Color accent, soft, surface, line;
        public EntryTrayColors(Color a, Color softTint, Color surfaceColor, Color lineColor)
        {
            accent = EntryDi(a); soft = EntryDi(softTint); surface = EntryDi(surfaceColor); line = EntryDi(lineColor);
            UseSystemColors = false;
        }
        public override Drawing.Color MenuBorder => line;
        public override Drawing.Color MenuItemBorder => accent;
        public override Drawing.Color MenuItemSelected => soft;
        public override Drawing.Color MenuItemSelectedGradientBegin => soft;
        public override Drawing.Color MenuItemSelectedGradientEnd => soft;
        public override Drawing.Color MenuItemPressedGradientBegin => soft;
        public override Drawing.Color MenuItemPressedGradientEnd => soft;
        public override Drawing.Color ToolStripDropDownBackground => surface;
        public override Drawing.Color ImageMarginGradientBegin => surface;
        public override Drawing.Color ImageMarginGradientMiddle => surface;
        public override Drawing.Color ImageMarginGradientEnd => surface;
        public override Drawing.Color SeparatorDark => line;
        public override Drawing.Color SeparatorLight => surface;
    }
}

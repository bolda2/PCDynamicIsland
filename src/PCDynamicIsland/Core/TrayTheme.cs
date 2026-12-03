using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PCDynamicIsland.Core;

/// <summary>
/// Paints the tray menu in the Settings theme: rounded panel (Windows 11 corners and shadow), roomy rows with a rounded hover,
/// a Fluent icon per item, rounded check boxes in the accent colour, slim separators and chevrons, Exit in the theme's warning colour.
/// Items carry their icon glyph in <see cref="ToolStripItem.Tag"/>.
/// </summary>
public static class TrayTheme
{
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Apply(ToolStrip menu, UiPalette p)
    {
        menu.Renderer = new Renderer(p);
        menu.BackColor = Col(p.MenuBg);
        menu.ForeColor = Col(p.Text);
        menu.Padding = new Padding(6, 6, 6, 6);
        if (menu is ToolStripDropDownMenu dmm) dmm.ShowImageMargin = true;
        menu.ImageScalingSize = new Size(18, 18);
        menu.Font = new Font("Segoe UI Variable Text", 10f, FontStyle.Regular, GraphicsUnit.Point);
        foreach (ToolStripItem it in menu.Items) Style(it, p);
        if (menu is ToolStripDropDown dd) Hook(dd);
    }

    private static void Style(ToolStripItem it, UiPalette p)
    {
        it.ForeColor = it.Name == "exit" ? Col(p.Danger) : Col(p.Text);
        if (it is ToolStripSeparator) return;
        it.Padding = new Padding(2, 5, 2, 5);
        it.AutoSize = true;
        if (it.Tag is string glyph && glyph.Length > 0) it.Image = Glyph(glyph, it.Name == "exit" ? p.Danger : p.Muted);
        if (it is ToolStripMenuItem mi)
        {
            mi.DropDown.BackColor = Col(p.MenuBg);
            if (mi.DropDown is ToolStripDropDownMenu dm) { dm.ShowImageMargin = true; dm.Padding = new Padding(6); }
            mi.DropDown.Renderer = new Renderer(p);
            mi.DropDown.Font = new Font("Segoe UI Variable Text", 10f);
            Hook(mi.DropDown);
            foreach (ToolStripItem c in mi.DropDownItems) Style(c, p);
            mi.DropDownOpening -= Restyle; mi.DropDownOpening += Restyle;
            void Restyle(object? s, EventArgs e) { foreach (ToolStripItem c in mi.DropDownItems) Style(c, p); }
        }
    }

    private static void Hook(ToolStripDropDown dd)
    {
        dd.Opened -= Round; dd.Opened += Round;
    }

    /// <summary>Windows 11 rounded corners (and its soft shadow) on the menu and its submenus.</summary>
    private static void Round(object? sender, EventArgs e)
    {
        if (sender is not ToolStripDropDown dd) return;
        try { int round = 2; DwmSetWindowAttribute(dd.Handle, 33, ref round, 4); } catch { }
    }

    private static Color Col(uint argb) => Color.FromArgb(unchecked((int)argb));

    private static readonly System.Collections.Generic.Dictionary<(string, uint), Image> Glyphs = new();

    /// <summary>A Segoe Fluent icon as a small bitmap in the given colour (cached).</summary>
    public static Image Glyph(string glyph, uint argb)
    {
        if (Glyphs.TryGetValue((glyph, argb), out var img)) return img;
        var bmp = new Bitmap(36, 36);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var f = new Font("Segoe Fluent Icons", 19f, GraphicsUnit.Pixel);
            using var br = new SolidBrush(Col(argb));
            var sz = g.MeasureString(glyph, f, PointF.Empty, StringFormat.GenericTypographic);
            g.DrawString(glyph, f, br, (36 - sz.Width) / 2, (36 - sz.Height) / 2, StringFormat.GenericTypographic);
        }
        Glyphs[(glyph, argb)] = bmp;
        return bmp;
    }

    private static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var path = new GraphicsPath(); float d = rad * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private sealed class Renderer : ToolStripProfessionalRenderer
    {
        private readonly UiPalette _p;
        public Renderer(UiPalette p) : base(new Colors(p)) { _p = p; RoundedEdges = true; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Col(_p.MenuBg));
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using var pen = new Pen(Col(_p.MenuBorder));
            e.Graphics.DrawRectangle(pen, r);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using var path = RoundRect(r, 7);
            bool chk = e.Item is ToolStripMenuItem { Checked: true };
            uint c = _p.Name == "Sand" && chk ? _p.NavSelected : _p.MenuHover;
            using var b = new SolidBrush(Col(c));
            e.Graphics.FillPath(b, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Col(_p.Faint) : e.Item.Name == "exit" ? Col(_p.Danger) : Col(_p.Text);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Col(_p.Divider));
            e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ArrowRectangle; float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using var pen = new Pen(Col(_p.Muted), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            e.Graphics.DrawLines(pen, new[] { new PointF(cx - 2, cy - 4), new PointF(cx + 2, cy), new PointF(cx - 2, cy + 4) });
        }

        /// <summary>A rounded check box: filled with the accent and a white tick when on, an outline when off.</summary>
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle; float s = Math.Min(r.Width, r.Height) - 1;
            var box = new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s);
            using var path = RoundRect(box, 4);
            if (_p.Accent2 != 0)
            {
                using var lg = new LinearGradientBrush(box, Col(_p.Accent), Col(_p.Accent2), 0f);
                g.FillPath(lg, path);
            }
            else { using var b = new SolidBrush(Col(_p.Accent)); g.FillPath(b, path); }
            using var pen = new Pen(Col(_p.OnAccent == 0xFF2A1A12 ? 0xFFFFFFFF : _p.OnAccent), 1.9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(box.X + s * 0.24f, box.Y + s * 0.52f), new PointF(box.X + s * 0.43f, box.Y + s * 0.70f), new PointF(box.X + s * 0.76f, box.Y + s * 0.32f) });
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            // unchecked check items get an empty rounded box instead of their icon, so on / off reads at a glance
            if (e.Item is ToolStripMenuItem { CheckOnClick: true, Checked: false })
            {
                var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = e.ImageRectangle; float s = Math.Min(r.Width, r.Height) - 1;
                var box = new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s);
                using var path = RoundRect(box, 4);
                using var pen = new Pen(Col(_p.Faint), 1.4f);
                g.DrawPath(pen, path);
                return;
            }
            base.OnRenderItemImage(e);
        }
    }

    private sealed class Colors : ProfessionalColorTable
    {
        private readonly UiPalette _p;
        public Colors(UiPalette p) { _p = p; UseSystemColors = false; }
        public override Color MenuBorder => Col(_p.MenuBorder);
        public override Color ToolStripDropDownBackground => Col(_p.MenuBg);
        public override Color ImageMarginGradientBegin => Col(_p.MenuBg);
        public override Color ImageMarginGradientMiddle => Col(_p.MenuBg);
        public override Color ImageMarginGradientEnd => Col(_p.MenuBg);
        public override Color MenuItemSelected => Col(_p.MenuHover);
        public override Color MenuItemBorder => Color.Transparent;
        public override Color SeparatorDark => Col(_p.Divider);
        public override Color SeparatorLight => Col(_p.Divider);
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SHDVRInstaller
{
    /// <summary>Deathwing palette: near-black green steel, bone, gold trim, Dark Angels green.</summary>
    static class Palette
    {
        public static readonly Color Back = Hex(0x0D110F);
        public static readonly Color Card = Hex(0x151B17);
        public static readonly Color CardEdge = Hex(0x2D3A31);
        public static readonly Color Well = Hex(0x0A0D0B);
        public static readonly Color Bone = Hex(0xE4D9BE);
        public static readonly Color BoneDim = Hex(0xA9A28D);
        public static readonly Color Muted = Hex(0x646A61);
        public static readonly Color Gold = Hex(0xC9A24B);
        public static readonly Color GoldBright = Hex(0xEBCB72);
        public static readonly Color GoldDeep = Hex(0x7A5B20);
        public static readonly Color Green = Hex(0x2F7A45);
        public static readonly Color GreenHot = Hex(0x3B8F54);
        public static readonly Color GreenDeep = Hex(0x183F25);
        public static readonly Color Good = Hex(0x86C273);
        public static readonly Color Bad = Hex(0xD7604F);
        public static readonly Color Button = Hex(0x222D26);
        public static readonly Color ButtonHot = Hex(0x2C3B32);
        public static readonly Color ButtonEdge = Hex(0x4A5E50);

        static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    }

    static class Ui
    {
        /// <summary>Screen DPI / 96. Control.DeviceDpi reports 96 for a system-DPI-aware .NET Framework app, so ask the screen.</summary>
        public static readonly float Scale = Measure();

        static float Measure()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; } catch { return 1f; }
        }
    }

    static class Fonts
    {
        static FontFamily serif;

        /// <summary>Palatino Linotype ships with Windows; the fallbacks only matter on stripped-down installs.</summary>
        public static FontFamily Serif
        {
            get
            {
                if (serif != null) return serif;
                foreach (var name in new[] { "Palatino Linotype", "Georgia", "Times New Roman" })
                    try { return serif = new FontFamily(name); } catch (ArgumentException) { }
                return serif = FontFamily.GenericSerif;
            }
        }

        public static Font Heading(float size) => new Font(Serif, size, FontStyle.Bold);
    }

    static class Native
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

        /// <summary>Dark title bar (Windows 10 2004+ uses attribute 20, older builds 19).</summary>
        public static void DarkTitleBar(IntPtr hwnd)
        {
            int on = 1;
            try { if (DwmSetWindowAttribute(hwnd, 20, ref on, 4) != 0) DwmSetWindowAttribute(hwnd, 19, ref on, 4); } catch { }
        }

        /// <summary>Dark scroll bars and tree glyphs.</summary>
        public static void DarkControl(Control c)
        {
            void apply() { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }
            if (c.IsHandleCreated) apply(); else c.HandleCreated += (s, e) => apply();
        }
    }

    /// <summary>The installer's emblem: a downward sword with spread feathered wings, gold on bone.</summary>
    static class Art
    {
        static PointF P(RectangleF b, float x, float y) => new PointF(b.X + x * b.Width / 100f, b.Y + y * b.Height / 100f);

        static GraphicsPath Poly(RectangleF b, params float[] xy)
        {
            var pts = new PointF[xy.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = P(b, xy[2 * i], xy[2 * i + 1]);
            var path = new GraphicsPath();
            path.AddPolygon(pts);
            return path;
        }

        public static void DrawEmblem(Graphics g, RectangleF b, bool outline = true)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Math.Max(1f, b.Width / 90f);
            using (var gold = new LinearGradientBrush(P(b, 0, 10), P(b, 0, 70), Palette.GoldBright, Palette.GoldDeep))
            using (var goldHi = new LinearGradientBrush(P(b, 0, 10), P(b, 0, 60), Color.FromArgb(255, 247, 222, 150), Palette.Gold))
            using (var bone = new LinearGradientBrush(P(b, 44, 0), P(b, 56, 0), Color.FromArgb(255, 246, 240, 224), Color.FromArgb(255, 150, 143, 124)))
            using (var edge = new Pen(Color.FromArgb(235, 28, 20, 8), w) { LineJoin = LineJoin.Miter })
            {
                // Wings: five feathers a side, drawn bottom-up so the upper ones overlap.
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 4; i >= 0; i--)
                    {
                        float baseY = 30 + i * 6.2f, tipX = 4 + i * 6.5f, tipY = 14 + i * 9.5f;
                        float x0 = 50 + side * 6, xt = 50 + side * (50 - tipX), xb = 50 + side * (50 - tipX - 7);
                        using (var f = Poly(b, x0, baseY - 2, xt, tipY, xb, tipY + 6.5f, x0, baseY + 6))
                        {
                            g.FillPath(i == 0 ? goldHi : gold, f);
                            if (outline) g.DrawPath(edge, f);
                        }
                    }
                // Blade, guard, grip, pommel.
                using (var blade = Poly(b, 45.5f, 28, 54.5f, 28, 54.5f, 80, 50, 96, 45.5f, 80))
                {
                    g.FillPath(bone, blade);
                    if (outline) g.DrawPath(edge, blade);
                }
                using (var fuller = new Pen(Color.FromArgb(150, 90, 84, 70), w * 0.9f))
                    g.DrawLine(fuller, P(b, 50, 31), P(b, 50, 82));
                using (var guard = Poly(b, 28, 26.5f, 34, 23, 66, 23, 72, 26.5f, 66, 30, 34, 30))
                {
                    g.FillPath(goldHi, guard);
                    if (outline) g.DrawPath(edge, guard);
                }
                using (var grip = Poly(b, 47.6f, 10, 52.4f, 10, 52.4f, 23, 47.6f, 23))
                {
                    g.FillPath(Brushes.Black, grip);
                    using (var wrap = new SolidBrush(Color.FromArgb(255, 70, 40, 25))) g.FillPath(wrap, grip);
                    if (outline) g.DrawPath(edge, grip);
                }
                using (var pommel = Poly(b, 50, 2, 54.5f, 6.5f, 50, 11, 45.5f, 6.5f))
                {
                    g.FillPath(goldHi, pommel);
                    if (outline) g.DrawPath(edge, pommel);
                }
            }
        }

        /// <summary>Writes a multi-size .ico (PNG entries) of the emblem on a dark tile.</summary>
        public static void SaveIcon(string path)
        {
            var sizes = new[] { 256, 128, 64, 48, 32, 24, 16 };
            var images = new List<byte[]>();
            foreach (int s in sizes)
                using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        float r = s * 0.18f;
                        using (var tile = Rounded(new RectangleF(0.5f, 0.5f, s - 1, s - 1), r))
                        using (var fill = new LinearGradientBrush(new PointF(0, 0), new PointF(0, s), Color.FromArgb(255, 30, 58, 38), Color.FromArgb(255, 10, 16, 12)))
                        using (var rim = new Pen(Palette.Gold, Math.Max(1f, s / 40f)))
                        {
                            g.FillPath(fill, tile);
                            g.DrawPath(rim, tile);
                        }
                        float pad = s * (s <= 24 ? 0.04f : 0.1f);
                        DrawEmblem(g, new RectangleF(pad, pad, s - 2 * pad, s - 2 * pad), outline: s >= 32);
                    }
                    using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); images.Add(ms.ToArray()); }
                }
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) w.Write(img);
            }
        }

        public static GraphicsPath Rounded(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Rectangle with cut corners, the shape used for buttons.</summary>
        public static GraphicsPath Chamfer(RectangleF r, float c)
        {
            var p = new GraphicsPath();
            p.AddPolygon(new[]
            {
                new PointF(r.X + c, r.Y), new PointF(r.Right - c, r.Y), new PointF(r.Right, r.Y + c), new PointF(r.Right, r.Bottom - c),
                new PointF(r.Right - c, r.Bottom), new PointF(r.X + c, r.Bottom), new PointF(r.X, r.Bottom - c), new PointF(r.X, r.Y + c),
            });
            return p;
        }

        /// <summary>A small filled triangle centred on c: pointing down when open, right when closed.</summary>
        public static void Chevron(Graphics g, PointF c, float s, bool open, Color color)
        {
            var mode = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float a = 4.5f * s, b = 2.5f * s;
            var pts = open
                ? new[] { new PointF(c.X - a, c.Y - b), new PointF(c.X + a, c.Y - b), new PointF(c.X, c.Y + b + 0.5f * s) }
                : new[] { new PointF(c.X - b, c.Y - a), new PointF(c.X + b + 0.5f * s, c.Y), new PointF(c.X - b, c.Y + a) };
            using (var br = new SolidBrush(color)) g.FillPolygon(br, pts);
            g.SmoothingMode = mode;
        }

        /// <summary>Checkbox glyph shared by the checkboxes and the texture tree.</summary>
        public static void DrawCheck(Graphics g, RectangleF b, bool on, bool enabled, bool hot)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = b.Width / 16f;
            using (var box = Chamfer(new RectangleF(b.X + 0.5f, b.Y + 0.5f, b.Width - 1, b.Height - 1), 2.5f * s))
            {
                using (var fill = new SolidBrush(!enabled ? Palette.Card : on ? Palette.Green : Palette.Well)) g.FillPath(fill, box);
                using (var edge = new Pen(!enabled ? Palette.CardEdge : hot ? Palette.GoldBright : Palette.Gold, Math.Max(1f, 1.2f * s))) g.DrawPath(edge, box);
            }
            if (!on) return;
            using (var tick = new Pen(enabled ? Palette.Bone : Palette.Muted, Math.Max(1.5f, 2.2f * s)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(tick, new[] { new PointF(b.X + 3.6f * s, b.Y + 8.3f * s), new PointF(b.X + 6.6f * s, b.Y + 11.3f * s), new PointF(b.X + 12.4f * s, b.Y + 4.8f * s) });
        }

        static Bitmap grain;

        /// <summary>A small tile of faint noise that gives flat panels a brushed-metal grain.</summary>
        public static Bitmap Grain
        {
            get
            {
                if (grain != null) return grain;
                var rnd = new Random(7);
                grain = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
                for (int y = 0; y < 96; y++)
                    for (int x = 0; x < 96; x++)
                    {
                        int v = rnd.Next(256);
                        grain.SetPixel(x, y, v > 128 ? Color.FromArgb(v > 240 ? 10 : 5, 255, 255, 255) : Color.FromArgb(v < 16 ? 14 : 6, 0, 0, 0));
                    }
                return grain;
            }
        }
    }

    /// <summary>Header art: emblem, title and a gold rule.</summary>
    sealed class Banner : Control
    {
        public string Subtitle = "";
        /// <summary>Painted backdrop behind the title, anchored right (the subject sits on the right, the title on the left).</summary>
        public Image Background = null;
        /// <summary>The game's own splash (its logo included): shown instead of our title.</summary>
        public Image Splash = null;

        public Banner()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 118;
            Dock = DockStyle.Top;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            var r = ClientRectangle;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (var bg = new LinearGradientBrush(r, Color.FromArgb(255, 22, 30, 25), Palette.Back, LinearGradientMode.Vertical)) g.FillRectangle(bg, r);
            if (Splash != null) { PaintSplash(g, r, s); PaintRule(g, r, s); return; }
            if (Background != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                DrawCover(g, Background, r, 1f);
                float fadeW = r.Width * 0.62f;
                using (var fade = new LinearGradientBrush(new PointF(-1, 0), new PointF(fadeW, 0), Color.FromArgb(235, Palette.Back), Color.FromArgb(0, Palette.Back)))
                    g.FillRectangle(fade, 0, 0, fadeW, r.Height);
            }
            else PaintPlain(g, r, s);
            PaintTitle(g, s, Background != null);
            PaintRule(g, r, s);
        }

        void PaintPlain(Graphics g, Rectangle r, float s)
        {
            var glowRect = new RectangleF(-60 * s, -70 * s, 300 * s, Height + 140 * s);
            using (var glowPath = new GraphicsPath())
            {
                glowPath.AddEllipse(glowRect);
                using (var glow = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(110, 47, 122, 69), SurroundColors = new[] { Color.FromArgb(0, 47, 122, 69) } })
                    g.FillEllipse(glow, glowRect);
            }
            using (var tex = new TextureBrush(Art.Grain)) g.FillRectangle(tex, r);

            // Faint oversized emblem as a watermark on the right.
            var mark = new RectangleF(r.Width - 210 * s, -30 * s, 240 * s, 240 * s);
            var state = g.Save();
            using (var ia = new ImageAttributes())
            {
                var cm = new ColorMatrix { Matrix33 = 0.06f };
                ia.SetColorMatrix(cm);
                using (var bmp = new Bitmap(Math.Max(1, (int)mark.Width), Math.Max(1, (int)mark.Height)))
                {
                    using (var bg2 = Graphics.FromImage(bmp)) Art.DrawEmblem(bg2, new RectangleF(0, 0, bmp.Width, bmp.Height), false);
                    g.DrawImage(bmp, Rectangle.Round(mark), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
                }
            }
            g.Restore(state);
        }

        void PaintTitle(Graphics g, float s, bool shadow)
        {
            float em = 92 * s;
            Art.DrawEmblem(g, new RectangleF(22 * s, (Height - em) / 2f - 2 * s, em, em));

            float x = 22 * s + em + 18 * s;
            float sh = shadow ? 1.6f * s : 0;
            using (var small = new Font(Fonts.Serif, 11f, FontStyle.Bold))
            using (var big = new Font(Fonts.Serif, 25f, FontStyle.Bold))
            using (var sub = new Font("Segoe UI", 9f))
            using (var dark = new SolidBrush(Color.FromArgb(190, 0, 0, 0)))
            {
                if (shadow) DrawTracked(g, "SPACE HULK", small, dark, x + 2 * s + sh, 20 * s + sh, 4.5f * s);
                DrawTracked(g, "SPACE HULK", small, Palette.BoneDim, x + 2 * s, 20 * s, 4.5f * s);
                var bigSize = g.MeasureString("DEATHWING", big);
                if (shadow)
                {
                    float e = DrawTracked(g, "DEATHWING", big, dark, x + sh, 34 * s + sh, 2.5f * s);
                    DrawTracked(g, "VR", big, dark, e + 10 * s, 34 * s + sh, 2.5f * s);
                }
                using (var gold = new LinearGradientBrush(new RectangleF(x, 34 * s, 10, bigSize.Height), Palette.GoldBright, Palette.GoldDeep, LinearGradientMode.Vertical))
                {
                    float end = DrawTracked(g, "DEATHWING", big, gold, x, 34 * s, 2.5f * s);
                    using (var green = new LinearGradientBrush(new RectangleF(0, 34 * s, 10, bigSize.Height), Palette.GreenHot, Palette.Green, LinearGradientMode.Vertical))
                        DrawTracked(g, "VR", big, green, end + 10 * s, 34 * s, 2.5f * s);
                }
                if (shadow) TextRenderer.DrawText(g, Subtitle, sub, new Point((int)(x + 2 * s + sh), (int)(82 * s + sh)), Color.Black, TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, Subtitle, sub, new Point((int)(x + 2 * s), (int)(82 * s)), Palette.BoneDim, TextFormatFlags.NoPadding);
            }
        }

        /// <summary>The splash centred at full height over a blurred, darkened copy of itself; emblem left, "VR" right.</summary>
        void PaintSplash(Graphics g, Rectangle r, float s)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            using (var tiny = new Bitmap(Splash, new Size(Math.Max(1, Splash.Width / 24), Math.Max(1, Splash.Height / 24))))
                DrawCover(g, tiny, r, 0.5f);
            using (var dark = new SolidBrush(Color.FromArgb(165, Palette.Back))) g.FillRectangle(dark, r);

            float h = r.Height - 4 * s, w = Splash.Width * h / Splash.Height;
            var dest = new RectangleF((r.Width - w) / 2f, 0, w, h);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(Splash, dest);
            float feather = 48 * s;
            using (var l = new LinearGradientBrush(new PointF(dest.X - 1, 0), new PointF(dest.X + feather, 0), Color.FromArgb(255, 14, 19, 16), Color.FromArgb(0, 14, 19, 16)))
                g.FillRectangle(l, dest.X, 0, feather, h);
            using (var rr = new LinearGradientBrush(new PointF(dest.Right - feather, 0), new PointF(dest.Right + 1, 0), Color.FromArgb(0, 14, 19, 16), Color.FromArgb(255, 14, 19, 16)))
                g.FillRectangle(rr, dest.Right - feather, 0, feather, h);

            float em = 92 * s;
            Art.DrawEmblem(g, new RectangleF(22 * s, (Height - em) / 2f - 2 * s, em, em));
            using (var big = new Font(Fonts.Serif, 30f, FontStyle.Bold))
            using (var small = new Font(Fonts.Serif, 10f, FontStyle.Bold))
            using (var green = new LinearGradientBrush(new RectangleF(0, 26 * s, 10, 50 * s), Palette.GreenHot, Palette.Green, LinearGradientMode.Vertical))
            {
                DrawTracked(g, "VR", big, green, dest.Right + 10 * s, 26 * s, 3f * s);
                DrawTracked(g, "LAUNCHER", small, Palette.BoneDim, dest.Right + 13 * s, 76 * s, 3f * s);
            }
        }

        /// <summary>Scales img to cover r, anchored at fraction anchorX horizontally (1 = right edge), centred vertically.</summary>
        static void DrawCover(Graphics g, Image img, Rectangle r, float anchorX)
        {
            float scale = Math.Max(r.Width / (float)img.Width, r.Height / (float)img.Height);
            float w = img.Width * scale, h = img.Height * scale;
            g.DrawImage(img, new RectangleF(r.X + (r.Width - w) * anchorX, r.Y + (r.Height - h) / 2f, w, h));
        }

        static void PaintRule(Graphics g, Rectangle r, float s)
        {
            using (var rule = new LinearGradientBrush(new PointF(0, 0), new PointF(r.Width, 0), Palette.Gold, Color.FromArgb(40, Palette.Gold)))
                g.FillRectangle(rule, 0, r.Height - 3 * s, r.Width, 1.5f * s);
            using (var shade = new SolidBrush(Color.FromArgb(160, 0, 0, 0))) g.FillRectangle(shade, 0, r.Height - 1.5f * s, r.Width, 1.5f * s);
        }

        static float DrawTracked(Graphics g, string text, Font f, Color c, float x, float y, float tracking)
        {
            using (var b = new SolidBrush(c)) return DrawTracked(g, text, f, b, x, y, tracking);
        }

        static float DrawTracked(Graphics g, string text, Font f, Brush b, float x, float y, float tracking)
        {
            var fmt = StringFormat.GenericTypographic;
            foreach (char ch in text)
            {
                string t = ch.ToString();
                g.DrawString(t, f, b, x, y, fmt);
                x += (ch == ' ' ? g.MeasureString("n", f, 1000, fmt).Width : g.MeasureString(t, f, 1000, fmt).Width) + tracking;
            }
            return x - tracking;
        }
    }

    /// <summary>
    /// A panel with a gold title, a thin frame and corner brackets. Collapsible: clicking the title row hides the Details
    /// controls (the card keeps its title, rule and whatever is not listed there).
    /// </summary>
    sealed class Card : Panel
    {
        public readonly string Title;
        public bool Collapsible;
        public readonly List<Control> Details = new List<Control>();
        public event Action CollapsedChanged;
        bool collapsed, hotHeader;

        public Card(string title)
        {
            Title = title;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.Card;
            ForeColor = Palette.Bone;
            Padding = new Padding(12, 32, 12, 10);
            Margin = new Padding(0, 0, 0, 10);
            Dock = DockStyle.Fill;
        }

        public bool Collapsed
        {
            get => collapsed;
            set
            {
                if (value == collapsed) return;
                collapsed = value;
                foreach (var c in Details) c.Visible = !value;
                Invalidate();
                CollapsedChanged?.Invoke();
            }
        }

        bool InHeader(Point pt) => Collapsible && pt.Y < DisplayRectangle.Top;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hot = InHeader(e.Location);
            if (hot != hotHeader) { hotHeader = hot; Cursor = hot ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hotHeader) { hotHeader = false; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && InHeader(e.Location)) Collapsed = !Collapsed;
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.None;
            using (var edge = new Pen(Palette.CardEdge)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);

            float L = 12 * s, t = Math.Max(1.5f, 1.5f * s);
            using (var gold = new Pen(Palette.Gold, t))
            {
                float o = t / 2;
                g.DrawLines(gold, new[] { new PointF(o, L), new PointF(o, o), new PointF(L, o) });
                g.DrawLines(gold, new[] { new PointF(Width - L, o), new PointF(Width - o, o), new PointF(Width - o, L) });
                g.DrawLines(gold, new[] { new PointF(o, Height - L), new PointF(o, Height - o), new PointF(L, Height - o) });
                g.DrawLines(gold, new[] { new PointF(Width - L, Height - o), new PointF(Width - o, Height - o), new PointF(Width - o, Height - L) });
            }

            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var f = Fonts.Heading(11f))
            {
                var size = g.MeasureString(Title, f);
                g.DrawString(Title, f, new SolidBrush(Palette.GoldBright), 12 * s, 6 * s);
                float y = 6 * s + size.Height + 1 * s;
                using (var rule = new LinearGradientBrush(new PointF(12 * s, 0), new PointF(12 * s + size.Width + 80 * s, 0), Color.FromArgb(200, Palette.Gold), Color.FromArgb(0, Palette.Gold)))
                    g.FillRectangle(rule, 12 * s, y, size.Width + 80 * s, Math.Max(1f, s));
                if (Collapsible)
                    Art.Chevron(g, new PointF(Width - 20 * s, 6 * s + size.Height / 2), s, !collapsed, hotHeader ? Palette.GoldBright : Palette.Gold);
            }
        }
    }

    /// <summary>A chevron and a caption ("Log", "Game folder") that shows or hides the controls it owns.</summary>
    sealed class Expander : Control
    {
        public readonly List<Control> Content = new List<Control>();
        public event Action ExpandedChanged;
        bool expanded, hot;

        public Expander(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            ForeColor = Palette.BoneDim;
            Cursor = Cursors.Hand;
        }

        public bool Expanded
        {
            get => expanded;
            set
            {
                if (value == expanded) return;
                expanded = value;
                foreach (var c in Content) c.Visible = value;
                Invalidate();
                ExpandedChanged?.Invoke();
            }
        }

        protected override void OnClick(EventArgs e) { Expanded = !Expanded; base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            var t = TextRenderer.MeasureText(Text, Font);
            return new Size((int)(16 * s) + t.Width, Math.Max((int)(18 * s), t.Height) + 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(Parent?.BackColor ?? Palette.Back);
            Art.Chevron(g, new PointF(5 * s, Height / 2f), s, expanded, hot ? Palette.GoldBright : Palette.Gold);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(16 * s), 0, Width, Height), hot ? Palette.GoldBright : ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>Descriptions on hover: the card's colours, a gold edge, wrapped to a readable width.</summary>
    sealed class ThemedTip : ToolTip
    {
        readonly Font font = new Font("Segoe UI", 9f);

        public ThemedTip()
        {
            OwnerDraw = true;
            ShowAlways = true; // also while another window is in front
            InitialDelay = 350;
            ReshowDelay = 100;
            AutoPopDelay = 30000;
            Popup += (s, e) => e.ToolTipSize = Measure(GetToolTip(e.AssociatedControl));
            Draw += (s, e) =>
            {
                float sc = Ui.Scale;
                e.Graphics.Clear(Palette.Card);
                using (var edge = new Pen(Palette.Gold)) e.Graphics.DrawRectangle(edge, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                var r = Rectangle.Inflate(e.Bounds, -(int)(10 * sc), -(int)(7 * sc));
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, font, r, Palette.Bone, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
            };
        }

        Size Measure(string text)
        {
            float sc = Ui.Scale;
            var t = TextRenderer.MeasureText(text ?? "", font, new Size((int)(360 * sc), 0), TextFormatFlags.WordBreak);
            return new Size(t.Width + (int)(20 * sc) + 2, t.Height + (int)(14 * sc) + 2);
        }
    }

    /// <summary>One line of text that ends in "..." when it doesn't fit, instead of wrapping or pushing its neighbours.</summary>
    sealed class LineLabel : Label
    {
        public LineLabel()
        {
            AutoSize = false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

        public override Size GetPreferredSize(Size proposed) => new Size(0, TextRenderer.MeasureText("Ag", Font).Height);

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? Palette.Card);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Flags | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Dark inset frame for text boxes, the tree and the log.</summary>
    sealed class Well : Panel
    {
        public Well(Control inner, Padding pad)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.Well;
            Padding = pad;
            inner.BackColor = Palette.Well;
            inner.Dock = DockStyle.Fill;
            Controls.Add(inner);
            inner.GotFocus += (s, e) => Invalidate();
            inner.LostFocus += (s, e) => Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            bool focus = Controls.Count > 0 && Controls[0].Focused;
            using (var edge = new Pen(focus ? Palette.Gold : Palette.CardEdge)) e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        }
    }

    class ThemedButton : Button
    {
        public bool Primary;
        protected bool Hot, Down;

        public ThemedButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            ForeColor = Palette.Bone;
            BackColor = Palette.Button;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI Semibold", 9f);
        }

        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(Parent?.BackColor ?? Palette.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color top, bottom, edge, text;
            if (!Enabled) { top = bottom = Color.FromArgb(255, 25, 31, 27); edge = Palette.CardEdge; text = Palette.Muted; }
            else if (Primary)
            {
                top = Down ? Palette.GreenDeep : Hot ? Palette.GreenHot : Palette.Green;
                bottom = Palette.GreenDeep;
                edge = Hot ? Palette.GoldBright : Palette.Gold;
                text = Palette.GoldBright;
            }
            else
            {
                top = Down ? Color.FromArgb(255, 24, 32, 27) : Hot ? Palette.ButtonHot : Palette.Button;
                bottom = Color.FromArgb(255, 21, 28, 24);
                edge = Hot ? Palette.Gold : Palette.ButtonEdge;
                text = Hot ? Palette.GoldBright : Palette.Bone;
            }
            using (var path = Art.Chamfer(r, (Primary ? 7 : 4) * s))
            {
                using (var fill = new LinearGradientBrush(r, top, bottom, LinearGradientMode.Vertical)) g.FillPath(fill, path);
                using (var pen = new Pen(edge, Primary ? 1.5f * s : 1f)) g.DrawPath(pen, path);
            }
            if (Primary && Enabled)
                using (var inner = Art.Chamfer(RectangleF.Inflate(r, -4 * s, -4 * s), 5 * s))
                using (var pen = new Pen(Color.FromArgb(70, Palette.GoldBright), 1f))
                    g.DrawPath(pen, inner);
            DrawContent(g, text, s);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Color.FromArgb(150, Palette.GoldBright)) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, 3 * s, 3 * s, Width - 7 * s, Height - 7 * s);
        }

        protected virtual void DrawContent(Graphics g, Color text, float s)
        {
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>A button that opens a themed list of choices.</summary>
    sealed class ThemedDropDown : ThemedButton
    {
        public string[] Items = new string[0];
        public int SelectedIndex = -1;
        public string Custom; // shown when the current value is none of the items
        public event Action<int> Picked;

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new MenuColors()), ShowImageMargin = false, Font = Font };
            for (int i = 0; i < Items.Length; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(Items[i]) { ForeColor = i == SelectedIndex ? Palette.GoldBright : Palette.Bone };
                item.Click += (s, ev) => Picked?.Invoke(index);
                menu.Items.Add(item);
            }
            menu.MinimumSize = new Size(Width, 0);
            menu.Closed += (s, ev) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, new Point(0, Height));
        }

        protected override void DrawContent(Graphics g, Color text, float s)
        {
            string label = SelectedIndex >= 0 && SelectedIndex < Items.Length ? Items[SelectedIndex] : Custom ?? "";
            var r = new Rectangle((int)(10 * s), 0, Width - (int)(30 * s), Height);
            TextRenderer.DrawText(g, label, Font, r, text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            float cx = Width - 15 * s, cy = Height / 2f;
            using (var b = new SolidBrush(Enabled ? Palette.Gold : Palette.Muted))
                g.FillPolygon(b, new[] { new PointF(cx - 4.5f * s, cy - 2 * s), new PointF(cx + 4.5f * s, cy - 2 * s), new PointF(cx, cy + 3 * s) });
        }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            int w = 0;
            foreach (var it in Items) w = Math.Max(w, TextRenderer.MeasureText(it, Font).Width);
            return new Size(Math.Max(MinimumSize.Width, w + (int)(44 * s)), Math.Max(MinimumSize.Height, (int)(30 * s)));
        }

    }

    sealed class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Palette.Card;
        public override Color MenuBorder => Palette.Gold;
        public override Color MenuItemBorder => Palette.Gold;
        public override Color MenuItemSelected => Palette.ButtonHot;
        public override Color MenuItemSelectedGradientBegin => Palette.ButtonHot;
        public override Color MenuItemSelectedGradientEnd => Palette.ButtonHot;
        public override Color ImageMarginGradientBegin => Palette.Card;
        public override Color ImageMarginGradientMiddle => Palette.Card;
        public override Color ImageMarginGradientEnd => Palette.Card;
    }

    /// <summary>A button with a drop arrow that opens a control (the texture pack list) in a themed popup.</summary>
    sealed class PopupButton : ThemedButton
    {
        readonly ToolStripDropDown drop;
        readonly ToolStripControlHost host;

        public PopupButton(Control content)
        {
            host = new ToolStripControlHost(content) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            drop = new ToolStripDropDown { Padding = new Padding(1), Renderer = new ToolStripProfessionalRenderer(new MenuColors()), BackColor = Palette.Card };
            drop.Items.Add(host);
        }

        /// <summary>Size of the popup's content, set before it opens.</summary>
        public Size ContentSize { get => host.Size; set => host.Size = value; }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (drop.Visible) { drop.Close(); return; }
            drop.Show(this, new Point(0, Height));
        }

        protected override void DrawContent(Graphics g, Color text, float s)
        {
            var r = new Rectangle((int)(10 * s), 0, Width - (int)(30 * s), Height);
            TextRenderer.DrawText(g, Text, Font, r, text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            float cx = Width - 15 * s, cy = Height / 2f;
            using (var b = new SolidBrush(Enabled ? Palette.Gold : Palette.Muted))
                g.FillPolygon(b, new[] { new PointF(cx - 4.5f * s, cy - 2 * s), new PointF(cx + 4.5f * s, cy - 2 * s), new PointF(cx, cy + 3 * s) });
        }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            return new Size(TextRenderer.MeasureText(Text, Font).Width + (int)(44 * s), Math.Max(MinimumSize.Height, (int)(30 * s)));
        }
    }

    sealed class ThemedCheckBox : CheckBox
    {
        bool hot;

        public ThemedCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ForeColor = Palette.Bone;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            var t = TextRenderer.MeasureText(Text, Font);
            if (Text.Length == 0) return new Size((int)(16 * s) + 2, Math.Max((int)(18 * s), t.Height) + 2); // the box alone
            return new Size((int)(16 * s + 7 * s) + t.Width, Math.Max((int)(18 * s), t.Height) + 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(Parent?.BackColor ?? Palette.Card);
            float box = 16 * s;
            Art.DrawCheck(g, new RectangleF(0, (Height - box) / 2f, box, box), Checked, Enabled, hot);
            TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(box + 7 * s), 0, Width, Height), Enabled ? Palette.Bone : Palette.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Color.FromArgb(150, Palette.GoldBright)) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    sealed class ThemedProgress : Control
    {
        double value;

        public ThemedProgress()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 8;
        }

        public double Value
        {
            get => value;
            set { value = Math.Max(0, Math.Min(1, value)); if (Math.Abs(value - this.value) > 1e-4) { this.value = value; Invalidate(); } }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Palette.Back);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(Palette.Well)) g.FillRectangle(b, r);
            int w = (int)((Width - 2) * value);
            if (w > 0)
                using (var fill = new LinearGradientBrush(new Rectangle(1, 1, Math.Max(1, w), Height - 2), Palette.GoldBright, Palette.GoldDeep, LinearGradientMode.Vertical))
                    g.FillRectangle(fill, 1, 1, w, Height - 2);
            using (var edge = new Pen(Palette.CardEdge)) g.DrawRectangle(edge, r);
        }
    }

    /// <summary>A button showing a colour (the Visual Guide's Custom colour); the click is the owner's (the colour picker).</summary>
    sealed class ColorSwatch : ThemedButton
    {
        public Color Swatch = Color.White;

        protected override void DrawContent(Graphics g, Color text, float s)
        {
            var r = new RectangleF(6 * s, 6 * s, Width - 12 * s, Height - 12 * s);
            var c = Enabled ? Swatch : Color.FromArgb(255, (Swatch.R + 2 * 40) / 3, (Swatch.G + 2 * 40) / 3, (Swatch.B + 2 * 40) / 3);
            using (var path = Art.Chamfer(r, 2.5f * s))
            {
                using (var b = new SolidBrush(c)) g.FillPath(b, path);
                using (var pen = new Pen(Color.FromArgb(160, 0, 0, 0))) g.DrawPath(pen, path);
            }
        }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            return new Size(Math.Max(MinimumSize.Width, (int)(44 * s)), Math.Max(MinimumSize.Height, (int)(30 * s)));
        }
    }

    /// <summary>A 0-100 slider in the theme (the Visual Guide's opacity): drag or click on the track, arrow keys step by 5.
    /// ValueChanged fires as it moves; Committed once it is let go.</summary>
    sealed class ThemedSlider : Control
    {
        int value;
        bool dragging, hot;
        public Color Fill = Palette.Gold;
        public event Action ValueChanged, Committed;

        public ThemedSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int Value
        {
            get => value;
            set { int v = Math.Max(0, Math.Min(100, value)); if (v != this.value) { this.value = v; Invalidate(); } }
        }

        float Pad => 9 * Ui.Scale;

        void SetFromX(int x)
        {
            int v = (int)Math.Round(100.0 * (x - Pad) / Math.Max(1f, Width - 2 * Pad));
            v = Math.Max(0, Math.Min(100, v));
            if (v == value) return;
            value = v;
            Invalidate();
            ValueChanged?.Invoke();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            Focus();
            dragging = true;
            SetFromX(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) SetFromX(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false;
            Committed?.Invoke();
        }

        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int step = e.KeyCode == Keys.Left ? -5 : e.KeyCode == Keys.Right ? 5 : 0;
            if (step == 0 || !Enabled) return;
            int v = Math.Max(0, Math.Min(100, value + step));
            if (v == value) return;
            value = v;
            Invalidate();
            ValueChanged?.Invoke();
            Committed?.Invoke();
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        public override Size GetPreferredSize(Size proposed)
        {
            float s = Ui.Scale;
            return new Size(Math.Max(MinimumSize.Width, (int)(150 * s)), Math.Max(MinimumSize.Height, (int)(30 * s)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale, pad = Pad, cy = Height / 2f;
            g.Clear(Parent?.BackColor ?? Palette.Card);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var track = new RectangleF(pad, cy - 3 * s, Width - 2 * pad, 6 * s);
            using (var b = new SolidBrush(Palette.Well)) g.FillRectangle(b, track);
            float x = pad + (Width - 2 * pad) * value / 100f;
            if (x > pad + 0.5f)
                using (var b = new SolidBrush(Enabled ? Fill : Palette.Muted)) g.FillRectangle(b, pad, cy - 3 * s, x - pad, 6 * s);
            using (var edge = new Pen(Palette.CardEdge)) g.DrawRectangle(edge, track.X, track.Y, track.Width, track.Height);
            float r = 7 * s;
            var knob = new RectangleF(x - r, cy - r, 2 * r, 2 * r);
            using (var b = new SolidBrush(!Enabled ? Palette.Muted : hot || dragging ? Palette.GoldBright : Palette.Gold)) g.FillEllipse(b, knob);
            using (var pen = new Pen(Palette.GoldDeep, 1f)) g.DrawEllipse(pen, knob);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Color.FromArgb(150, Palette.GoldBright)) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>TreeView whose checkboxes ignore double-clicks (the stock control flips the box without raising AfterCheck).</summary>
    sealed class CheckTree : TreeView
    {
        public CheckTree()
        {
            BorderStyle = BorderStyle.None;
            BackColor = Palette.Well;
            ForeColor = Palette.Bone;
            LineColor = Palette.ButtonEdge;
            FullRowSelect = false;
            Native.DarkControl(this);

            // Built once here: assigning a new StateImageList to a live tree recreates its handle.
            float s = Ui.Scale;
            int box = (int)Math.Round(16 * s);
            var list = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(box, box) };
            foreach (bool on in new[] { false, true })
            {
                var bmp = new Bitmap(box, box, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Palette.Well);
                    Art.DrawCheck(g, new RectangleF(0, 0, box, box), on, true, false);
                }
                list.Images.Add(bmp);
            }
            StateImageList = list;
            ItemHeight = (int)(22 * s);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x203) { m.Result = IntPtr.Zero; return; } // WM_LBUTTONDBLCLK
            base.WndProc(ref m);
        }
    }
}

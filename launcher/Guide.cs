using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SHDVRInstaller
{
    /// <summary>
    /// The controls guide: both Quest controllers with what every input does, then the physical gestures drawn step by step.
    /// Everything is painted with GDI+ (no image files), so it scales with the screen like the rest of the launcher.
    /// The words live in GuideContent.
    /// </summary>
    sealed class GuideForm : Form
    {
        readonly GuidePage[] pages;
        readonly GuideTabs tabs;
        readonly Panel scroller;
        int current; // the open page (not "the visible one": before the window is shown no child counts as Visible)

        public GuideForm()
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Palette.Back;
            ForeColor = Palette.Bone;
            Text = "Controls   ·   Space Hulk: Deathwing VR";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1200, 860);
            MinimumSize = new Size(760, 480);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            pages = GuideContent.Pages();
            tabs = new GuideTabs(pages.Select(p => p.Title).ToArray()) { Dock = DockStyle.Top };
            scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Palette.Back };
            Native.DarkControl(scroller);
            foreach (var p in pages)
            {
                p.Visible = false;
                scroller.Controls.Add(p);
            }
            tabs.Selected += Open;
            scroller.Resize += (s, e) => Arrange();
            Controls.Add(scroller);
            Controls.Add(tabs);
            ResumeLayout(false);
            PerformLayout();
            Open(0);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.DarkTitleBar(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Width > area.Width || Height > area.Height)
                SetBounds(area.X, area.Y, Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        }

        public void Open(int index)
        {
            current = index;
            tabs.SelectedIndex = index;
            scroller.AutoScrollPosition = Point.Empty;
            for (int i = 0; i < pages.Length; i++) pages[i].Visible = i == index;
            Arrange();
            pages[index].Focus(); // the wheel goes to the focused page, which passes it on to the scroller
        }

        void Arrange()
        {
            if (pages == null) return; // Resize during construction, before the pages exist
            var page = pages[current];
            // Room for the scroll bar is always kept, so showing it never changes the width (and the layout).
            int w = Math.Max(200, scroller.Width - SystemInformation.VerticalScrollBarWidth);
            int h = page.Arrange(w);
            var at = scroller.AutoScrollPosition;
            page.SetBounds(at.X, at.Y, w, h);
        }
    }

    /// <summary>The page names along the top; the open one is gold and underlined.</summary>
    sealed class GuideTabs : Control
    {
        readonly string[] names;
        RectangleF[] boxes = new RectangleF[0];
        int selected = -1, hot = -1;
        public event Action<int> Selected;

        public GuideTabs(string[] names)
        {
            this.names = names;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = (int)(48 * Ui.Scale);
            Cursor = Cursors.Hand;
        }

        public int SelectedIndex
        {
            get => selected;
            set { if (value != selected) { selected = value; Invalidate(); } }
        }

        int HitTest(Point p) => Array.FindIndex(boxes, b => b.Contains(p));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hot) { hot = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h >= 0 && h != selected) Selected?.Invoke(h);
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            using (var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(255, 22, 30, 25), Palette.Back, LinearGradientMode.Vertical)) g.FillRectangle(bg, ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            boxes = new RectangleF[names.Length];
            float x = 22 * s;
            using (var f = Fonts.Heading(11f))
                for (int i = 0; i < names.Length; i++)
                {
                    string t = names[i].ToUpperInvariant();
                    var size = TextRenderer.MeasureText(g, t, f, Size.Empty, TextFormatFlags.NoPadding);
                    boxes[i] = new RectangleF(x - 12 * s, 0, size.Width + 24 * s, Height);
                    var c = i == selected ? Palette.GoldBright : i == hot ? Palette.Gold : Palette.BoneDim;
                    TextRenderer.DrawText(g, t, f, new Point((int)x, (int)((Height - size.Height) / 2f)), c, TextFormatFlags.NoPadding);
                    if (i == selected)
                        using (var b = new SolidBrush(Palette.Gold)) g.FillRectangle(b, x, Height - 4 * s, size.Width, 2 * s);
                    x += size.Width + 36 * s;
                }
            using (var rule = new LinearGradientBrush(new PointF(0, 0), new PointF(Width, 0), Color.FromArgb(200, Palette.Gold), Color.FromArgb(30, Palette.Gold)))
                g.FillRectangle(rule, 0, Height - 1.5f * s, Width, Math.Max(1f, s));
        }
    }

    static class GuideFonts
    {
        public static readonly Font Body = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.75f);
        public static readonly Font Name = new Font("Segoe UI Semibold", 10f);
        public static readonly Font Badge = new Font("Segoe UI Semibold", 7.5f);
        public static readonly Font Title = Fonts.Heading(12.5f);
    }

    /// <summary>One page of the guide: a custom-painted control as tall as its content, inside the form's scroller.</summary>
    abstract class GuidePage : Control
    {
        public readonly string Title;
        protected const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.TextBoxControl;

        protected GuidePage(string title)
        {
            Title = title;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = Palette.Back;
            ForeColor = Palette.Bone;
        }

        /// <summary>Lays the page out at this width and returns the height it needs.</summary>
        public abstract int Arrange(int width);

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }

        protected static int TextHeight(string text, Font f, int width) =>
            string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, f, new Size(Math.Max(1, width), 0), Wrap).Height;

        protected static void DrawText(Graphics g, string text, Font f, Rectangle r, Color c, bool right = false) =>
            TextRenderer.DrawText(g, text, f, r, c, Wrap | (right ? TextFormatFlags.Right : TextFormatFlags.Left));

        /// <summary>The launcher's card look: dark panel (Palette.Card unless given), thin edge, gold corner brackets.</summary>
        protected static void Frame(Graphics g, Rectangle r, Color? fill = null)
        {
            float s = Ui.Scale;
            using (var b = new SolidBrush(fill ?? Palette.Card)) g.FillRectangle(b, r);
            g.SmoothingMode = SmoothingMode.None;
            using (var edge = new Pen(Palette.CardEdge)) g.DrawRectangle(edge, r.X, r.Y, r.Width - 1, r.Height - 1);
            float L = 12 * s, t = Math.Max(1.5f, 1.5f * s), o = t / 2;
            float x0 = r.X + o, y0 = r.Y + o, x1 = r.Right - o, y1 = r.Bottom - o;
            using (var gold = new Pen(Palette.Gold, t))
            {
                g.DrawLines(gold, new[] { new PointF(x0, y0 + L), new PointF(x0, y0), new PointF(x0 + L, y0) });
                g.DrawLines(gold, new[] { new PointF(x1 - L, y0), new PointF(x1, y0), new PointF(x1, y0 + L) });
                g.DrawLines(gold, new[] { new PointF(x0, y1 - L), new PointF(x0, y1), new PointF(x0 + L, y1) });
                g.DrawLines(gold, new[] { new PointF(x1 - L, y1), new PointF(x1, y1), new PointF(x1, y1 - L) });
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        /// <summary>A heading in the card-title style: gold serif with a rule that fades out.</summary>
        protected static void Heading(Graphics g, string text, Point at)
        {
            float s = Ui.Scale;
            var size = TextRenderer.MeasureText(g, text, GuideFonts.Title, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, text, GuideFonts.Title, at, Palette.GoldBright, TextFormatFlags.NoPadding);
            float y = at.Y + size.Height + 4 * s;
            using (var rule = new LinearGradientBrush(new PointF(at.X, 0), new PointF(at.X + size.Width + 80 * s, 0), Color.FromArgb(200, Palette.Gold), Color.FromArgb(0, Palette.Gold)))
                g.FillRectangle(rule, at.X, y, size.Width + 80 * s, Math.Max(1f, s));
        }

        protected static int HeadingHeight => TextRenderer.MeasureText("Hg", GuideFonts.Title, Size.Empty, TextFormatFlags.NoPadding).Height + (int)(9 * Ui.Scale);
    }

    /// <summary>What one controller input does; Part names the spot on the drawing the line goes to.</summary>
    sealed class Callout
    {
        public readonly string Part, Name, Text;
        public Callout(string part, string name, string text) { Part = part; Name = name; Text = text; }
    }

    /// <summary>
    /// Both controllers, one card each: the picture at the card's outer end, its inputs in a table beside it (name, then what it does),
    /// lines from the table to the inputs, and the hand's weapon faded in behind the table.
    /// </summary>
    sealed class ControllersPage : GuidePage
    {
        /// <summary>The cards' colours. art\controller_gen.py's finish fades the weapon pictures into these: change both together.</summary>
        public static readonly Color SwordCard = Color.FromArgb(255, 34, 20, 22), BolterCard = Color.FromArgb(255, 19, 25, 40);

        sealed class Placed
        {
            public Callout C;
            public Rectangle Name, Body;
            public PointF Anchor, Elbow, End;
        }

        sealed class Block
        {
            public bool Left;
            public string Title;
            public Callout[] Callouts;
            public Color Fill, Spot;
            public Rectangle Frame;
            public Point TitleAt;
            public Matrix M;
            public float Px;
            public RectangleF Box;  // the picture (ControllerArt.RenderBox) on screen
            public float BackdropX; // centre of the weapon picture
            public readonly List<Placed> Placed = new List<Placed>();
        }

        readonly string intro;
        readonly Block[] blocks;
        Rectangle introRect;

        public ControllersPage(string title, string intro, Callout[] left, Callout[] right) : base(title)
        {
            this.intro = intro;
            blocks = new[]
            {
                new Block { Left = true, Title = "Left Controller", Callouts = left, Fill = SwordCard, Spot = Color.FromArgb(255, 128, 64, 60) },
                new Block { Left = false, Title = "Right Controller", Callouts = right, Fill = BolterCard, Spot = Color.FromArgb(255, 70, 96, 150) },
            };
        }

        public override int Arrange(int width)
        {
            float s = Ui.Scale;
            int m = (int)(18 * s), gap = (int)(14 * s);
            int y = (int)(16 * s);
            introRect = new Rectangle(m, y, width - 2 * m, TextHeight(intro, GuideFonts.Body, width - 2 * m));
            y = introRect.Bottom + gap;
            foreach (var b in blocks) y += ArrangeBlock(b, m, y, width - 2 * m) + gap;
            return y - gap + m;
        }

        int ArrangeBlock(Block b, int x, int y, int w)
        {
            float s = Ui.Scale;
            int pad = (int)(16 * s), edge = (int)(40 * s), colGap = (int)(70 * s), rowGap = (int)(10 * s);
            b.TitleAt = new Point(x + pad, y + (int)(10 * s));
            int top = b.TitleAt.Y + HeadingHeight + (int)(14 * s);

            // The picture at the card's outer end: left card on the left, right card on the right.
            float padH = 280 * s, padW = padH * ControllerArt.W / ControllerArt.H;
            var pic = new RectangleF(b.Left ? x + pad + edge : x + w - pad - edge - padW, top, padW, padH);
            b.Px = padH / ControllerArt.H;
            b.M = new Matrix();
            b.M.Translate(pic.X, pic.Y);
            b.M.Scale(b.Px, b.Px);
            var rb = ControllerArt.RenderBox;
            var corners = new[] { new PointF(rb.Left, rb.Top), new PointF(rb.Right, rb.Bottom) };
            b.M.TransformPoints(corners);
            b.Box = RectangleF.FromLTRB(corners[0].X, corners[0].Y, corners[1].X, corners[1].Y);

            // The table toward the card's middle: a name column, then the description.
            int tableL = b.Left ? Math.Max((int)(b.Box.Right + colGap), x + (int)(w * 0.42f)) : x + pad + edge;
            int tableR = b.Left ? x + w - pad - edge : (int)(b.Box.Left - colGap);
            int nameW = b.Callouts.Max(c => TextRenderer.MeasureText(c.Name, GuideFonts.Name).Width) + (int)(18 * s);
            int bodyW = Math.Max((int)(160 * s), Math.Min((int)(480 * s), tableR - tableL - nameW));
            int tx = b.Left ? tableL : tableR - nameW - bodyW; // the right card's table sits against its picture
            b.BackdropX = tx + (nameW + bodyW) / 2f;
            float gutter = b.Left ? b.Box.Right + (tableL - b.Box.Right) * 0.4f : b.Box.Left - colGap * 0.45f;
            int nameLine = TextHeight("Hg", GuideFonts.Name, nameW), bodyLine = TextHeight("Hg", GuideFonts.Body, bodyW);

            // Rows stacked as one block, in the order whose lines cross least (and stay nearest their inputs).
            var items = b.Callouts.Select(c => (c, a: Transform(b.M, ControllerArt.Anchors(c.Part, b.Left)[0]), h: Math.Max(nameLine, TextHeight(c.Text, GuideFonts.Body, bodyW))))
                                  .OrderBy(t => t.a.Y).ToList();
            // The stack starts level with its first row's dot, so that line (the trigger's) runs dead straight.
            int StackTop(List<(Callout c, PointF a, int h)> order) => Math.Max(top, (int)Math.Round(order[0].a.Y - nameLine / 2f));
            float[] Mids(List<(Callout c, PointF a, int h)> order)
            {
                var mids = new float[order.Count];
                int yy = StackTop(order);
                for (int i = 0; i < order.Count; i++) { mids[i] = yy + nameLine / 2f; yy += order[i].h + rowGap; }
                return mids;
            }
            // A line that runs across another button (or the stick) costs almost as much as a crossing.
            var obstacles = ControllerArt.Obstacles(b.Left).Select(o => (o.part, at: Transform(b.M, o.at), r: o.r * b.Px)).ToArray();
            bool Blocked(Callout c, PointF a, PointF e) => obstacles.Any(o => o.part != c.Part && Distance(o.at, a, e) < o.r);
            float Cost(List<(Callout c, PointF a, int h)> order)
            {
                var mids = Mids(order);
                float cost = 0;
                for (int i = 0; i < order.Count; i++)
                {
                    if (!HasLine(order[i].c)) continue;
                    cost += Math.Abs(mids[i] - order[i].a.Y) / s;
                    if (Blocked(order[i].c, order[i].a, new PointF(gutter, mids[i]))) cost += 300;
                    for (int j = 0; j < order.Count; j++)
                    {
                        if (j == i || !HasLine(order[j].c)) continue;
                        if (j > i && Crosses(order[i].a, new PointF(gutter, mids[i]), order[j].a, new PointF(gutter, mids[j]))) cost += 1000;
                        if (Distance(order[i].a, order[j].a, new PointF(gutter, mids[j])) < 7 * s) cost += 300; // a dot on another line
                    }
                }
                return cost;
            }
            // The two lettered buttons' rows stay together, with the line-less X + Y row right under them.
            List<(Callout c, PointF a, int h)> Grouped(List<(Callout c, PointF a, int h)> order)
            {
                var group = order.Where(t => t.c.Part == "top" || t.c.Part == "bottom").ToList();
                if (group.Count < 2) return order;
                group.AddRange(order.Where(t => t.c.Part == "pair"));
                int at = order.TakeWhile(t => !group.Contains(t)).Count();
                var rest = order.Where(t => !group.Contains(t)).ToList();
                rest.InsertRange(at, group);
                return rest;
            }
            // Local search: move one row to any other place while that lowers the cost (a swap alone can't untangle every pair).
            List<(Callout c, PointF a, int h)> Search(List<(Callout c, PointF a, int h)> start)
            {
                var order = Grouped(start.OrderBy(t => t.a.Y).ToList());
                for (bool better = true; better;)
                {
                    better = false;
                    for (int i = 0; i < order.Count; i++)
                        for (int j = 0; j < order.Count; j++)
                        {
                            if (i == j) continue;
                            var trial = order.ToList();
                            var moved = trial[i];
                            trial.RemoveAt(i);
                            trial.Insert(j, moved);
                            trial = Grouped(trial);
                            if (Cost(trial) < Cost(order) - 0.01f) { order = trial; better = true; }
                        }
                }
                return order;
            }
            // A part with several places for its dot (the thumbrest): try each, keep the clearest (the earlier, more central one on a tie).
            int multi = items.FindIndex(t => ControllerArt.Anchors(t.c.Part, b.Left).Length > 1);
            if (multi < 0) items = Search(items);
            else
            {
                var spots = ControllerArt.Anchors(items[multi].c.Part, b.Left);
                var basis = items; // multi indexes this list; the search hands back reordered ones
                float bestCost = float.MaxValue;
                for (int k = 0; k < spots.Length; k++)
                {
                    var trial = basis.ToList();
                    trial[multi] = (trial[multi].c, Transform(b.M, spots[k]), trial[multi].h);
                    var ordered = Search(trial);
                    float cost = Cost(ordered) + k;
                    if (cost < bestCost) { bestCost = cost; items = ordered; }
                }
            }

            b.Placed.Clear();
            int prev = StackTop(items) - rowGap, lowest = (int)pic.Bottom;
            foreach (var (c, a, h) in items)
            {
                int bh = TextHeight(c.Text, GuideFonts.Body, bodyW);
                int ry = prev + rowGap;
                var p = new Placed
                {
                    C = c, Anchor = a,
                    Name = new Rectangle(tx, ry, nameW, nameLine),
                    Body = new Rectangle(tx + nameW, ry + (nameLine - bodyLine) / 2, bodyW, bh),
                };
                float ly = ry + nameLine / 2f;
                if (b.Left) p.End = new PointF(tx - 8 * s, ly);
                else
                {
                    // Right card: the line starts just past the description's first line.
                    string first = c.Text.Split('\n')[0];
                    int fw = Math.Min(TextRenderer.MeasureText(first, GuideFonts.Body, new Size(bodyW, 0), Wrap).Width, bodyW);
                    p.End = new PointF(tx + nameW + fw + 10 * s, ly);
                }
                p.Elbow = new PointF(gutter, ly);
                b.Placed.Add(p);
                prev = ry + h;
                lowest = Math.Max(lowest, Math.Max(p.Name.Bottom, p.Body.Bottom));
            }
            b.Frame = new Rectangle(x, y, w, lowest + pad - y);
            return b.Frame.Height;
        }

        /// <summary>X + Y has no line or dot of its own: its row sits under the X and Y rows.</summary>
        static bool HasLine(Callout c) => c.Part != "pair";

        static PointF Transform(Matrix m, PointF p)
        {
            var a = new[] { p };
            m.TransformPoints(a);
            return a[0];
        }

        /// <summary>Distance from p to the segment a-b.</summary>
        static float Distance(PointF p, PointF a, PointF b)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            float t = l2 < 1e-6f ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2));
            float x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            return (float)Math.Sqrt(x * x + y * y);
        }

        /// <summary>Whether segments p1-p2 and q1-q2 cross.</summary>
        static bool Crosses(PointF p1, PointF p2, PointF q1, PointF q2)
        {
            float Side(PointF a, PointF b, PointF c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            return Side(q1, q2, p1) > 0 != Side(q1, q2, p2) > 0 && Side(p1, p2, q1) > 0 != Side(p1, p2, q2) > 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(Palette.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawText(g, intro, GuideFonts.Body, introRect, Palette.BoneDim);

            foreach (var b in blocks)
            {
                if (b.M == null) continue;
                Frame(g, b.Frame, b.Fill);
                var backdrop = ControllerArt.Backdrop(b.Left);
                if (backdrop != null)
                {
                    // Inside the card's edge: a card-shaped picture (the sword) covers the whole card; a narrower one (the bolter)
                    // is card-high under the table.
                    var inner = Rectangle.Inflate(b.Frame, -(int)(2 * s), -(int)(2 * s));
                    RectangleF dest;
                    if (backdrop.Width > 2.2f * backdrop.Height)
                    {
                        float k = Math.Max(inner.Width / (float)backdrop.Width, inner.Height / (float)backdrop.Height);
                        float dw = backdrop.Width * k, dh = backdrop.Height * k;
                        dest = new RectangleF(inner.X + (inner.Width - dw) / 2, inner.Y + (inner.Height - dh) / 2, dw, dh);
                    }
                    else
                    {
                        float bh = inner.Height, bw = bh * backdrop.Width / backdrop.Height;
                        dest = new RectangleF(b.BackdropX - bw / 2, inner.Y, bw, bh);
                    }
                    var state = g.Save();
                    g.SetClip(inner);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(backdrop, dest);
                    g.Restore(state);
                }

                // A soft spotlight behind the controller, so black plastic stands off the dark card.
                var spot = RectangleF.Inflate(b.Box, b.Box.Width * 0.18f, b.Box.Height * 0.08f);
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(spot);
                    using (var glow = new PathGradientBrush(path) { CenterColor = Color.FromArgb(120, b.Spot), SurroundColors = new[] { Color.FromArgb(0, b.Spot) } })
                        g.FillPath(glow, path);
                }
                var render = ControllerArt.Render(b.Left);
                if (render != null)
                {
                    // The rendered picture already carries the button letters and glyphs.
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(render, b.Box);
                }
                else ControllerArt.Draw(g, b.M, b.Left, b.Px);

                // Wear over the pictures (the heading, lines and text stay clean): grime, then faint scanlines.
                var worn = Rectangle.Inflate(b.Frame, -(int)(2 * s), -(int)(2 * s));
                using (var grime = new TextureBrush(Wear.Grime))
                using (var scan = new TextureBrush(Wear.Scanlines))
                {
                    grime.TranslateTransform(worn.X, worn.Y);
                    grime.ScaleTransform(s, s);
                    scan.TranslateTransform(0, worn.Y);
                    g.FillRectangle(grime, worn);
                    g.FillRectangle(scan, worn);
                }
                Heading(g, b.Title, b.TitleAt);

                using (var line = new Pen(Color.FromArgb(210, Palette.Gold), Math.Max(1f, 1.1f * s)) { LineJoin = LineJoin.Round })
                using (var shade = new Pen(Color.FromArgb(150, 0, 0, 0), Math.Max(2.5f, 3.2f * s)) { LineJoin = LineJoin.Round })
                    foreach (var p in b.Placed.Where(q => HasLine(q.C)))
                    {
                        var pts = new[] { p.Anchor, p.Elbow, p.End };
                        g.DrawLines(shade, pts);
                        g.DrawLines(line, pts);
                    }
                foreach (var p in b.Placed)
                {
                    float r = 3.4f * s;
                    if (HasLine(p.C))
                    {
                        using (var ring = new SolidBrush(Color.FromArgb(220, 0, 0, 0))) g.FillEllipse(ring, p.Anchor.X - r - 1.5f * s, p.Anchor.Y - r - 1.5f * s, 2 * r + 3 * s, 2 * r + 3 * s);
                        using (var dot = new SolidBrush(Palette.GoldBright)) g.FillEllipse(dot, p.Anchor.X - r, p.Anchor.Y - r, 2 * r, 2 * r);
                    }
                    DrawText(g, p.C.Name, GuideFonts.Name, p.Name, Palette.GoldBright);
                    DrawText(g, p.C.Text, GuideFonts.Body, p.Body, Palette.Bone);
                }
            }
        }
    }

    /// <summary>Wear for the Controllers page pictures: a tileable grime texture and a scanline pattern, each made once.</summary>
    static class Wear
    {
        static Bitmap grime, scanlines;

        public static Bitmap Grime => grime ?? (grime = MakeGrime(256));

        /// <summary>One faint dark row and one faint light row in every three.</summary>
        public static Bitmap Scanlines => scanlines ?? (scanlines = MakeScanlines());

        static Bitmap MakeScanlines()
        {
            var b = new Bitmap(4, 3, PixelFormat.Format32bppArgb);
            for (int x = 0; x < 4; x++)
            {
                b.SetPixel(x, 0, Color.FromArgb(46, 0, 0, 0));
                b.SetPixel(x, 1, Color.FromArgb(0, 0, 0, 0));
                b.SetPixel(x, 2, Color.FromArgb(10, 255, 255, 255));
            }
            return b;
        }

        /// <summary>Tileable grime: dark blotches and light dust from a few octaves of value noise, specks, and a few fine scratches.</summary>
        static Bitmap MakeGrime(int n)
        {
            var rnd = new Random(29);
            var noise = new float[n, n];
            float amp = 1, total = 0;
            for (int cells = 4; cells <= 64; cells *= 2)
            {
                var grid = new float[cells, cells];
                for (int i = 0; i < cells; i++)
                    for (int j = 0; j < cells; j++) grid[i, j] = (float)rnd.NextDouble();
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                    {
                        float gx = x * cells / (float)n, gy = y * cells / (float)n;
                        int x0 = (int)gx, y0 = (int)gy, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells; // wraps, so the tile repeats seamlessly
                        float fx = gx - x0, fy = gy - y0;
                        fx = fx * fx * (3 - 2 * fx);
                        fy = fy * fy * (3 - 2 * fy);
                        float top = grid[x0, y0] + (grid[x1, y0] - grid[x0, y0]) * fx, bottom = grid[x0, y1] + (grid[x1, y1] - grid[x0, y1]) * fx;
                        noise[x, y] += amp * (top + (bottom - top) * fy);
                    }
                total += amp;
                amp *= 0.55f;
            }
            var px = new int[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float v = noise[x, y] / total;
                    int dark = (int)Math.Max(0, Math.Min(100, (v - 0.5f) * 400)), dust = (int)Math.Max(0, Math.Min(35, (0.42f - v) * 250));
                    px[y * n + x] = dark > 0 ? Color.FromArgb(dark, 14, 11, 8).ToArgb() : Color.FromArgb(dust, 200, 190, 170).ToArgb();
                }
            for (int i = 0; i < 420; i++)
                px[rnd.Next(n) * n + rnd.Next(n)] = rnd.Next(3) == 0 ? Color.FromArgb(60, 230, 220, 200).ToArgb() : Color.FromArgb(120, 0, 0, 0).ToArgb();
            var bmp = new Bitmap(n, n, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, n, n), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(px, 0, data.Scan0, px.Length);
            bmp.UnlockBits(data);
            using (var g = Graphics.FromImage(bmp))
            using (var pen = new Pen(Color.FromArgb(28, 220, 210, 190), 1))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 7; i++)
                {
                    float x = rnd.Next(20, n - 20), y = rnd.Next(20, n - 20), a = (float)(rnd.NextDouble() * Math.PI), l = rnd.Next(10, 35);
                    g.DrawLine(pen, x - l * (float)Math.Cos(a), y - l * (float)Math.Sin(a), x + l * (float)Math.Cos(a), y + l * (float)Math.Sin(a));
                }
            }
            return bmp;
        }
    }

    /// <summary>
    /// One step of a gesture: a picture and a caption under it. Optional, above the caption: a small heading (which weapons the step
    /// is for) and the input, in gold. Number overrides the step number shown, so two pictures for one step can share it.
    /// </summary>
    sealed class Step
    {
        public readonly string Caption;
        public readonly Action<Sketch> Draw;
        public string Group { get; set; }
        public string Input { get; set; }
        public string Number { get; set; }
        public Step(string caption, Action<Sketch> draw) { Caption = caption; Draw = draw; }
    }

    /// <summary>A card of steps. With Number and Input set, the card is one numbered step: "Input  Title" as its heading.</summary>
    sealed class Gesture
    {
        public readonly string Title, Text, Note;
        public readonly Step[] Steps;
        public string Number, Input;
        public Gesture(string title, string text, string note, params Step[] steps) { Title = title; Text = text; Note = note; Steps = steps; }
    }

    /// <summary>
    /// A list of gestures, one card each: the description on the left, the numbered step pictures on the right.
    /// A gesture with no text gets the whole card for its steps: the title on top, the pictures across the width.
    /// </summary>
    sealed class GesturesPage : GuidePage
    {
        sealed class Panel
        {
            public Step Step;
            public RectangleF Pic;
            public Rectangle Group, Input, Caption;
            public int Bottom => Math.Max(Caption.Bottom, Math.Max(Input.Bottom, Math.Max(Group.Bottom, (int)Pic.Bottom)));
        }

        sealed class Row
        {
            public Gesture G;
            public Rectangle Frame, TitleR, TextR, NoteR;
            public readonly List<Panel> Panels = new List<Panel>();
        }

        readonly string intro;
        readonly Gesture[] gestures;
        readonly List<Row> rows = new List<Row>();
        Rectangle introRect;

        /// <summary>When set, a page of numbered step cards sizes its pictures to come out as tall as this page (the Controllers page).</summary>
        public GuidePage MatchHeight { get; set; }

        public GesturesPage(string title, string intro, params Gesture[] gestures) : base(title)
        {
            this.intro = intro;
            this.gestures = gestures;
        }

        static bool Bare(Gesture gs) => string.IsNullOrEmpty(gs.Text) && string.IsNullOrEmpty(gs.Note);

        /// <summary>The caption is the main text when the step names its input (then it reads as "input: what it does").</summary>
        static Font CaptionFont(Step st) => st.Input != null ? GuideFonts.Body : GuideFonts.Small;

        /// <summary>A step's picture and text; groupH reserves the heading line (so the inputs line up across a row), -1 for its own.</summary>
        static Panel Lay(Step step, int x, int top, int w, int groupH = -1)
        {
            float s = Ui.Scale;
            int ph = w * 4 / 5, y = top + ph + (int)(6 * s);
            var p = new Panel { Step = step, Pic = new RectangleF(x, top, w, ph) };
            p.Group = new Rectangle(x, y, w, groupH >= 0 ? groupH : TextHeight(step.Group, GuideFonts.Small, w));
            if (p.Group.Height > 0) y = p.Group.Bottom + (int)(2 * s);
            p.Input = new Rectangle(x, y, w, TextHeight(step.Input, GuideFonts.Name, w));
            if (p.Input.Height > 0) y = p.Input.Bottom + (int)(2 * s);
            p.Caption = new Rectangle(x, y, w, TextHeight(step.Caption, CaptionFont(step), w));
            return p;
        }

        public override int Arrange(int width)
        {
            float s = Ui.Scale;
            int m = (int)(18 * s), gap = (int)(12 * s), pad = (int)(16 * s);
            int y = (int)(16 * s);
            introRect = new Rectangle(m, y, width - 2 * m, TextHeight(intro, GuideFonts.Body, width - 2 * m));
            if (introRect.Height > 0) y = introRect.Bottom + (int)(14 * s);

            int pw = (int)(176 * s);
            int inner = width - 2 * m - 2 * pad;

            // Numbered step cards: the text on the left, the pictures on the right, as big as the page height allows.
            if (gestures.All(gs => gs.Input != null))
            {
                int k = gestures.Length, n = gestures.Max(gs => gs.Steps.Length), capH = TextHeight("Hg", GuideFonts.Small, width);
                int textMin = (int)(300 * s), maxPw = (inner - textMin - 2 * gap - (n - 1) * gap) / n;
                int spw = maxPw;
                if (MatchHeight != null)
                {
                    int target = MatchHeight.Arrange(width);
                    int cardH = (target - y - m - (k - 1) * gap) / k;
                    int ph = cardH - (int)(12 * s) - (int)(6 * s) - capH - pad;
                    spw = Math.Max((int)(120 * s), Math.Min(maxPw, ph * 5 / 4));
                }
                int strip = n * spw + (n - 1) * gap, tw = inner - strip - 2 * gap, num = (int)(30 * s);
                rows.Clear();
                foreach (var gst in gestures)
                {
                    var row = new Row { G = gst };
                    int x0 = m + pad, y0 = y + (int)(12 * s);
                    row.TitleR = new Rectangle(x0 + num, y0, tw - num, TextHeight(gst.Input, GuideFonts.Title, tw - num));
                    row.TextR = new Rectangle(x0 + num, row.TitleR.Bottom + (int)(12 * s), tw - num, TextHeight(gst.Title, GuideFonts.Body, tw - num));
                    int px = x0 + tw + 2 * gap;
                    for (int i = 0; i < gst.Steps.Length; i++) row.Panels.Add(Lay(gst.Steps[i], px + i * (spw + gap), y0, spw));
                    int bottom = Math.Max(row.TextR.Bottom, row.Panels.Max(p => p.Bottom));
                    row.Frame = new Rectangle(m, y, width - 2 * m, bottom + pad - y);
                    rows.Add(row);
                    y = row.Frame.Bottom + gap;
                }
                return y - gap + m;
            }

            // One text column for the whole page, so step 1 lines up across the cards.
            int maxN = gestures.Where(gs => !Bare(gs)).Select(gs => gs.Steps.Length).DefaultIfEmpty(1).Max();
            int textCol = Math.Max((int)(300 * s), inner - (maxN * pw + (maxN - 1) * gap) - 2 * gap);
            rows.Clear();
            foreach (var gst in gestures)
            {
                var row = new Row { G = gst };
                int n = gst.Steps.Length;
                int x0 = m + pad, y0 = y + (int)(12 * s);
                int bottom;
                if (Bare(gst))
                {
                    // The steps across the whole card, under the title.
                    row.TitleR = new Rectangle(x0, y0, inner, HeadingHeight);
                    int w = Math.Min((int)(360 * s), (inner - (n - 1) * gap) / n), top = row.TitleR.Bottom + (int)(10 * s);
                    int groupH = gst.Steps.Max(st => TextHeight(st.Group, GuideFonts.Small, w));
                    for (int i = 0; i < n; i++) row.Panels.Add(Lay(gst.Steps[i], x0 + i * (w + gap), top, w, groupH));
                    bottom = row.Panels.Max(p => p.Bottom);
                }
                else
                {
                    int strip = n * pw + (n - 1) * gap;
                    bool beside = inner - textCol - 2 * gap >= strip;
                    int tw = beside ? textCol : inner;
                    row.TitleR = new Rectangle(x0, y0, tw, HeadingHeight);
                    row.TextR = new Rectangle(x0, row.TitleR.Bottom + (int)(4 * s), tw, TextHeight(gst.Text, GuideFonts.Body, tw));
                    row.NoteR = new Rectangle(x0, row.TextR.Bottom + (int)(8 * s), tw, TextHeight(gst.Note, GuideFonts.Small, tw));
                    int textBottom = string.IsNullOrEmpty(gst.Note) ? row.TextR.Bottom : row.NoteR.Bottom;

                    // Pictures: beside the text when they fit, otherwise under it, wrapping as needed.
                    int px = beside ? x0 + textCol + 2 * gap : x0, py = beside ? y0 + (int)(4 * s) : textBottom + (int)(12 * s);
                    int perRow = Math.Max(1, (inner + gap) / (pw + gap));
                    int lineTop = py, lineH = 0;
                    for (int i = 0; i < n; i++)
                    {
                        int col = beside ? i : i % perRow;
                        if (!beside && col == 0 && i > 0) { lineTop += lineH + gap; lineH = 0; }
                        var p = Lay(gst.Steps[i], px + col * (pw + gap), lineTop, pw);
                        row.Panels.Add(p);
                        lineH = Math.Max(lineH, p.Bottom - lineTop);
                    }
                    bottom = Math.Max(textBottom, lineTop + lineH);
                }
                row.Frame = new Rectangle(m, y, width - 2 * m, bottom + pad - y);
                rows.Add(row);
                y = row.Frame.Bottom + gap;
            }
            return y + m;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Ui.Scale;
            g.Clear(Palette.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!string.IsNullOrEmpty(intro)) DrawText(g, intro, GuideFonts.Body, introRect, Palette.BoneDim);
            foreach (var row in rows)
            {
                if (!row.Frame.IntersectsWith(e.ClipRectangle)) continue;
                Frame(g, row.Frame);
                if (row.G.Input != null) StepText(g, row);
                else Heading(g, row.G.Title, row.TitleR.Location);
                if (!string.IsNullOrEmpty(row.G.Text)) DrawText(g, row.G.Text, GuideFonts.Body, row.TextR, Palette.Bone);
                if (!string.IsNullOrEmpty(row.G.Note)) DrawText(g, row.G.Note, GuideFonts.Small, row.NoteR, Palette.BoneDim);
                for (int i = 0; i < row.Panels.Count; i++)
                {
                    var p = row.Panels[i];
                    var pic = p.Pic;
                    using (var well = new SolidBrush(Palette.Well)) g.FillRectangle(well, pic);
                    var state = g.Save();
                    g.SetClip(pic);
                    p.Step.Draw(new Sketch(g, pic));
                    g.Restore(state);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var edge = new Pen(Palette.CardEdge)) g.DrawRectangle(edge, pic.X, pic.Y, pic.Width - 1, pic.Height - 1);
                    if (row.Panels.Count > 1 && row.G.Number == null) StepNumber(g, new PointF(pic.X + 13 * s, pic.Y + 13 * s), p.Step.Number ?? (i + 1).ToString());
                    if (p.Step.Group != null) DrawText(g, p.Step.Group, GuideFonts.Small, p.Group, Palette.BoneDim);
                    if (p.Step.Input != null) DrawText(g, p.Step.Input, GuideFonts.Name, p.Input, Palette.GoldBright);
                    DrawText(g, p.Step.Caption, CaptionFont(p.Step), p.Caption, p.Step.Input != null ? Palette.Bone : Palette.BoneDim);
                }
            }
        }

        /// <summary>A numbered step's text column: the number beside the input (heading style, gold), a rule, then what it does.</summary>
        static void StepText(Graphics g, Row row)
        {
            float s = Ui.Scale;
            var gs = row.G;
            int line = TextRenderer.MeasureText(g, "Hg", GuideFonts.Title, Size.Empty, TextFormatFlags.NoPadding).Height;
            if (gs.Number != null) StepNumber(g, new PointF(row.TitleR.X - 19 * s, row.TitleR.Y + line / 2f), gs.Number);
            DrawText(g, gs.Input, GuideFonts.Title, row.TitleR, Palette.GoldBright);
            float y = row.TitleR.Bottom + 5 * s;
            using (var rule = new LinearGradientBrush(new PointF(row.TitleR.X, 0), new PointF(row.TitleR.Right, 0), Color.FromArgb(200, Palette.Gold), Color.FromArgb(0, Palette.Gold)))
                g.FillRectangle(rule, row.TitleR.X, y, row.TitleR.Width, Math.Max(1f, s));
            DrawText(g, gs.Title, GuideFonts.Body, row.TextR, Palette.Bone);
        }

        static void StepNumber(Graphics g, PointF c, string n)
        {
            float s = Ui.Scale, r = 9 * s;
            using (var fill = new SolidBrush(Palette.GreenDeep)) g.FillEllipse(fill, c.X - r, c.Y - r, 2 * r, 2 * r);
            using (var edge = new Pen(Palette.Gold, Math.Max(1f, 1.2f * s))) g.DrawEllipse(edge, c.X - r, c.Y - r, 2 * r, 2 * r);
            TextRenderer.DrawText(g, n, GuideFonts.Badge, new Rectangle((int)(c.X - r), (int)(c.Y - r), (int)(2 * r), (int)(2 * r)), Palette.GoldBright,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>
    /// A Meta Quest Touch Plus controller seen from above and in front, as it sits in the hand: the round top surface
    /// (its lower, sloped band is the thumbrest) with the handle curving down and outward, trigger and grip on its inner side.
    /// Model space is a right controller 100 wide by 125 tall; the left one is its mirror image.
    /// Parts: trigger, grip, stick, top (B / Y), bottom (A / X), menu (Meta / menu button), thumbrest.
    /// </summary>
    static class ControllerArt
    {
        public const float W = 100, H = 125;

        /// <summary>The middle of the drawing; Sketch.Hand puts it on its point.</summary>
        public static readonly PointF Pivot = new PointF(50, 62.5f);

        /// <summary>The model-space rectangle the rendered pictures cover (art\controller_gen.py: 832 x 1040 at 7.4 px per unit).</summary>
        public static readonly RectangleF RenderBox = new RectangleF(-6.2f, -8f, 832 / 7.4f, 1040 / 7.4f);

        static readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();

        /// <summary>A picture embedded in the exe (art\controllers, see the csproj), or null when it isn't there.</summary>
        public static Bitmap Picture(string name)
        {
            if (pictures.TryGetValue(name, out var b)) return b;
            try
            {
                using (var s = typeof(ControllerArt).Assembly.GetManifestResourceStream(name))
                    if (s != null)
                        using (var loaded = new Bitmap(s)) b = new Bitmap(loaded); // a copy: GDI+ keeps reading the stream it was made from
            }
            catch (ArgumentException) { b = null; }
            return pictures[name] = b;
        }

        /// <summary>The rendered picture of a hand, or null to draw the vector one.</summary>
        public static Bitmap Render(bool left) => Picture(left ? "controller-left.png" : "controller-right.png");

        /// <summary>The weapon behind each controller: the Force Sword (left), the Storm Bolter (right). Its edges fade into Palette.Card.</summary>
        public static Bitmap Backdrop(bool left) => Picture(left ? "backdrop-left.jpg" : "backdrop-right.jpg");

        // The round top surface.
        const float FaceX = 35, FaceY = 33, FaceRx = 34, FaceRy = 32;

        // Its layout, measured from top-down photos of the Touch Plus controllers (2026-10-21), relative to the handle (which points
        // about 57° here): the stick up and out at half the face radius, the lettered pair across the middle, the menu / Meta button
        // out by the outer rim. The left and right photos mirror each other, so one layout serves both hands.
        static readonly PointF StickAt = new PointF(43.6f, 18.2f), TopAt = new PointF(24.4f, 29.9f), BottomAt = new PointF(38.3f, 37.8f), MenuAt = new PointF(54.1f, 34);

        // Part sizes (also from the photos). The thumbrest crease runs parallel to the lettered buttons, ButtonGap beyond them.
        const float StickWell = 7.8f, StickCap = 6.6f, ButtonR = 5.1f, MenuR = 4.6f, ButtonGap = 3;

        // The trigger: TriggerSpan degrees of the rim, centred on TriggerAt, the front end (opposite the handle).
        const float TriggerAt = -125, TriggerSpan = 28;

        /// <summary>Unit vectors along the two lettered buttons (B -> A) and across them, toward the thumbrest.</summary>
        static PointF Along => Unit(BottomAt.X - TopAt.X, BottomAt.Y - TopAt.Y);
        static PointF Across => new PointF(-Along.Y, Along.X);

        /// <summary>The crease's distance from the face centre, measured across.</summary>
        static float CreaseIn => (TopAt.X - FaceX) * Across.X + (TopAt.Y - FaceY) * Across.Y + ButtonR + ButtonGap;

        static PointF Unit(float x, float y)
        {
            float l = (float)Math.Sqrt(x * x + y * y);
            return new PointF(x / l, y / l);
        }

        /// <summary>
        /// Where the callout line meets a part, in model space of that hand. The labels sit on the model's left side (the left hand is
        /// mirrored), so dots go on the parts' left edges, clear of the letters.
        /// </summary>
        public static PointF Anchor(string part, bool left)
        {
            PointF p;
            switch (part)
            {
                case "trigger":
                    double ta = TriggerAt * Math.PI / 180;
                    p = new PointF(FaceX + (FaceRx + 2) * (float)Math.Cos(ta), FaceY + (FaceRy + 2) * (float)Math.Sin(ta));
                    break;
                case "grip": p = new PointF(48.1f, 70.4f); break;
                case "stick": p = new PointF(StickAt.X - 2.2f, StickAt.Y - 7.3f); break; // the top of its rim, so the line can clear the button beside it
                case "pair": p = new PointF((TopAt.X + BottomAt.X) / 2 + Across.X * 1.9f, (TopAt.Y + BottomAt.Y) / 2 + Across.Y * 1.9f); break; // between the two
                case "top": p = new PointF(TopAt.X - ButtonR, TopAt.Y); break;
                case "bottom": p = new PointF(BottomAt.X - ButtonR * 0.707f, BottomAt.Y + ButtonR * 0.707f); break;
                case "menu": p = new PointF(MenuAt.X - MenuR * 0.7f, MenuAt.Y + MenuR * 0.7f); break; // its lower edge, so the line passes under A / X
                case "thumbrest": p = new PointF(FaceX + Across.X * (CreaseIn + FaceRy) / 2, FaceY + Across.Y * (CreaseIn + FaceRy) / 2); break;
                default: p = Pivot; break;
            }
            return left ? new PointF(W - p.X, p.Y) : p;
        }

        /// <summary>
        /// The places a part's callout dot may go, best first; the page keeps the one whose line runs clearest. Only the thumbrest
        /// has several: along the middle of its band.
        /// </summary>
        public static PointF[] Anchors(string part, bool left)
        {
            if (part != "thumbrest") return new[] { Anchor(part, left) };
            float mid = (CreaseIn + FaceRy) / 2;
            return new[] { 0, -4, 4, -8, 8, -12, 12 }.Select(t =>
            {
                var p = new PointF(FaceX + Across.X * mid + Along.X * t, FaceY + Across.Y * mid + Along.Y * t);
                return left ? new PointF(W - p.X, p.Y) : p;
            }).ToArray();
        }

        /// <summary>The round parts a callout line should not run across, in model space of that hand.</summary>
        public static (string part, PointF at, float r)[] Obstacles(bool left)
        {
            PointF M(PointF p) => left ? new PointF(W - p.X, p.Y) : p;
            return new[] { ("stick", M(StickAt), StickWell), ("top", M(TopAt), ButtonR), ("bottom", M(BottomAt), ButtonR), ("menu", M(MenuAt), MenuR) };
        }

        static GraphicsPath Placed(GraphicsPath p, float x, float y, float angle)
        {
            using (var m = new Matrix()) { m.Translate(x, y); m.Rotate(angle); p.Transform(m); }
            return p;
        }

        static GraphicsPath Circle(float x, float y, float r)
        {
            var p = new GraphicsPath();
            p.AddEllipse(x - r, y - r, 2 * r, 2 * r);
            return p;
        }

        static GraphicsPath Face()
        {
            var p = new GraphicsPath();
            p.AddEllipse(FaceX - FaceRx, FaceY - FaceRy, 2 * FaceRx, 2 * FaceRy);
            return p;
        }

        /// <summary>The part of the top surface beyond a straight crease parallel to the two face buttons, sloping gently away.</summary>
        static GraphicsPath Thumbrest()
        {
            float dx = Along.X, dy = Along.Y, x0 = FaceX + Across.X * CreaseIn, y0 = FaceY + Across.Y * CreaseIn;
            // Where the crease meets the face ellipse: ((x - FaceX) / FaceRx)^2 + ((y - FaceY) / FaceRy)^2 = 1 along (x0, y0) + t (dx, dy).
            float ax = (x0 - FaceX) / FaceRx, ay = (y0 - FaceY) / FaceRy, bx = dx / FaceRx, by = dy / FaceRy;
            float qa = bx * bx + by * by, qb = 2 * (ax * bx + ay * by), qc = ax * ax + ay * ay - 1;
            float root = (float)Math.Sqrt(qb * qb - 4 * qa * qc), tLeft = (-qb - root) / (2 * qa), tRight = (-qb + root) / (2 * qa);
            double from = Math.Atan2(ay + tRight * by, ax + tRight * bx), to = Math.Atan2(ay + tLeft * by, ax + tLeft * bx);
            if (to < from) to += 2 * Math.PI;
            // The rim from the crease's forward (B -> A) end round the thumbrest side to its other end; closing the figure draws the crease.
            var pts = new PointF[121];
            for (int i = 0; i < pts.Length; i++)
            {
                double a = from + (to - from) * i / (pts.Length - 1);
                pts[i] = new PointF(FaceX + FaceRx * (float)Math.Cos(a), FaceY + FaceRy * (float)Math.Sin(a));
            }
            var p = new GraphicsPath();
            p.AddLines(pts);
            p.CloseFigure();
            return p;
        }

        static GraphicsPath Handle()
        {
            var p = new GraphicsPath();
            p.AddBezier(46, 56, 55, 78, 68, 100, 80, 116);
            p.AddBezier(80, 116, 85, 125, 98, 123, 99, 110);
            p.AddBezier(99, 110, 96, 88, 82, 58, 64, 40);
            p.CloseFigure();
            return p;
        }

        /// <summary>The trigger under the front end: a band following the curve of the top surface's edge, with rounded ends; only its outer part shows.</summary>
        static GraphicsPath Trigger()
        {
            var pts = new PointF[33];
            for (int i = 0; i < pts.Length; i++)
            {
                double a = (TriggerAt - TriggerSpan / 2 + TriggerSpan * i / (pts.Length - 1)) * Math.PI / 180;
                pts[i] = new PointF(FaceX + (FaceRx + 1f) * (float)Math.Cos(a), FaceY + (FaceRy + 1f) * (float)Math.Sin(a));
            }
            var p = new GraphicsPath();
            p.AddLines(pts);
            using (var pen = new Pen(Color.Black, 5.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) p.Widen(pen);
            return p;
        }

        /// <summary>The grip: a rounded tab coming out of a slot in the handle's inner side, just under the top surface.</summary>
        static GraphicsPath Grip() => Placed(Art.Rounded(new RectangleF(-3.5f, -6.5f, 7, 13), 3.2f), 50.6f, 68.9f, -28);

        /// <summary>The slot the grip sits in, cut into the handle round the tab (drawn clipped to the handle).</summary>
        static GraphicsPath GripSlot() => Placed(Art.Rounded(new RectangleF(-4.6f, -7.75f, 9.2f, 15.5f), 4.2f), 51.2f, 69.2f, -28);

        /// <summary>
        /// Draws the controller through m (model to device); px = device pixels per model unit, for line widths.
        /// body = the shapes; marks = the button letters and the menu / Meta glyph (drawn over a rendered picture on their own).
        /// </summary>
        public static void Draw(Graphics g, Matrix m, bool left, float px, ICollection<string> lit = null, float alpha = 1f, bool body = true, bool marks = true)
        {
            var full = new Matrix();
            if (left) full.Multiply(new Matrix(-1, 0, 0, 1, W, 0));
            full.Multiply(m, MatrixOrder.Append);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float lw = Math.Max(0.8f, 0.8f * px);
            Color A(Color c) => Color.FromArgb((int)(c.A * alpha), c.R, c.G, c.B);
            bool On(string part) => lit != null && lit.Contains(part);

            void Part(GraphicsPath path, string name, Color top, Color bottom, Color rim)
            {
                using (path)
                {
                    path.Transform(full);
                    bool on = On(name);
                    if (on)
                        using (var glow = new Pen(A(Color.FromArgb(110, Palette.GoldBright)), Math.Max(3f, 5f * px)) { LineJoin = LineJoin.Round })
                            g.DrawPath(glow, path);
                    var b = path.GetBounds();
                    if (b.Width > 0.5f && b.Height > 0.5f)
                        using (var br = new LinearGradientBrush(RectangleF.Inflate(b, 0.5f, 0.5f), A(on ? Palette.GoldBright : top), A(on ? Palette.GoldDeep : bottom), LinearGradientMode.Vertical))
                            g.FillPath(br, path);
                    using (var pen = new Pen(A(on ? Palette.GoldBright : rim), lw) { LineJoin = LineJoin.Round }) g.DrawPath(pen, path);
                }
            }

            Color C(int r, int gg, int b) => Color.FromArgb(255, r, gg, b);
            Color key1 = C(70, 75, 72), key2 = C(26, 29, 28), keyRim = C(132, 140, 134);
            float em = 1.22f * ButtonR * px; // letter size; details (knurl, letters, glyph) only once they are big enough to see
            if (body)
            {
                Part(Trigger(), "trigger", C(112, 118, 114), C(44, 48, 46), C(150, 158, 152));
                Part(Handle(), "", C(70, 75, 72), C(18, 20, 19), C(112, 120, 114));
                // The grip's slot, cut into the handle (clipped to it), then the tab coming out of it.
                using (var handle = Handle())
                using (var slot = GripSlot())
                {
                    handle.Transform(full);
                    slot.Transform(full);
                    var state = g.Save();
                    g.SetClip(handle);
                    using (var br = new SolidBrush(A(C(8, 9, 8)))) g.FillPath(br, slot);
                    g.Restore(state);
                }
                Part(Grip(), "grip", C(84, 90, 86), C(30, 33, 32), C(140, 148, 142));
                Part(Face(), "", C(60, 65, 62), C(34, 37, 36), C(128, 136, 130));
                Part(Thumbrest(), "thumbrest", C(72, 78, 74), C(36, 40, 38), C(104, 112, 106)); // lit at the crease, falling away below it
                Part(Circle(StickAt.X, StickAt.Y, StickWell), "", C(12, 14, 13), C(30, 33, 32), C(84, 90, 86));     // stick well
                Part(Circle(StickAt.X, StickAt.Y, StickCap), "stick", C(78, 84, 80), C(28, 31, 30), C(140, 148, 142));
                Part(Circle(TopAt.X, TopAt.Y, ButtonR), "top", key1, key2, keyRim);
                Part(Circle(BottomAt.X, BottomAt.Y, ButtonR), "bottom", key1, key2, keyRim);
                Part(Circle(MenuAt.X, MenuAt.Y, MenuR), "menu", key1, key2, keyRim);
                if (em >= 6)
                    using (var knurl = Circle(StickAt.X, StickAt.Y, StickCap - 0.8f))
                    {
                        knurl.Transform(full);
                        using (var pen = new Pen(A(On("stick") ? Palette.GoldDeep : C(20, 22, 21)), Math.Max(1f, 0.9f * px)) { DashPattern = new[] { 0.7f, 0.7f } }) g.DrawPath(pen, knurl);
                    }
            }
            if (!marks || em < 6) return;
            using (var f = new Font("Segoe UI", em, GraphicsUnit.Pixel))
            using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                foreach (var (part, letter, at) in new[] { ("top", left ? "Y" : "B", TopAt), ("bottom", left ? "X" : "A", BottomAt) })
                {
                    var c = new[] { at };
                    full.TransformPoints(c);
                    using (var br = new SolidBrush(A(On(part) ? C(40, 28, 8) : Palette.Bone)))
                        g.DrawString(letter, f, br, new PointF(c[0].X, c[0].Y + 0.3f * px), fmt);
                }
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            }
            using (var glyph = new GraphicsPath())
            {
                if (left)
                    for (int i = -1; i <= 1; i++) { glyph.StartFigure(); glyph.AddLine(MenuAt.X - 1.8f, MenuAt.Y + i * 1.45f, MenuAt.X + 1.8f, MenuAt.Y + i * 1.45f); }
                else glyph.AddEllipse(MenuAt.X - 1.1f, MenuAt.Y - 1.95f, 2.2f, 3.9f);
                glyph.Transform(full);
                using (var pen = new Pen(A(On("menu") ? C(40, 28, 8) : Palette.Bone), Math.Max(1f, 0.6f * px))) g.DrawPath(pen, glyph);
            }
        }
    }

    /// <summary>
    /// Drawing helpers for the gesture pictures. Positions are in units of 1/100 of the picture's width
    /// (pictures are 100 x 80 units); P() turns them into device points, and the helpers take device points.
    /// </summary>
    sealed class Sketch
    {
        public readonly Graphics G;
        public readonly RectangleF R;
        public readonly float K; // device pixels per unit

        static readonly Color Ink = Color.FromArgb(255, 16, 18, 16);
        static readonly Color ArmourTop = Color.FromArgb(255, 168, 160, 138), ArmourBottom = Color.FromArgb(255, 104, 99, 84);
        static readonly Color ArmourDark = Color.FromArgb(255, 82, 78, 66);
        static readonly Color FleshTop = Color.FromArgb(255, 138, 104, 168), FleshBottom = Color.FromArgb(255, 66, 46, 86);
        static readonly Color MetalTop = Color.FromArgb(255, 96, 102, 98), MetalBottom = Color.FromArgb(255, 34, 37, 36);
        public static readonly Color Ghost = Color.FromArgb(255, 70, 160, 255);
        public static readonly Color Lightning = Color.FromArgb(255, 160, 214, 255);

        public Sketch(Graphics g, RectangleF r)
        {
            G = g;
            R = r;
            K = r.Width / 100f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        public PointF P(float x, float y) => new PointF(R.X + x * K, R.Y + y * K);

        float Px(float units) => Math.Max(1f, units * K);

        void Fill(GraphicsPath p, Color top, Color bottom, float edge = 0.55f, Color? edgeColor = null)
        {
            var b = p.GetBounds();
            if (b.Width > 0.5f && b.Height > 0.5f)
                using (var br = new LinearGradientBrush(RectangleF.Inflate(b, 0.5f, 0.5f), top, bottom, LinearGradientMode.Vertical)) G.FillPath(br, p);
            if (edge > 0)
                using (var pen = new Pen(edgeColor ?? Ink, Px(edge)) { LineJoin = LineJoin.Round }) G.DrawPath(pen, p);
        }

        /// <summary>A local frame: (lx, ly) in -50..50 maps to size units around at, turned by angle degrees.</summary>
        static Matrix Local(PointF at, float sizePx, float angle)
        {
            var m = new Matrix();
            m.Translate(at.X, at.Y);
            m.Rotate(angle);
            m.Scale(sizePx / 100f, sizePx / 100f);
            return m;
        }

        static GraphicsPath Poly(params float[] xy)
        {
            var pts = new PointF[xy.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[2 * i], xy[2 * i + 1]);
            var p = new GraphicsPath();
            p.AddPolygon(pts);
            return p;
        }

        static GraphicsPath Ellipse(float x, float y, float w, float h)
        {
            var p = new GraphicsPath();
            p.AddEllipse(x, y, w, h);
            return p;
        }

        // ------------------------------------------------------------ the player

        /// <summary>The player seen from behind (so the player's left is on the left). Joints come back in the Figure.</summary>
        public Figure Body(float cx = 50, float top = 5, float scale = 1f, float alpha = 1f)
        {
            var f = new Figure(this, cx, top, scale);
            var m = new Matrix();
            m.Translate(R.X + cx * K, R.Y + top * K);
            m.Scale(scale * K, scale * K);
            Color A(Color c) => Color.FromArgb((int)(255 * alpha), c);
            void Shape(GraphicsPath p, Color t, Color b)
            {
                using (p) { p.Transform(m); Fill(p, A(t), A(b), 0.55f, A(Ink)); }
            }
            foreach (int side in new[] { -1, 1 })
                Shape(Poly(side * 10.5f, 46, side * 2, 46, side * 3, 75, side * 10, 75), ArmourDark, Color.FromArgb(255, 52, 50, 42));
            Shape(Poly(-13, 12, 13, 12, 10.5f, 44, -10.5f, 44), ArmourTop, ArmourBottom);
            using (var plate = Poly(-6, 16, 6, 16, 5, 34, -5, 34)) { plate.Transform(m); using (var pen = new Pen(A(Color.FromArgb(120, 60, 58, 48)), Px(0.5f))) G.DrawPath(pen, plate); }
            Shape(Poly(-11.5f, 41, 11.5f, 41, 11.5f, 47, -11.5f, 47), ArmourDark, Color.FromArgb(255, 58, 55, 46));
            Shape(Ellipse(-7, 0, 14, 15), ArmourTop, ArmourBottom);
            foreach (int side in new[] { -1, 1 })
                Shape(Ellipse(side * 17.5f - 10.5f, 10.5f, 21, 15), ArmourTop, ArmourBottom);
            return f;
        }

        /// <summary>An arm from the figure's shoulder to the hand (elbow bent outward), with the controller in the hand.</summary>
        public void Arm(Figure f, bool left, PointF hand, float angle, params string[] lit)
        {
            PointF s = f.Shoulder(left);
            float L = 16.5f * f.Unit;
            float dx = hand.X - s.X, dy = hand.Y - s.Y, d = (float)Math.Sqrt(dx * dx + dy * dy);
            PointF elbow;
            if (d >= 2 * L - 0.01f || d < 0.01f) elbow = new PointF((s.X + hand.X) / 2, (s.Y + hand.Y) / 2);
            else
            {
                float h = (float)Math.Sqrt(L * L - d * d / 4);
                float mx = (s.X + hand.X) / 2, my = (s.Y + hand.Y) / 2, nx = -dy / d, ny = dx / d;
                var a = new PointF(mx + nx * h, my + ny * h);
                var b = new PointF(mx - nx * h, my - ny * h);
                float side = left ? -1 : 1;
                elbow = (a.X - b.X) * side > 0.5f ? a : (b.X - a.X) * side > 0.5f ? b : (a.Y > b.Y ? a : b);
            }
            var pts = new[] { s, elbow, hand };
            using (var dark = new Pen(Ink, 7.4f * f.Unit) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var armour = new Pen(ArmourBottom, 5.8f * f.Unit) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                G.DrawLines(dark, pts);
                G.DrawLines(armour, pts);
            }
            Hand(hand, 20 * f.Scale, left, angle, lit);
        }

        // ------------------------------------------------------------ controllers

        /// <summary>A controller centred on `at` (device point), `height` units tall, turned by angle (0 = top surface up).</summary>
        /// <summary>A picture filling the whole box (scaled to cover it, centred, cropped); nothing when it is missing.</summary>
        public void Picture(Image img)
        {
            if (img == null) return;
            float k = Math.Max(R.Width / img.Width, R.Height / img.Height), w = img.Width * k, h = img.Height * k;
            G.InterpolationMode = InterpolationMode.HighQualityBicubic;
            G.DrawImage(img, new RectangleF(R.X + (R.Width - w) / 2, R.Y + (R.Height - h) / 2, w, h));
        }

        public void Hand(PointF at, float height, bool left, float angle, string[] lit = null, float alpha = 1f)
        {
            float sc = height * K / ControllerArt.H;
            using (var m = new Matrix())
            {
                m.Translate(at.X, at.Y);
                m.Rotate(angle);
                m.Scale(sc, sc);
                m.Translate(-ControllerArt.Pivot.X, -ControllerArt.Pivot.Y);
                ControllerArt.Draw(G, m, left, sc, lit, alpha);
            }
        }

        // ------------------------------------------------------------ marks

        /// <summary>A motion arrow from a to b; bend curves it (fraction of its length, + = to the left of travel).</summary>
        public void Arrow(PointF a, PointF b, float bend = 0, bool dashed = false, bool twoWay = false, Color? color = null)
        {
            float dx = b.X - a.X, dy = b.Y - a.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) return;
            float nx = dy / len, ny = -dx / len;
            var c = new PointF((a.X + b.X) / 2 + nx * bend * len, (a.Y + b.Y) / 2 + ny * bend * len);
            var c1 = new PointF(a.X + 2f / 3 * (c.X - a.X), a.Y + 2f / 3 * (c.Y - a.Y));
            var c2 = new PointF(b.X + 2f / 3 * (c.X - b.X), b.Y + 2f / 3 * (c.Y - b.Y));
            var col = color ?? Palette.GoldBright;
            float w = Math.Max(1.6f, 1.05f * K);
            using (var path = new GraphicsPath())
            {
                path.AddBezier(a, c1, c2, b);
                using (var under = new Pen(Color.FromArgb(200, Ink), w + Math.Max(2f, 1.3f * K)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    G.DrawPath(under, path);
                using (var pen = new Pen(col, w) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    if (dashed) pen.DashPattern = new[] { 2.2f, 1.6f };
                    G.DrawPath(pen, path);
                }
            }
            Head(b, b.X - c2.X, b.Y - c2.Y, col);
            if (twoWay) Head(a, a.X - c1.X, a.Y - c1.Y, col);
        }

        void Head(PointF tip, float ux, float uy, Color col)
        {
            float l = (float)Math.Sqrt(ux * ux + uy * uy);
            if (l < 0.01f) return;
            ux /= l; uy /= l;
            float h = 4.2f * K, wdt = 2.6f * K;
            var pts = new[]
            {
                new PointF(tip.X + ux * h * 0.35f, tip.Y + uy * h * 0.35f),
                new PointF(tip.X - ux * h * 0.65f - uy * wdt, tip.Y - uy * h * 0.65f + ux * wdt),
                new PointF(tip.X - ux * h * 0.65f + uy * wdt, tip.Y - uy * h * 0.65f - ux * wdt),
            };
            using (var br = new SolidBrush(col)) G.FillPolygon(br, pts);
            using (var pen = new Pen(Color.FromArgb(220, Ink), Math.Max(1f, 0.5f * K)) { LineJoin = LineJoin.Round }) G.DrawPolygon(pen, pts);
        }

        /// <summary>A part-circle arrow round c (degrees, 0 = right, clockwise on screen).</summary>
        public void Turn(PointF c, float radius, float from, float sweep, Color? color = null)
        {
            var col = color ?? Palette.GoldBright;
            float r = radius * K, w = Math.Max(1.6f, 1.05f * K);
            var rect = new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r);
            using (var under = new Pen(Color.FromArgb(200, Ink), w + Math.Max(2f, 1.3f * K)) { StartCap = LineCap.Round }) G.DrawArc(under, rect, from, sweep);
            using (var pen = new Pen(col, w) { StartCap = LineCap.Round }) G.DrawArc(pen, rect, from, sweep);
            double end = (from + sweep) * Math.PI / 180;
            var tip = new PointF(c.X + r * (float)Math.Cos(end), c.Y + r * (float)Math.Sin(end));
            float dir = Math.Sign(sweep);
            Head(tip, -(float)Math.Sin(end) * dir, (float)Math.Cos(end) * dir, col);
        }

        /// <summary>A glowing dashed ring marking where the hand has to be.</summary>
        public void Zone(PointF c, float radius, Color? color = null)
        {
            var col = color ?? Palette.Gold;
            float r = radius * K;
            using (var glowPath = new GraphicsPath())
            {
                glowPath.AddEllipse(c.X - r * 1.5f, c.Y - r * 1.5f, r * 3, r * 3);
                using (var glow = new PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(70, col), SurroundColors = new[] { Color.FromArgb(0, col) } })
                    G.FillPath(glow, glowPath);
            }
            using (var pen = new Pen(col, Math.Max(1.2f, 0.7f * K)) { DashPattern = new[] { 3f, 2f } }) G.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
        }

        /// <summary>A small pill with an input name ("GRIP", "X") or a hint ("0.5 s").</summary>
        public void Badge(PointF at, string text, bool lit = true)
        {
            var size = TextRenderer.MeasureText(G, text, GuideFonts.Badge, Size.Empty, TextFormatFlags.NoPadding);
            float s = Ui.Scale, w = size.Width + 10 * s, h = size.Height + 4 * s;
            var r = new RectangleF(at.X - w / 2, at.Y - h / 2, w, h);
            using (var path = Art.Rounded(r, h / 2))
            {
                using (var b = new SolidBrush(lit ? Color.FromArgb(235, 58, 44, 14) : Color.FromArgb(235, 30, 38, 33))) G.FillPath(b, path);
                using (var pen = new Pen(lit ? Palette.Gold : Palette.ButtonEdge, Math.Max(1f, s))) G.DrawPath(pen, path);
            }
            TextRenderer.DrawText(G, text, GuideFonts.Badge, Rectangle.Round(r), lit ? Palette.GoldBright : Palette.Bone,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }

        /// <summary>Plain small text, centred on `at`.</summary>
        public void Label(PointF at, string text, Color? color = null)
        {
            var size = TextRenderer.MeasureText(G, text, GuideFonts.Badge, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(G, text, GuideFonts.Badge, new Point((int)(at.X - size.Width / 2f), (int)(at.Y - size.Height / 2f)), color ?? Palette.BoneDim, TextFormatFlags.NoPadding);
        }

        /// <summary>An impact star.</summary>
        public void Burst(PointF c, float radius)
        {
            float r = radius * K;
            var pts = new PointF[16];
            for (int i = 0; i < 16; i++)
            {
                double a = i * Math.PI / 8 - Math.PI / 2;
                float rr = i % 2 == 0 ? r : r * 0.45f;
                pts[i] = new PointF(c.X + rr * (float)Math.Cos(a), c.Y + rr * (float)Math.Sin(a));
            }
            using (var p = new GraphicsPath())
            {
                p.AddPolygon(pts);
                Fill(p, Palette.GoldBright, Color.FromArgb(255, 214, 110, 40), 0.45f);
            }
        }

        /// <summary>A zig-zag lightning line from a to b.</summary>
        public void Bolt(PointF a, PointF b, int seed = 1)
        {
            var rnd = new Random(seed);
            var pts = new PointF[7];
            float dx = b.X - a.X, dy = b.Y - a.Y, len = (float)Math.Sqrt(dx * dx + dy * dy);
            float nx = len > 0 ? -dy / len : 0, ny = len > 0 ? dx / len : 0;
            for (int i = 0; i < pts.Length; i++)
            {
                float t = i / (float)(pts.Length - 1), o = i == 0 || i == pts.Length - 1 ? 0 : (float)(rnd.NextDouble() - 0.5) * 0.28f * len;
                pts[i] = new PointF(a.X + dx * t + nx * o, a.Y + dy * t + ny * o);
            }
            using (var glow = new Pen(Color.FromArgb(90, Lightning), Math.Max(3f, 2.4f * K)) { LineJoin = LineJoin.Round }) G.DrawLines(glow, pts);
            using (var pen = new Pen(Color.FromArgb(255, 230, 245, 255), Math.Max(1f, 0.7f * K)) { LineJoin = LineJoin.Round }) G.DrawLines(pen, pts);
        }

        /// <summary>A wall (or floor) block, hatched.</summary>
        public void Wall(RectangleF unitsRect)
        {
            var r = new RectangleF(R.X + unitsRect.X * K, R.Y + unitsRect.Y * K, unitsRect.Width * K, unitsRect.Height * K);
            using (var b = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(255, 58, 66, 60), Color.FromArgb(255, 30, 36, 32))) G.FillRectangle(b, r);
            using (var pen = new Pen(Palette.ButtonEdge, Px(0.5f))) G.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }

        // ------------------------------------------------------------ things

        /// <summary>A genestealer in profile, facing left; size = height in units.</summary>
        public void Stealer(PointF at, float size, float angle = 0, bool faceRight = false)
        {
            using (var m = Local(at, size * K, angle))
            {
                if (faceRight) m.Scale(-1, 1);
                // Two clawed arms (upper pair reaching forward, lower pair hanging), a hunched body and a long domed head.
                using (var claws = new GraphicsPath())
                {
                    claws.AddBezier(-4, -10, -18, -22, -34, -20, -44, -8);
                    claws.StartFigure(); claws.AddLine(-44, -8, -52, -10);
                    claws.StartFigure(); claws.AddLine(-44, -8, -50, -2);
                    claws.StartFigure(); claws.AddLine(-44, -8, -43, 1);
                    claws.StartFigure(); claws.AddBezier(-6, 2, -20, 4, -30, 12, -38, 24);
                    claws.StartFigure(); claws.AddLine(-38, 24, -46, 22);
                    claws.StartFigure(); claws.AddLine(-38, 24, -43, 30);
                    claws.StartFigure(); claws.AddLine(-38, 24, -37, 32);
                    claws.Transform(m);
                    using (var dark = new Pen(Ink, Px(2.4f * size / 30f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) G.DrawPath(dark, claws);
                    using (var pen = new Pen(FleshTop, Px(1.35f * size / 30f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) G.DrawPath(pen, claws);
                }
                var parts = new List<GraphicsPath>
                {
                    Poly(4, 24, 14, 24, 10, 50, 0, 50),        // back leg
                    Poly(18, 20, 28, 20, 30, 50, 20, 50),      // front leg
                    Ellipse(-14, -18, 44, 48),                 // body
                    Ellipse(-42, -36, 40, 24),                 // head: a long dome reaching back over the shoulders
                };
                foreach (var p in parts) using (p) { p.Transform(m); Fill(p, FleshTop, FleshBottom); }
                var eye = new[] { new PointF(-35, -25) };
                m.TransformPoints(eye);
                float er = Math.Max(1f, 0.9f * K * size / 30f);
                using (var b = new SolidBrush(Color.FromArgb(255, 255, 214, 90))) G.FillEllipse(b, eye[0].X - er, eye[0].Y - er, 2 * er, 2 * er);
            }
        }

        /// <summary>A storm bolter in profile, muzzle right; size = length in units. mag: in the gun, or dropped by `drop` units.</summary>
        public void Gun(PointF at, float size, float angle = 0, bool mag = true, float drop = 0, bool ghost = false, bool bolt = false)
        {
            using (var m = Local(at, size * K, angle))
            {
                var parts = new[]
                {
                    Poly(-38, 8, -26, 8, -29, 32, -41, 32),   // pistol grip
                    Art.Rounded(new RectangleF(-44, -12, 60, 20), 4),
                    Poly(-22, -12, 0, -12, -2, -18, -20, -18), // top sight
                    Art.Rounded(new RectangleF(14, -11, 34, 7), 2),
                    Art.Rounded(new RectangleF(14, -3, 34, 7), 2),
                    Art.Rounded(new RectangleF(44, -12.5f, 6, 16), 1.5f),
                };
                foreach (var p in parts) using (p) { p.Transform(m); Fill(p, MetalTop, MetalBottom); }
                using (var trim = new GraphicsPath())
                {
                    trim.AddLine(-40, -5, 12, -5);
                    trim.Transform(m);
                    using (var pen = new Pen(Color.FromArgb(180, Palette.Gold), Px(0.45f * size / 50f))) G.DrawPath(pen, trim);
                }
                if (ghost)
                    using (var p = Art.Rounded(new RectangleF(-16, 6, 18, 24), 2))
                    {
                        p.Transform(m);
                        using (var b = new SolidBrush(Color.FromArgb(70, Ghost))) G.FillPath(b, p);
                        using (var pen = new Pen(Ghost, Px(0.5f)) { DashPattern = new[] { 2.5f, 1.5f } }) G.DrawPath(pen, p);
                    }
                if (mag)
                    using (var p = Art.Rounded(new RectangleF(-16, 6 + drop, 18, 24), 2))
                    {
                        p.Transform(m);
                        Fill(p, Palette.Bone, Palette.BoneDim, 0.55f);
                    }
                if (bolt) Lit(m, new RectangleF(-42, -20, 11, 7));
            }
        }

        /// <summary>A part lit blue (the bolt or hammer to rack), in a Local frame.</summary>
        void Lit(Matrix m, RectangleF local)
        {
            using (var p = Art.Rounded(local, 2))
            {
                p.Transform(m);
                using (var pen = new Pen(Color.FromArgb(120, Ghost), Px(2.6f)) { LineJoin = LineJoin.Round }) G.DrawPath(pen, p);
                Fill(p, Color.FromArgb(255, 170, 220, 255), Ghost, 0.45f);
            }
        }

        /// <summary>A blue ghost box: where the new magazine, belt or canister goes.</summary>
        public void GhostRect(RectangleF units)
        {
            var r = new RectangleF(R.X + units.X * K, R.Y + units.Y * K, units.Width * K, units.Height * K);
            using (var p = Art.Rounded(r, 1.5f * K))
            {
                using (var b = new SolidBrush(Color.FromArgb(70, Ghost))) G.FillPath(b, p);
                using (var pen = new Pen(Ghost, Px(0.5f)) { DashPattern = new[] { 2.5f, 1.5f } }) G.DrawPath(pen, p);
            }
        }

        /// <summary>A loose magazine (same scale as a gun of length gunSize).</summary>
        public void Mag(PointF at, float gunSize, float angle = 0, bool glow = false)
        {
            using (var m = Local(at, gunSize * K, angle))
            using (var p = Art.Rounded(new RectangleF(-9, -12, 18, 24), 2))
            {
                p.Transform(m);
                if (glow) using (var pen = new Pen(Color.FromArgb(110, Ghost), Px(2.2f))) G.DrawPath(pen, p);
                Fill(p, Palette.Bone, Palette.BoneDim, 0.55f);
            }
        }

        /// <summary>A fuel canister (heavy flamer), long axis along angle; size = length in units.</summary>
        public void Canister(PointF at, float size, float angle = 0, bool ghost = false)
        {
            using (var m = Local(at, size * K, angle))
            {
                if (ghost)
                {
                    using (var p = Art.Rounded(new RectangleF(-50, -16, 100, 32), 12))
                    {
                        p.Transform(m);
                        using (var b = new SolidBrush(Color.FromArgb(70, Ghost))) G.FillPath(b, p);
                        using (var pen = new Pen(Ghost, Px(0.5f)) { DashPattern = new[] { 2.5f, 1.5f } }) G.DrawPath(pen, p);
                    }
                    return;
                }
                using (var p = Art.Rounded(new RectangleF(-50, -16, 100, 32), 12)) { p.Transform(m); Fill(p, Color.FromArgb(255, 196, 150, 70), Color.FromArgb(255, 112, 74, 28)); }
                using (var bands = new GraphicsPath())
                {
                    foreach (float x in new[] { -30f, 0f, 30f }) { bands.StartFigure(); bands.AddLine(x, -15, x, 15); }
                    bands.Transform(m);
                    using (var pen = new Pen(Color.FromArgb(200, 60, 40, 14), Px(0.8f))) G.DrawPath(pen, bands);
                }
            }
        }

        /// <summary>The heavy flamer in profile, muzzle right; size = length in units.</summary>
        public void Flamer(PointF at, float size, float angle = 0)
        {
            using (var m = Local(at, size * K, angle))
            {
                var parts = new[]
                {
                    Poly(-30, 8, -18, 8, -21, 30, -33, 30),
                    Art.Rounded(new RectangleF(-46, -14, 62, 22), 5),
                    Art.Rounded(new RectangleF(14, -9, 26, 12), 2),
                    Poly(40, -12, 50, -15, 50, 8, 40, 5),
                };
                foreach (var p in parts) using (p) { p.Transform(m); Fill(p, MetalTop, MetalBottom); }
            }
        }

        /// <summary>The assault cannon in profile, muzzle right; size = length in units.</summary>
        public void Cannon(PointF at, float size, float angle = 0, bool hammer = false)
        {
            using (var m = Local(at, size * K, angle))
            {
                var parts = new[]
                {
                    Art.Rounded(new RectangleF(-46, -16, 50, 30), 6),
                    Art.Rounded(new RectangleF(2, -12, 44, 22), 3),
                    Art.Rounded(new RectangleF(44, -14, 6, 26), 2),
                };
                foreach (var p in parts) using (p) { p.Transform(m); Fill(p, MetalTop, MetalBottom); }
                using (var lines = new GraphicsPath())
                {
                    foreach (float y in new[] { -6f, 0f, 6f }) { lines.StartFigure(); lines.AddLine(4, y, 44, y); }
                    lines.Transform(m);
                    using (var pen = new Pen(Color.FromArgb(200, Ink), Px(0.6f))) G.DrawPath(pen, lines);
                }
                if (hammer) Lit(m, new RectangleF(-38, 4, 11, 8));
            }
        }

        /// <summary>The flamer canister's back end, seen from behind the gun.</summary>
        public void CanisterEnd(PointF c, float radius)
        {
            float r = radius * K;
            using (var p = Ellipse(c.X - r, c.Y - r, 2 * r, 2 * r)) Fill(p, Color.FromArgb(255, 196, 150, 70), Color.FromArgb(255, 112, 74, 28), 0.6f);
            using (var p = Ellipse(c.X - r * 0.55f, c.Y - r * 0.55f, 1.1f * r, 1.1f * r)) Fill(p, Color.FromArgb(255, 150, 108, 44), Color.FromArgb(255, 90, 60, 22), 0.5f);
            using (var pen = new Pen(Color.FromArgb(255, 60, 40, 14), Px(1.4f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                G.DrawLine(pen, c.X - r * 0.4f, c.Y, c.X + r * 0.4f, c.Y);
        }

        /// <summary>A thunder hammer: haft from `hilt` along angle (0 = right), head at the far end; length in units.</summary>
        public void Hammer(PointF hilt, float length, float angle, bool lit = false)
        {
            using (var m = Local(hilt, length * K, angle))
            {
                using (var haft = Art.Rounded(new RectangleF(-12, -2.5f, 92, 5), 2)) { haft.Transform(m); Fill(haft, Color.FromArgb(255, 90, 60, 40), Color.FromArgb(255, 50, 32, 22), 0.45f); }
                using (var head = Art.Rounded(new RectangleF(78, -15, 24, 30), 3))
                {
                    head.Transform(m);
                    if (lit) using (var pen = new Pen(Color.FromArgb(120, Lightning), Px(3f)) { LineJoin = LineJoin.Round }) G.DrawPath(pen, head);
                    Fill(head, MetalTop, MetalBottom);
                }
                using (var band = Art.Rounded(new RectangleF(86, -15, 8, 30), 1)) { band.Transform(m); Fill(band, Palette.GoldBright, Palette.GoldDeep, 0.4f); }
            }
        }

        /// <summary>Three lightning claw blades from `at` along angle (0 = right); length in units.</summary>
        public void Claws(PointF at, float length, float angle, bool lit = false)
        {
            using (var m = Local(at, length * K, angle))
                for (int i = -1; i <= 1; i++)
                    using (var blade = Poly(0, i * 7 - 2, 88, i * 11 - 1, 100, i * 12, 88, i * 11 + 1.5f, 0, i * 7 + 2))
                    {
                        blade.Transform(m);
                        if (lit) using (var pen = new Pen(Color.FromArgb(110, Lightning), Px(2.2f)) { LineJoin = LineJoin.Round }) G.DrawPath(pen, blade);
                        Fill(blade, Color.FromArgb(255, 220, 226, 230), Color.FromArgb(255, 120, 128, 134), 0.4f);
                    }
        }

        /// <summary>A sketch of the HUD panel the peek brings up.</summary>
        public void Hud(PointF c, float w, float h)
        {
            var r = new RectangleF(c.X - w * K / 2, c.Y - h * K / 2, w * K, h * K);
            using (var p = Art.Rounded(r, 2 * K))
            {
                using (var b = new SolidBrush(Color.FromArgb(200, 20, 40, 30))) G.FillPath(b, p);
                using (var pen = new Pen(Palette.Gold, Px(0.5f))) G.DrawPath(pen, p);
            }
            float x = r.X + 4 * K, y = r.Y + 5 * K;
            using (var good = new SolidBrush(Palette.Good))
            using (var dim = new SolidBrush(Palette.GreenDeep))
            {
                for (int i = 0; i < 3; i++)
                {
                    G.FillRectangle(dim, x, y + i * 5 * K, w * K * 0.45f, 2.6f * K);
                    G.FillRectangle(good, x, y + i * 5 * K, w * K * (0.45f - i * 0.1f), 2.6f * K);
                }
            }
            using (var ammo = new Font("Segoe UI Semibold", Math.Max(6f, 9 * K), GraphicsUnit.Pixel))
                TextRenderer.DrawText(G, "48", ammo, new Point((int)(r.Right - 14 * K), (int)(r.Bottom - 13 * K)), Palette.GoldBright, TextFormatFlags.NoPadding);
            var d = new PointF(r.X + w * K * 0.62f, r.Y + 7 * K);
            float dd = 3 * K;
            using (var b = new SolidBrush(Palette.GoldBright))
                G.FillPolygon(b, new[] { new PointF(d.X, d.Y - dd), new PointF(d.X + dd, d.Y), new PointF(d.X, d.Y + dd), new PointF(d.X - dd, d.Y) });
        }

        /// <summary>The order wheel: a ring of sectors, one lit.</summary>
        public void Wheel(PointF c, float radius, int sectors, int lit)
        {
            float r = radius * K, ri = r * 0.45f;
            for (int i = 0; i < sectors; i++)
            {
                float a0 = -90 - 180f / sectors + i * 360f / sectors + 2, sw = 360f / sectors - 4;
                using (var p = new GraphicsPath())
                {
                    p.AddArc(c.X - r, c.Y - r, 2 * r, 2 * r, a0, sw);
                    p.AddArc(c.X - ri, c.Y - ri, 2 * ri, 2 * ri, a0 + sw, -sw);
                    p.CloseFigure();
                    using (var b = new SolidBrush(i == lit ? Color.FromArgb(220, Palette.Green) : Color.FromArgb(200, 30, 38, 33))) G.FillPath(b, p);
                    using (var pen = new Pen(i == lit ? Palette.GoldBright : Palette.ButtonEdge, Px(0.5f))) G.DrawPath(pen, p);
                }
            }
        }

        /// <summary>A short hanging ammo belt from a to b (links drawn as small blocks).</summary>
        public void Belt(PointF a, PointF b, float sag = 8)
        {
            var c = new PointF((a.X + b.X) / 2, Math.Max(a.Y, b.Y) + sag * K);
            int n = 9;
            float w = 2.6f * K;
            for (int i = 0; i <= n; i++)
            {
                float t = i / (float)n, u = 1 - t;
                var p = new PointF(u * u * a.X + 2 * u * t * c.X + t * t * b.X, u * u * a.Y + 2 * u * t * c.Y + t * t * b.Y);
                using (var br = new SolidBrush(Color.FromArgb(255, 196, 150, 70))) G.FillRectangle(br, p.X - w / 2, p.Y - w / 2, w, w);
                using (var pen = new Pen(Ink, Math.Max(1f, 0.3f * K))) G.DrawRectangle(pen, p.X - w / 2, p.Y - w / 2, w, w);
            }
        }

        /// <summary>A sword in profile: hilt at `hilt`, blade along angle (0 = right); length in units.</summary>
        public void Sword(PointF hilt, float length, float angle, bool lit = false)
        {
            using (var m = Local(hilt, length * K, angle))
            {
                if (lit)
                    using (var glow = Poly(10, -6, 92, -4, 100, 0, 92, 4, 10, 6))
                    {
                        glow.Transform(m);
                        using (var pen = new Pen(Color.FromArgb(120, 255, 150, 60), Px(2.6f)) { LineJoin = LineJoin.Round }) G.DrawPath(pen, glow);
                    }
                using (var blade = Poly(10, -3.5f, 92, -3, 100, 0, 92, 3, 10, 3.5f)) { blade.Transform(m); Fill(blade, Color.FromArgb(255, 220, 226, 230), Color.FromArgb(255, 120, 128, 134), 0.45f); }
                using (var guard = Art.Rounded(new RectangleF(6, -10, 5, 20), 2)) { guard.Transform(m); Fill(guard, Palette.GoldBright, Palette.GoldDeep, 0.45f); }
                using (var grip = Art.Rounded(new RectangleF(-12, -2.5f, 18, 5), 2)) { grip.Transform(m); Fill(grip, Color.FromArgb(255, 90, 60, 40), Color.FromArgb(255, 50, 32, 22), 0.45f); }
                using (var pommel = Ellipse(-17, -4, 7, 8)) { pommel.Transform(m); Fill(pommel, Palette.GoldBright, Palette.GoldDeep, 0.45f); }
            }
        }

        /// <summary>A round shield seen face-on.</summary>
        public void Shield(PointF c, float size)
        {
            float r = size * K / 2;
            using (var p = new GraphicsPath())
            {
                p.AddPolygon(new[]
                {
                    new PointF(c.X - r, c.Y - r * 0.9f), new PointF(c.X + r, c.Y - r * 0.9f), new PointF(c.X + r, c.Y + r * 0.2f),
                    new PointF(c.X, c.Y + r * 1.1f), new PointF(c.X - r, c.Y + r * 0.2f),
                });
                Fill(p, ArmourTop, ArmourBottom, 0.6f);
            }
            using (var pen = new Pen(Palette.Gold, Px(0.6f))) G.DrawLine(pen, c.X, c.Y - r * 0.7f, c.X, c.Y + r * 0.8f);
        }

        /// <summary>A helmet seen from behind (for close-ups of gestures near the head).</summary>
        public void Helmet(PointF c, float size)
        {
            float r = size * K / 2;
            using (var p = Ellipse(c.X - r * 0.9f, c.Y - r, r * 1.8f, r * 2)) Fill(p, ArmourTop, ArmourBottom, 0.6f);
            using (var p = Ellipse(c.X - r * 2.4f, c.Y + r * 0.5f, r * 2.2f, r * 1.5f)) Fill(p, ArmourTop, ArmourBottom, 0.6f);
            using (var p = Ellipse(c.X + r * 0.2f, c.Y + r * 0.5f, r * 2.2f, r * 1.5f)) Fill(p, ArmourTop, ArmourBottom, 0.6f);
        }
    }

    /// <summary>Joint positions of a Sketch.Body figure (device points).</summary>
    sealed class Figure
    {
        readonly Sketch s;
        readonly float cx, top;
        public readonly float Scale;

        public Figure(Sketch s, float cx, float top, float scale) { this.s = s; this.cx = cx; this.top = top; Scale = scale; }

        /// <summary>Device pixels per figure unit.</summary>
        public float Unit => Scale * s.K;

        public PointF At(float x, float y) => s.P(cx + x * Scale, top + y * Scale);
        public PointF Shoulder(bool left) => At(left ? -16 : 16, 20);
        public PointF Hip(bool left) => At(left ? -17 : 17, 47);
        public PointF HeadSide(bool left) => At(left ? -12 : 12, 5);
        public PointF BehindHead(bool left) => At(left ? -8 : 8, -2);
        public PointF Overhead(bool left) => At(left ? -6 : 6, -16);
        public PointF Chest => At(0, 24);
    }
}

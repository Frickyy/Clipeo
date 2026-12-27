using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Clipeo
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(20, 22, 26), Card = Color.FromArgb(29, 32, 38),
            Field = Color.FromArgb(42, 46, 54), FieldHot = Color.FromArgb(56, 61, 72), Text = Color.FromArgb(236, 238, 242),
            Dim = Color.FromArgb(156, 163, 175), Accent = Color.FromArgb(255, 107, 74), AccentHot = Color.FromArgb(255, 128, 99),
            OnAccent = Color.FromArgb(28, 12, 8), Ok = Color.FromArgb(74, 201, 126);

        static readonly float dpi = GetDpi();
        public static readonly float Scale = dpi * Fit(Screen.PrimaryScreen.WorkingArea.Size);
        static float GetDpi() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }

        /// <summary>
        /// Cuanto hay que achicar todo para que la ventana de ajustes entre en la pantalla: 1 si ya entra. En una notebook de
        /// 1080p al 150 %, o en una pantalla de 768 de alto, "Aplicar cambios" quedaba fuera y no se podia cambiar nada.
        /// </summary>
        static float Fit(Size area)
        {
            Size edge = SystemInformation.FixedFrameBorderSize;
            float w = (area.Width - 2 * edge.Width) / (MainForm.BaseWidth * dpi);
            float h = (area.Height - 2 * edge.Height - SystemInformation.CaptionHeight) / (MainForm.BaseHeight * dpi);
            return Math.Max(0.5f, Math.Min(1, Math.Min(w, h)));
        }
        public static int S(int v) { return (int)Math.Round(v * Scale); }

        public static readonly Font Normal = NewFont("Segoe UI", 9.5f), Small = NewFont("Segoe UI", 8.5f),
            Bold = NewFont("Segoe UI Semibold", 10f), Big = NewFont("Segoe UI Semibold", 13f);
        public static Font NewFont(string name, float points) { return new Font(name, points * Scale / dpi); } // los DPI ya los suma Windows

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void FocusRing(Control c, Graphics g, float rad)
        {
            if (!c.Focused) return;
            using (var p = Round(new RectangleF(1, 1, c.Width - 3, c.Height - 3), rad))
            using (var pen = new Pen(Text, 1.5f)) g.DrawPath(pen, p);
        }
    }

    /// <summary>Base de los controles dibujados a mano.</summary>
    class Widget : Control
    {
        protected bool Hot;
        public event EventHandler Changed;

        public Widget()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Card; ForeColor = Theme.Text; Font = Theme.Normal; TabStop = true;
        }
        protected void RaiseChanged() { Invalidate(); if (Changed != null) Changed(this, EventArgs.Empty); }
        protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    }

    class Btn : Widget
    {
        public bool Primary;
        bool selected;
        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public Btn(string text) { Text = text; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.PushButton; }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool strong = (Primary || Selected) && Enabled;
            Color back = strong ? (Hot ? Theme.AccentHot : Theme.Accent) : (Hot && Enabled ? Theme.FieldHot : Theme.Field);
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(7), back);
            Theme.FocusRing(this, e.Graphics, Theme.S(7));
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, !Enabled ? Theme.Dim : strong ? Theme.OnAccent : Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Nombre de una seccion de la ventana. La que se ve va subrayada.</summary>
    class Tab : Btn
    {
        public Tab(string text) : base(text) { BackColor = Theme.Back; Font = Theme.Bold; AccessibleRole = AccessibleRole.PageTab; }

        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(0, 0, Width, Height - Theme.S(4)), Selected || Hot ? Theme.Text : Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            if (Selected) Theme.Fill(e.Graphics, new RectangleF(0, Height - Theme.S(3), Width - 1, Theme.S(3)), Theme.S(1), Theme.Accent);
            Theme.FocusRing(this, e.Graphics, Theme.S(7));
        }
    }

    class Toggle : Widget
    {
        bool on;
        public bool On { get { return on; } set { if (on != value) { on = value; RaiseChanged(); } } }

        public Toggle(string text) { Text = text; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.CheckButton; }
        protected override void OnClick(EventArgs e) { On = !On; base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) On = !On; base.OnKeyDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            int w = Theme.S(38), h = Theme.S(20), y = (Height - h) / 2, x = Width - w - 2;
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(0, 0, x - 6, Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            Theme.Fill(e.Graphics, new RectangleF(x, y, w, h), h / 2f, on ? Theme.Accent : (Hot ? Theme.FieldHot : Theme.Field));
            float d = h - Theme.S(6), kx = on ? x + w - d - Theme.S(3) : x + Theme.S(3);
            using (var b = new SolidBrush(on ? Theme.OnAccent : Theme.Dim)) e.Graphics.FillEllipse(b, kx, y + Theme.S(3), d, d);
            if (Focused)
                using (var p = Theme.Round(new RectangleF(x, y, w, h), h / 2f))
                using (var pen = new Pen(Theme.Text, 1.5f)) e.Graphics.DrawPath(pen, p);
        }
    }

    /// <summary>Deslizador por pasos: los valores no tienen que estar repartidos por igual.</summary>
    class Slider : Widget
    {
        readonly int[] steps;
        int value;
        public int Value { get { return value; } set { this.value = value; Invalidate(); } }

        public Slider(int[] steps) { this.steps = steps; value = steps[0]; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.Slider; }

        float Position
        {
            get
            {
                if (value <= steps[0]) return 0;
                for (int i = 1; i < steps.Length; i++)
                    if (value <= steps[i]) return (i - 1 + (value - steps[i - 1]) / (float)(steps[i] - steps[i - 1])) / (steps.Length - 1);
                return 1;
            }
        }

        int Pad { get { return Theme.S(9); } }

        void FromMouse(int x)
        {
            int i = (int)Math.Round((x - Pad) / (float)(Width - 2 * Pad) * (steps.Length - 1));
            Go(steps[Config.Clamp(i, 0, steps.Length - 1)]);
        }
        void Go(int v) { if (v != value) { value = v; RaiseChanged(); } }
        void Step(int dir)
        {
            if (dir > 0) { foreach (int s in steps) if (s > value) { Go(s); return; } }
            else for (int i = steps.Length - 1; i >= 0; i--) if (steps[i] < value) { Go(steps[i]); return; }
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) FromMouse(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) FromMouse(e.X); base.OnMouseMove(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Right) Step(1);
            if (e.KeyCode == Keys.Left) Step(-1);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float y = Height / 2f, w = Width - 2 * Pad, x = Pad + w * Position, t = Theme.S(4), r = Theme.S(8);
            Theme.Fill(e.Graphics, new RectangleF(Pad, y - t / 2, w, t), t / 2, Theme.FieldHot);
            if (x > Pad + t) Theme.Fill(e.Graphics, new RectangleF(Pad, y - t / 2, x - Pad, t), t / 2, Enabled ? Theme.Accent : Theme.Dim);
            using (var b = new SolidBrush(!Enabled ? Theme.Dim : Hot ? Theme.AccentHot : Theme.Accent)) e.Graphics.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            if (Focused) using (var pen = new Pen(Theme.Text, 1.5f)) e.Graphics.DrawEllipse(pen, x - r, y - r, 2 * r, 2 * r);
        }
    }

    class Drop : Widget
    {
        readonly List<KeyValuePair<string, object>> items = new List<KeyValuePair<string, object>>();
        int index;

        public Drop() { Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.ComboBox; }
        public void Add(string text, object value) { items.Add(new KeyValuePair<string, object>(text, value)); }
        public object Value
        {
            get { return items[index].Value; }
            set { for (int i = 0; i < items.Count; i++) if (items[i].Value.Equals(value)) { index = i; Invalidate(); return; } }
        }
        public bool Has(object v) { foreach (var o in items) if (o.Value.Equals(v)) return true; return false; }

        void Pick(int i) { if (i >= 0 && i < items.Count && i != index) { index = i; RaiseChanged(); } }

        protected override void OnClick(EventArgs e)
        {
            var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = Theme.Normal };
            int w = Width - 2; // mas ancho que el campo si algun nombre no cabe
            foreach (var o in items) w = Math.Max(w, TextRenderer.MeasureText(o.Key, Font).Width + Theme.S(40));
            for (int i = 0; i < items.Count; i++)
            {
                int k = i;
                var it = new ToolStripMenuItem(items[i].Key)
                {
                    ForeColor = i == index ? Theme.Accent : Theme.Text, AutoSize = false, Width = w, Height = Theme.S(28)
                };
                it.Click += delegate { Pick(k); };
                menu.Items.Add(it);
            }
            menu.Closed += delegate { if (IsHandleCreated) BeginInvoke((Action)menu.Dispose); };
            menu.Show(this, 0, Height + 2);
            base.OnClick(e);
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down) Pick(index + 1);
            if (e.KeyCode == Keys.Up) Pick(index - 1);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(6), Hot ? Theme.FieldHot : Theme.Field);
            Theme.FocusRing(this, e.Graphics, Theme.S(6));
            TextRenderer.DrawText(e.Graphics, items[index].Key, Font, new Rectangle(Theme.S(8), 0, Width - Theme.S(32), Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            float x = Width - Theme.S(17), y = Height / 2f, a = Theme.S(4);
            using (var pen = new Pen(Theme.Dim, 1.6f))
                e.Graphics.DrawLines(pen, new[] { new PointF(x - a, y - a / 2), new PointF(x, y + a / 2), new PointF(x + a, y - a / 2) });
        }
    }

    class DarkRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Theme.Field); }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            using (var b = new SolidBrush(e.Item.Selected && e.Item.Enabled ? Theme.FieldHot : Theme.Field))
                e.Graphics.FillRectangle(b, new Rectangle(Point.Empty, e.Item.Size));
        }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using (var p = new Pen(Theme.FieldHot)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }
    }

    /// <summary>Campo numerico con unidad.</summary>
    class NumBox : Widget
    {
        readonly TextBox box = new TextBox();
        readonly int min, max;
        readonly string unit;
        int value;

        public NumBox(int min, int max, string unit)
        {
            this.min = min; this.max = max; this.unit = unit;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            box.BorderStyle = BorderStyle.None; box.BackColor = Theme.Field; box.ForeColor = Theme.Text; box.Font = Theme.Normal;
            box.TextAlign = HorizontalAlignment.Right; box.MaxLength = 5;
            box.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (e.KeyChar == '\r') { Commit(); e.Handled = true; }
                else if (!char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)) e.Handled = true;
            };
            box.Leave += delegate { Commit(); };
            box.TextChanged += delegate
            {
                // Aplicar sobre la marcha lo que ya sea valido; el resto se corrige al salir del campo.
                int n;
                if (int.TryParse(box.Text, out n) && n != this.value && n >= this.min && n <= this.max) { this.value = n; RaiseChanged(); }
            };
            Controls.Add(box);
        }

        public int Value
        {
            get { return value; }
            set { this.value = value; if (box.Text != value.ToString()) box.Text = value.ToString(); }
        }

        public void Commit()
        {
            int n;
            if (!int.TryParse(box.Text, out n)) n = value;
            n = Config.Clamp(n, min, max);
            bool diff = n != value;
            Value = n;
            if (diff) RaiseChanged();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int unitWidth = TextRenderer.MeasureText(unit, Font).Width;
            box.SetBounds(Theme.S(6), (Height - box.PreferredHeight) / 2, Math.Max(10, Width - unitWidth - Theme.S(10)), box.PreferredHeight);
            base.OnLayout(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(6), Theme.Field);
            TextRenderer.DrawText(e.Graphics, unit, Font, new Rectangle(0, 0, Width - Theme.S(3), Height), Theme.Dim,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Haz clic y pulsa la combinacion nueva.</summary>
    class HotkeyBox : Widget
    {
        Keys key;
        bool listening;
        public event Action<bool> Listening;
        public Keys Key { get { return key; } set { key = value; Invalidate(); } }

        public HotkeyBox() { Cursor = Cursors.Hand; }

        void Listen(bool v)
        {
            if (listening == v) return;
            listening = v;
            Invalidate();
            if (Listening != null) Listening(v);
        }
        protected override void OnClick(EventArgs e) { Listen(true); base.OnClick(e); }
        protected override void OnLostFocus(EventArgs e) { Listen(false); base.OnLostFocus(e); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            Keys c = k & Keys.KeyCode;
            if (!listening)
            {
                if (c == Keys.Space || c == Keys.Enter) { Listen(true); return true; }
                return base.ProcessCmdKey(ref m, k);
            }
            if (c == Keys.ControlKey || c == Keys.ShiftKey || c == Keys.Menu || c == Keys.LWin || c == Keys.RWin) return true;
            if (k == Keys.Escape) { Listen(false); return true; }
            // Una letra o numero sin modificador dejaria esa tecla inutilizada en todo Windows.
            bool mods = (k & (Keys.Control | Keys.Alt)) != 0;
            bool free = c >= Keys.F1 && c <= Keys.F24 || c == Keys.Pause || c == Keys.Scroll || c == Keys.Insert || c == Keys.Home || c == Keys.End;
            if (!mods && !free) return true;
            key = k;
            Listen(false);
            RaiseChanged();
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(6), Hot || listening ? Theme.FieldHot : Theme.Field);
            Theme.FocusRing(this, e.Graphics, Theme.S(6));
            TextRenderer.DrawText(e.Graphics, listening ? L.T("Apretá las teclas…", "Press the keys…") : Config.HotkeyText(key), Font, ClientRectangle,
                listening ? Theme.Accent : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    class Card : Panel
    {
        readonly string title;
        public Card(string title) { this.title = title; DoubleBuffered = true; BackColor = Theme.Back; }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Theme.S(10), Theme.Card);
            if (title != null) TextRenderer.DrawText(e.Graphics, title, Theme.Bold, new Point(Theme.S(11), Theme.S(10)), Theme.Text);
        }
    }
}

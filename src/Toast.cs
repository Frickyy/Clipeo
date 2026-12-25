using System;
using System.Drawing;
using System.IO;
using System.Media;
using System.Windows.Forms;

namespace Clipeo
{
    /// <summary>Aviso breve que no roba el foco al juego y no aparece en los clips.</summary>
    class Toast : Form
    {
        readonly string title, detail;
        readonly bool ok;
        static Toast last;

        Toast(string title, string detail, bool ok)
        {
            this.title = title; this.detail = detail; this.ok = ok;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Card; DoubleBuffered = true;
            // Un error largo cortado con puntos suspensivos no dice que hacer: se le dan hasta tres renglones.
            Size text = TextRenderer.MeasureText(detail, Theme.Small, new Size(Theme.S(304), 0), Wrap);
            int line = TextRenderer.MeasureText("X", Theme.Small).Height;
            Size = new Size(Theme.S(330), Theme.S(62) + line * Math.Max(0, Math.Min(3, (int)Math.Round(text.Height / (double)line)) - 1));
            var b = Screen.FromPoint(Cursor.Position).Bounds;
            Location = new Point(b.Right - Width - Theme.S(20), b.Top + Theme.S(20));
        }

        const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            // NOACTIVATE, TOOLWINDOW, TRANSPARENT (no recibe clics), TOPMOST
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x8; return p; }
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            Native.SetWindowDisplayAffinity(Handle, 0x11); // excluido de la captura
            base.OnHandleCreated(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            using (var b = new SolidBrush(ok ? Theme.Ok : Theme.Accent)) e.Graphics.FillRectangle(b, 0, 0, Theme.S(4), Height);
            var f = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            int x = Theme.S(16), w = Width - Theme.S(26);
            TextRenderer.DrawText(e.Graphics, title, Theme.Bold, new Rectangle(x, Theme.S(10), w, Theme.S(22)), Theme.Text, f);
            TextRenderer.DrawText(e.Graphics, detail, Theme.Small, new Rectangle(x, Theme.S(33), w, Height - Theme.S(42)), Theme.Dim, Wrap);
        }

        public static void Show(string title, string detail, bool ok, bool sound)
        {
            if (last != null && !last.IsDisposed) last.Dispose();
            var t = last = new Toast(title, detail, ok);
            var timer = new Timer { Interval = ok ? 2500 : 5000 };
            timer.Tick += delegate { timer.Dispose(); t.Dispose(); };
            timer.Start();
            t.Show();
            if (sound) Beep(ok);
        }

        static void Beep(bool ok)
        {
            const int rate = 22050;
            int n = rate / 4;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0x46464952); w.Write(36 + n * 2); w.Write(0x45564157); w.Write(0x20746D66); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(0x61746164); w.Write(n * 2);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate, part = i < n / 2 ? t : t - 0.125;
                double hz = ok ? (i < n / 2 ? 880 : 1320) : (i < n / 2 ? 440 : 330);
                w.Write((short)(6000 * Math.Min(1, part * 400) * Math.Exp(-part * 22) * Math.Sin(2 * Math.PI * hz * t)));
            }
            ms.Position = 0;
            try { new SoundPlayer(ms).Play(); } catch { }
        }
    }
}

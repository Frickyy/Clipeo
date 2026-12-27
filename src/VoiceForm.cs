using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Clipeo
{
    /// <summary>Pide decir cada frase tres veces y guarda la huella de la voz.</summary>
    class VoiceForm : Form
    {
        const int Times = 3;

        readonly Label title = new Label(), phrase = new Label(), info = new Label();
        readonly Btn skip = new Btn(L.T("Saltar esta frase", "Skip this phrase")), cancel = new Btn(L.T("Cancelar", "Cancel"));
        readonly Timer timer = new Timer { Interval = 250 };
        readonly Dictionary<string, List<float[]>> samples = new Dictionary<string, List<float[]>>();
        readonly AudioCapture mic;
        readonly VoiceListener listener;
        SpeakerModel model;
        int index, count, quiet;
        bool started, finished;

        static int S(int v) { return Theme.S(v); }

        public VoiceForm(string device, Icon icon)
        {
            Text = L.T("Enseñar mi voz", "Teach my voice"); Icon = icon;
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Normal;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(S(460), S(250));
            foreach (var l in new[] { title, phrase, info }) { l.TextAlign = ContentAlignment.MiddleCenter; l.UseMnemonic = false; Controls.Add(l); }
            title.SetBounds(S(20), S(20), S(420), S(28)); title.ForeColor = Theme.Dim;
            phrase.SetBounds(S(20), S(56), S(420), S(48)); phrase.Font = Theme.NewFont("Segoe UI Semibold", 20f); phrase.ForeColor = Theme.Accent;
            info.SetBounds(S(20), S(112), S(420), S(60)); info.ForeColor = Theme.Dim;
            skip.SetBounds(S(82), S(192), S(160), S(36)); cancel.SetBounds(S(254), S(192), S(124), S(36));
            foreach (var b in new[] { skip, cancel }) { b.BackColor = Theme.Back; Controls.Add(b); }
            skip.Click += delegate { if (started && !finished) Next(); };
            cancel.Click += delegate { Close(); };

            string keys = string.Join(",", VoiceListener.Keys);
            listener = new VoiceListener(keys, (key, pcm) =>
            {
                try { BeginInvoke((Action)delegate { Heard(key, pcm); }); }
                catch (InvalidOperationException) { } // ventana ya cerrada
            }) { Gap = Clock.Second / 2 };
            mic = new AudioCapture(false, device) { Keep = false, Heard = listener.Feed };
            mic.Start();
            timer.Tick += delegate { Tick(); };
            timer.Start();
            ShowStep(L.T("Preparando el micrófono…", "Getting the microphone ready…"));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            int on = 1;
            Native.DwmSetWindowAttribute(Handle, 20, ref on, 4);
            base.OnHandleCreated(e);
        }

        void Tick()
        {
            if (finished) return;
            if (listener.Problem != null) { Fail(listener.Problem); return; }
            if (!started && listener.Ready)
            {
                try { model = new SpeakerModel(SpeakerModel.FilePath); }
                catch (Exception e) { Fail(L.T("No se pudo cargar voz.onnx: ", "Could not load voz.onnx: ") + e.Message); return; }
                started = true;
                ShowStep(L.T("Hablá como cuando jugás, con una pausa entre cada vez.", "Talk the way you do while playing, with a pause each time."));
            }
            // 10 segundos sin entender nada
            if (started && ++quiet == 40) info.Text = L.T("No te entendí. Decila sola y un poco más clara, o saltá esta frase.", "I didn't get that. Say only the phrase, a bit clearer, or skip it.");
        }

        void Fail(string text) { finished = true; title.Text = L.T("No se puede continuar", "Cannot continue"); phrase.Text = ""; info.Text = text; skip.Enabled = false; cancel.Text = L.T("Cerrar", "Close"); }

        void ShowStep(string text)
        {
            title.Text = L.T("Decí esta frase (", "Say this phrase (") + (count + 1) + L.T(" de ", " of ") + Times + L.T(")   ·   frase ", ")   ·   phrase ") + (index + 1) + L.T(" de ", " of ") + VoiceListener.Keys.Length;
            phrase.Text = VoiceListener.Names[index];
            info.Text = text;
            quiet = 0;
        }

        void Heard(string key, short[] pcm)
        {
            if (!started || finished) return;
            string want = VoiceListener.Keys[index];
            if (key != want) { ShowStep(L.T("Entendí «" + VoiceListener.NameOf(key) + "». Probá de nuevo.", "I heard “" + VoiceListener.NameOf(key) + "”. Try again.")); return; }
            float[] print;
            try { print = model.Embed(pcm); }
            catch (Exception e) { Fail(e.Message); return; }
            if (print == null) { ShowStep(L.T("Fue muy corta. Probá de nuevo.", "That was too short. Try again.")); return; }
            if (!samples.ContainsKey(want)) samples[want] = new List<float[]>();
            samples[want].Add(print);
            if (++count == Times) Next(); else ShowStep(L.T("Bien. Otra vez.", "Good. Once more."));
        }

        void Next()
        {
            count = 0;
            if (++index < VoiceListener.Keys.Length) { ShowStep(L.T("Bien. Ahora esta otra.", "Good. Now this one.")); return; }
            index--;
            if (samples.Count == 0) { Fail(L.T("No quedó ninguna frase grabada.", "No phrase was recorded.")); return; }
            finished = true;
            try { VoiceProfile.Build(samples).Save(); }
            catch (Exception e) { Fail(L.T("No se pudo guardar: ", "Could not save: ") + e.Message); return; }
            DialogResult = DialogResult.OK; // cierra la ventana
        }

        protected override void Dispose(bool d)
        {
            if (d)
            {
                timer.Dispose();
                mic.Heard = null;
                listener.Dispose();
                mic.Stop();
                if (model != null) model.Dispose();
                phrase.Font.Dispose();
            }
            base.Dispose(d);
        }
    }
}

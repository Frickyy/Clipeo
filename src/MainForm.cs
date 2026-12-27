using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Clipeo
{
    /// <summary>Ventana de ajustes. Solo existe mientras esta abierta; al cerrarla se libera todo.</summary>
    class MainForm : Form
    {
        readonly App app;
        Config cfg;
        bool loading;

        readonly Tab[] tabs = { new Tab(L.T("Grabación", "Recording")), new Tab(L.T("Clips automáticos y voz", "Auto clips and voice")) };
        readonly Panel[] pages = { new Panel(), new Panel() };
        readonly Btn save = new Btn("") { Primary = true, Font = Theme.Big };
        readonly Btn pause = new Btn(""), last = new Btn(L.T("Ver último clip", "View last clip")), apply = new Btn(L.T("Aplicar cambios", "Apply changes")) { Primary = true };
        readonly Label status = new Label(), buffer = new Label(), estimate = new Label(), folder = new Label(), note = new Label(),
            secText = new Label();
        readonly Slider secSlider = new Slider(new[] { 15, 30, 45, 60, 90, 120, 180, 300, 600, 900, 1200, 1800 });
        readonly NumBox secBox = new NumBox(Config.MinSeconds, Config.MaxSeconds, "s");
        readonly Slider rateSlider = new Slider(new[] { 2, 4, 6, 8, 10, 12, 15, 20, 25, 30, 40, 50, 60, 80, 100, 150 });
        readonly NumBox rateBox = new NumBox(Config.MinMbps, Config.MaxMbps, "Mbps");
        static readonly int[] VolumeSteps = { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 170, 180, 190, 200 };
        readonly Slider pcSlider = new Slider(VolumeSteps) { AccessibleName = L.T("Volumen del PC", "PC volume") }, micSlider = new Slider(VolumeSteps) { AccessibleName = L.T("Volumen del micrófono", "Microphone volume") };
        readonly NumBox pcVolume = new NumBox(0, Config.MaxVolume, "%"), micVolume = new NumBox(0, Config.MaxVolume, "%");
        readonly Btn[] presets = { new Btn(L.T("Baja", "Low")), new Btn(L.T("Media", "Medium")), new Btn(L.T("Alta", "High")), new Btn("Ultra") };
        static readonly int[,] PresetValues = { { 720, 30, 5 }, { 1080, 60, 12 }, { 0, 60, 25 }, { 0, 60, 50 } }; // altura, fps, Mbps
        readonly Drop language = new Drop(), res = new Drop(), fps = new Drop(), codec = new Drop(), aac = new Drop(), monitor = new Drop(),
            pcDevice = new Drop(), micDevice = new Drop();
        readonly Toggle pcAudio = new Toggle("") { AccessibleName = L.T("Audio del PC", "PC audio") }, mic = new Toggle("") { AccessibleName = L.T("Micrófono", "Microphone") }, cursor = new Toggle(L.T("Mostrar el cursor", "Show cursor")),
            games = new Toggle(L.T("Solo en juegos", "Only in games")), sound = new Toggle(L.T("Sonido al guardar", "Sound on save")),
            auto = new Toggle(L.T("Iniciar con Windows", "Start with Windows"));
        readonly Toggle autoClip = new Toggle("") { AccessibleName = L.T("Clips automáticos en Counter-Strike 2", "Automatic clips in Counter-Strike 2") };
        readonly Btn[] plays = { new Btn("Ace"), new Btn("4K"), new Btn("3K"), new Btn("Clutch"), new Btn("One tap"), new Btn(L.T("Cuchillo", "Knife")), new Btn("Zeus") };
        static readonly string[] PlayKeys = { "ace", "4k", "3k", "clutch", "onetap", "cuchillo", "zeus" };
        readonly NumBox before = new NumBox(0, 30, L.T("s antes", "s before")), after = new NumBox(0, 30, L.T("s después", "s after"));
        readonly Label cs2Status = new Label(), rocketStatus = new Label();
        readonly Toggle rocketClip = new Toggle("") { AccessibleName = L.T("Clips automáticos en Rocket League", "Automatic clips in Rocket League") };
        readonly Btn[] rocketPlays = { new Btn(L.T("Gol", "Goal")), new Btn("Hat-trick"), new Btn(L.T("Tiempo extra", "Overtime")), new Btn(L.T("Asistencia", "Assist")), new Btn(L.T("Atajada", "Save")), new Btn(L.T("Atajada épica", "Epic save")), new Btn(L.T("Demolición", "Demolition")) };
        static readonly string[] RocketKeys = { "gol", "hattrick", "extra", "asistencia", "atajada", "epica", "demolicion" };
        readonly string[] RocketHelp = { L.T("Todos tus goles", "All your goals"), L.T("Tu tercer gol del partido", "Your third goal of the match"), L.T("Tu gol en el tiempo extra, el que define el partido", "Your overtime goal, the one that decides the match"), L.T("Tu pase que termina en gol de un compañero", "Your pass that ends in a teammate's goal"),
            L.T("Todas tus atajadas: puede haber muchas por partido", "All your saves: there can be many per match"), L.T("La que saca una pelota que ya entraba", "The one that stops a ball that was going in"), L.T("Cuando destruís a un rival: puede haber muchas por partido", "When you demolish an opponent: there can be many per match") };
        readonly NumBox rocketBefore = new NumBox(1, 30, L.T("s antes", "s before")), rocketAfter = new NumBox(0, 30, L.T("s después", "s after"));
        readonly Toggle voice = new Toggle("") { AccessibleName = L.T("Clips por voz", "Voice clips") };
        readonly Btn[] phrases = Array.ConvertAll(VoiceListener.Names, n => new Btn(L.T("«" + n + "»", "“" + n + "”")));
        readonly Btn onlyMe = new Btn(L.T("Solo mi voz", "Only my voice")), teach = new Btn(L.T("Enseñar", "Teach"));
        readonly Label voiceStatus = new Label();
        readonly HotkeyBox hotkey = new HotkeyBox();
        readonly ToolTip tips = new ToolTip();
        readonly Timer timer = new Timer { Interval = 500 };

        public const int BaseWidth = 820, BaseHeight = 622; // sin escalar
        static int S(int v) { return Theme.S(v); }

        public MainForm(App app)
        {
            this.app = app;
            Text = "Clipeo";
            Icon = app.AppIcon;
            BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Normal;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            ClientSize = new Size(S(BaseWidth), S(BaseHeight));
            Place();
            Build();
            LoadConfig();
            timer.Tick += delegate { RefreshStatus(); };
            timer.Start();
            app.StateChanged += RefreshStatus;
            RefreshStatus();
        }

        /// <summary>En la pantalla donde esta el mouse; si ahi no entra, en la principal, donde siempre entra.</summary>
        void Place()
        {
            Rectangle a = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Width > a.Width || Height > a.Height) a = Screen.PrimaryScreen.WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(a.X + Math.Max(0, (a.Width - Width) / 2), a.Y + Math.Max(0, (a.Height - Height) / 2));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            int on = 1;
            Native.DwmSetWindowAttribute(Handle, 20, ref on, 4); // barra de titulo oscura
            base.OnHandleCreated(e);
        }

        /// <summary>Cerrar con cambios sin aplicar los perdia sin decir nada.</summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                CommitNumbers();
                if (apply.Enabled)
                {
                    var answer = MessageBox.Show(this, L.T("Cambiaste ajustes y todavía no los aplicaste. ¿Aplicarlos antes de cerrar?", "You changed settings but have not applied them yet. Apply them before closing?")
                        + (app.Config.NeedsRestart(cfg) ? "\n\n" + L.T("Al aplicar, el búfer actual se vacía y empieza de nuevo.", "Applying empties the current buffer and starts over.") : ""),
                        "Clipeo", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (answer == DialogResult.Yes) Apply();
                    e.Cancel = answer == DialogResult.Cancel || answer == DialogResult.Yes && apply.Enabled; // si algo fallo, la nota dice que
                }
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (e.CloseReason == CloseReason.UserClosing) app.WindowClosed();
        }

        protected override void Dispose(bool d)
        {
            if (d) { timer.Dispose(); tips.Dispose(); app.StateChanged -= RefreshStatus; }
            base.Dispose(d);
        }

        static void Put(Control parent, Control c, int x, int y, int w, int h) { c.SetBounds(S(x), S(y), S(w), S(h)); parent.Controls.Add(c); }
        static void Lbl(Control parent, string t, int x, int y, int w)
        {
            Put(parent, new Label { Text = t, ForeColor = Theme.Dim, BackColor = Theme.Card, TextAlign = ContentAlignment.MiddleLeft }, x - 3, y, w, 30);
        }

        /// <summary>Los segundos que se agregan a cada jugada, escritos como una frase, y algo que conviene saber de ese juego.</summary>
        static void Margins(Card card, NumBox before, NumBox after, string hint)
        {
            Lbl(card, L.T("Empieza", "Starts"), 14, 86, 62); Put(card, before, 74, 86, 98, 30);
            Lbl(card, L.T("y termina", "and ends"), 184, 86, 68); Put(card, after, 250, 86, 102, 30);
            Lbl(card, L.T("de la jugada", "the play"), 364, 86, 100);
            Put(card, new Label { Text = hint, ForeColor = Theme.Dim, BackColor = Theme.Card, TextAlign = ContentAlignment.MiddleRight }, 474, 86, 303, 30);
        }

        void ShowPage(int k)
        {
            for (int i = 0; i < pages.Length; i++) { tabs[i].Selected = i == k; pages[i].Visible = i == k; }
        }

        void Build()
        {
            foreach (var l in new[] { status, buffer, estimate, folder, note, secText, cs2Status, rocketStatus, voiceStatus })
            {
                l.BackColor = Theme.Card; l.ForeColor = Theme.Dim; l.AutoEllipsis = true; l.UseMnemonic = false;
                l.TextAlign = ContentAlignment.MiddleLeft;
            }

            // ---- Cabecera ----
            var top = new Card(null);
            Put(this, top, 16, 16, 788, 84);
            Put(top, save, 16, 16, 330, 52);
            status.Font = Theme.Bold;
            Put(top, status, 364, 16, 280, 26);
            Put(top, buffer, 364, 42, 280, 26);
            Put(top, pause, 656, 10, 116, 30);
            Put(top, last, 656, 44, 116, 30);

            // ---- Secciones ----
            Put(this, tabs[0], 16, 107, 106, 34);
            Put(this, tabs[1], 130, 107, 196, 34);
            Put(this, new Panel { BackColor = Theme.Field }, 16, 140, 788, 1);
            for (int i = 0; i < pages.Length; i++)
            {
                int k = i;
                Put(this, pages[i], 16, 150, 788, 408);
                tabs[i].Click += delegate { ShowPage(k); };
            }
            var tongue = new Label { Text = L.T("Idioma", "Language"), ForeColor = Theme.Dim, BackColor = Theme.Back, TextAlign = ContentAlignment.MiddleRight };
            Put(this, tongue, 560, 106, 114, 28);
            Put(this, language, 682, 106, 122, 28);
            language.Add("Español", "es"); language.Add("English", "en");
            ShowPage(0);
            Panel rec = pages[0], clips = pages[1];

            // ---- Duracion ----
            var dur = new Card(L.T("Cuánto tiempo hacia atrás", "How far back"));
            Put(rec, dur, 0, 0, 388, 106);
            Put(dur, secSlider, 6, 38, 278, 30);
            Put(dur, secBox, 296, 38, 78, 30);
            Put(dur, secText, 11, 70, 362, 24);

            // ---- Calidad ----
            var q = new Card(L.T("Calidad", "Quality"));
            Put(rec, q, 0, 118, 388, 290);
            for (int i = 0; i < 4; i++) Put(q, presets[i], 14 + i * 91, 40, 87, 32);
            Lbl(q, L.T("Resolución", "Resolution"), 14, 84, 100); Put(q, res, 120, 84, 254, 30);
            Lbl(q, "FPS", 14, 120, 100); Put(q, fps, 120, 120, 254, 30);
            Lbl(q, L.T("Bits de video", "Video bitrate"), 14, 156, 100); Put(q, rateSlider, 112, 156, 166, 30); Put(q, rateBox, 286, 156, 88, 30);
            Lbl(q, L.T("Códec", "Codec"), 14, 192, 100); Put(q, codec, 120, 192, 254, 30);
            Lbl(q, L.T("Bits de audio", "Audio bitrate"), 14, 228, 100); Put(q, aac, 120, 228, 254, 30);
            estimate.Font = Theme.Small;
            Put(q, estimate, 11, 262, 366, 22);

            // ---- Captura ----
            var cap = new Card(L.T("Qué se graba", "What gets recorded"));
            Put(rec, cap, 400, 0, 388, 246);
            Lbl(cap, "Monitor", 14, 38, 90); Put(cap, monitor, 120, 38, 254, 30);
            Lbl(cap, L.T("Audio del PC", "PC audio"), 14, 74, 100); Put(cap, pcDevice, 120, 74, 206, 30); Put(cap, pcAudio, 332, 74, 42, 30);
            Lbl(cap, L.T("Volumen", "Volume"), 14, 106, 100); Put(cap, pcSlider, 112, 106, 180, 30); Put(cap, pcVolume, 304, 106, 70, 28);
            Lbl(cap, L.T("Micrófono", "Microphone"), 14, 142, 100); Put(cap, micDevice, 120, 142, 206, 30); Put(cap, mic, 332, 142, 42, 30);
            Lbl(cap, L.T("Volumen", "Volume"), 14, 174, 100); Put(cap, micSlider, 112, 174, 180, 30); Put(cap, micVolume, 304, 174, 70, 28);
            Put(cap, cursor, 14, 208, 170, 30);
            Put(cap, games, 204, 208, 170, 30);

            // ---- General ----
            var gen = new Card("General");
            Put(rec, gen, 400, 258, 388, 150);
            var change = new Btn(L.T("Cambiar", "Change")); var open = new Btn(L.T("Abrir", "Open"));
            Lbl(gen, L.T("Atajo", "Hotkey"), 14, 38, 90); Put(gen, hotkey, 120, 38, 254, 30);
            Put(gen, folder, 11, 74, 198, 30); Put(gen, change, 216, 74, 82, 30); Put(gen, open, 304, 74, 70, 30);
            Put(gen, sound, 14, 110, 172, 30);
            Put(gen, auto, 202, 110, 172, 30);

            // ---- Jugadas de CS2 ----
            var cs = new Card("Counter-Strike 2");
            Put(clips, cs, 0, 0, 788, 128);
            cs2Status.TextAlign = ContentAlignment.MiddleRight;
            Put(cs, cs2Status, 330, 8, 396, 26);
            Put(cs, autoClip, 732, 6, 42, 30);
            for (int i = 0; i < plays.Length; i++) Put(cs, plays[i], 14 + i * 109, 44, 104, 32);
            Margins(cs, before, after, L.T("Un solo clip por ronda, con todas tus kills", "One clip per round, with all your kills"));

            // ---- Jugadas de Rocket League ----
            var rl = new Card("Rocket League");
            Put(clips, rl, 0, 140, 788, 128);
            rocketStatus.TextAlign = ContentAlignment.MiddleRight;
            Put(rl, rocketStatus, 330, 8, 396, 26);
            Put(rl, rocketClip, 732, 6, 42, 30);
            tips.SetToolTip(rocketClip, L.T("Activa los avisos del juego en su archivo TAStatsAPI.ini.", "Turns on the game's events in its TAStatsAPI.ini file."));
            for (int i = 0; i < rocketPlays.Length; i++) { Put(rl, rocketPlays[i], 14 + i * 109, 44, 104, 32); tips.SetToolTip(rocketPlays[i], RocketHelp[i]); }
            Margins(rl, rocketBefore, rocketAfter, L.T("Solo en partidas en línea", "Online matches only"));

            // ---- Voz ----
            var vo = new Card(L.T("Guardar un clip al decir una frase", "Save a clip by saying a phrase"));
            Put(clips, vo, 0, 280, 788, 128);
            voiceStatus.TextAlign = ContentAlignment.MiddleRight;
            Put(vo, voiceStatus, 330, 8, 396, 26);
            Put(vo, voice, 732, 6, 42, 30);
            for (int i = 0; i < phrases.Length; i++) Put(vo, phrases[i], 14 + i * 153, 44, 148, 32);
            Put(vo, onlyMe, 14, 85, 148, 32);
            Put(vo, teach, 167, 85, 148, 32);
            Lbl(vo, L.T("Con «Solo mi voz» ignora a los demás. Antes hay que enseñarle la tuya.", "With “Only my voice” it ignores everyone else. Teach it yours first."), 330, 86, 444);

            // ---- Pie ----
            note.BackColor = Theme.Back;
            Put(this, note, 18, 570, 366, 36);
            var donate = new Label { Text = L.T("Donar", "Donate"), ForeColor = Theme.Dim, BackColor = Theme.Back, TextAlign = ContentAlignment.MiddleRight };
            Put(this, donate, 384, 570, 56, 36);
            Donate("Cafecito", "https://cafecito.app/Fricky", 446, 94);
            Donate("Ko-fi", "https://ko-fi.com/Frickyy", 546, 72);
            apply.BackColor = Theme.Back;
            Put(this, apply, 634, 570, 170, 36);

            // ---- Opciones ----
            foreach (int f in new[] { 30, 60, 90, 120, 144 }) fps.Add(f + " fps", f);
            if (!fps.Has(app.Config.Fps)) fps.Add(app.Config.Fps + " fps", app.Config.Fps);
            codec.Add(L.T("H.264 (más compatible)", "H.264 (most compatible)"), "h264");
            codec.Add(L.T("HEVC (puede pedir una extensión)", "HEVC (may need an extension)"), "hevc");
            foreach (int k in new[] { 96, 128, 160, 192, 256, 320 }) aac.Add(k + " kbps", k);
            if (!aac.Has(app.Config.AudioKbps)) aac.Add(app.Config.AudioKbps + " kbps", app.Config.AudioKbps);
            monitor.Add(L.T("Principal", "Main"), "");
            int n = 1;
            foreach (var m in MonitorInfo.All())
            {
                monitor.Add(L.T("Pantalla ", "Display ") + n++ + " (" + m.Width + "×" + m.Height + ")", m.Id);
                sizes[m.Id] = new Size(m.Width, m.Height);
                if (m.IsPrimary) sizes[""] = sizes[m.Id];
            }
            if (!monitor.Has(app.Config.Monitor)) monitor.Add(L.T("Pantalla desconectada", "Disconnected display"), app.Config.Monitor);
            FillDevices(pcDevice, true, app.Config.PcDevice);
            FillDevices(micDevice, false, app.Config.MicDevice);
            res.Add(L.T("Nativa del monitor", "Monitor's native"), 0);
            foreach (int h in new[] { 2160, 1440, 1080, 900, 720, 480 }) res.Add(h + "p", h);
            if (!res.Has(app.Config.Height)) res.Add(app.Config.Height + "p", app.Config.Height);

            // ---- Eventos ----
            save.Click += delegate { app.SaveClip(); };
            pause.Click += delegate { app.TogglePause(); };
            last.Click += delegate { app.ShowLastClip(); };
            apply.Click += delegate { Apply(); };
            secSlider.Changed += delegate { secBox.Value = secSlider.Value; Edited(); };
            secBox.Changed += delegate { secSlider.Value = secBox.Value; Edited(); };
            rateSlider.Changed += delegate { rateBox.Value = rateSlider.Value; Edited(); };
            rateBox.Changed += delegate { rateSlider.Value = rateBox.Value; Edited(); };
            pcSlider.Changed += delegate { pcVolume.Value = pcSlider.Value; Edited(); };
            pcVolume.Changed += delegate { pcSlider.Value = pcVolume.Value; Edited(); };
            micSlider.Changed += delegate { micVolume.Value = micSlider.Value; Edited(); };
            micVolume.Changed += delegate { micSlider.Value = micVolume.Value; Edited(); };
            foreach (var w in new Widget[] { language, res, fps, codec, aac, monitor, pcDevice, micDevice, pcAudio, mic, cursor, games, sound, hotkey, auto, autoClip, before, after, rocketClip, rocketBefore, rocketAfter, voice })
                w.Changed += delegate { Edited(); };
            for (int i = 0; i < 4; i++)
            {
                int k = i;
                presets[i].Click += delegate
                {
                    res.Value = PresetValues[k, 0]; fps.Value = PresetValues[k, 1];
                    rateBox.Value = rateSlider.Value = PresetValues[k, 2];
                    Edited();
                };
            }
            foreach (var group in new[] { plays, rocketPlays, phrases })
                foreach (var p in group) { var b = p; b.Click += delegate { b.Selected = !b.Selected; Edited(); }; }
            onlyMe.Click += delegate
            {
                if (!onlyMe.Selected && !VoiceProfile.Exists && !Teach()) return; // sin huella no hay con que comparar
                onlyMe.Selected = !onlyMe.Selected;
                Edited();
            };
            teach.Click += delegate { Teach(); };
            hotkey.Listening += app.SuspendHotkey;
            change.Click += delegate
            {
                using (var d = new FolderBrowserDialog { Description = L.T("Carpeta donde guardar los clips", "Folder for your clips"), SelectedPath = cfg.Folder })
                    if (d.ShowDialog(this) == DialogResult.OK) { cfg.Folder = d.SelectedPath; folder.Text = cfg.Folder; Edited(); }
            };
            open.Click += delegate { app.OpenFolder(); };
        }

        void Donate(string name, string url, int x, int w)
        {
            var b = new Btn(name) { BackColor = Theme.Back, AccessibleName = L.T("Donar con ", "Donate with ") + name };
            Put(this, b, x, 570, w, 36);
            tips.SetToolTip(b, L.T("Apoyar Clipeo: abre " + url.Substring(8) + " en el navegador", "Support Clipeo: opens " + url.Substring(8) + " in your browser"));
            b.Click += delegate
            {
                try { using (System.Diagnostics.Process.Start(url)) { } }
                catch (Exception) { note.ForeColor = Theme.Accent; note.Text = L.T("No pude abrir ", "Could not open ") + url.Substring(8); }
            };
        }

        static void FillDevices(Drop d, bool outputs, string current)
        {
            d.Add(L.T("Predeterminado", "Default"), "");
            foreach (var a in AudioDevice.All(outputs)) d.Add(a.Name, a.Id);
            if (!d.Has(current)) d.Add(L.T("Dispositivo desconectado", "Disconnected device"), current);
        }

        void LoadConfig()
        {
            loading = true;
            cfg = app.Config.Clone();
            secBox.Value = secSlider.Value = cfg.Seconds;
            rateBox.Value = rateSlider.Value = cfg.Mbps;
            language.Value = L.Code;
            res.Value = cfg.Height; fps.Value = cfg.Fps; codec.Value = cfg.Codec; aac.Value = cfg.AudioKbps; monitor.Value = cfg.Monitor;
            pcDevice.Value = cfg.PcDevice; micDevice.Value = cfg.MicDevice;
            pcVolume.Value = pcSlider.Value = cfg.PcVolume; micVolume.Value = micSlider.Value = cfg.MicVolume;
            pcAudio.On = cfg.PcAudio; mic.On = cfg.Mic; cursor.On = cfg.Cursor; games.On = cfg.GameOnly; sound.On = cfg.Sound;
            auto.On = Config.AutoStart;
            autoClip.On = cfg.AutoClip; before.Value = cfg.Before; after.Value = cfg.After;
            Choose(plays, PlayKeys, cfg.Plays);
            rocketClip.On = cfg.RocketClip; rocketBefore.Value = cfg.RocketBefore; rocketAfter.Value = cfg.RocketAfter;
            Choose(rocketPlays, RocketKeys, cfg.RocketWanted);
            voice.On = cfg.Voice; onlyMe.Selected = cfg.OnlyMe;
            Choose(phrases, VoiceListener.Keys, cfg.Phrases);
            hotkey.Key = cfg.Hotkey;
            folder.Text = cfg.Folder;
            loading = false;
            Edited();
            apply.Enabled = false;
        }

        static void Choose(Btn[] options, string[] keys, string chosen)
        {
            for (int i = 0; i < options.Length; i++) options[i].Selected = Array.IndexOf(chosen.Split(','), keys[i]) >= 0;
        }

        /// <summary>Las opciones marcadas, separadas por comas. Solo se pueden tocar si esa funcion esta encendida.</summary>
        static string Chosen(Btn[] options, string[] keys, bool enabled)
        {
            var on = new List<string>();
            for (int i = 0; i < options.Length; i++) { if (options[i].Selected) on.Add(keys[i]); options[i].Enabled = enabled; }
            return string.Join(",", on.ToArray());
        }

        void Edited()
        {
            if (loading) return;
            cfg.Seconds = secBox.Value; cfg.Mbps = rateBox.Value;
            cfg.Height = (int)res.Value; cfg.Fps = (int)fps.Value; cfg.Codec = (string)codec.Value;
            cfg.AudioKbps = (int)aac.Value; cfg.Monitor = (string)monitor.Value;
            cfg.PcDevice = (string)pcDevice.Value; cfg.MicDevice = (string)micDevice.Value;
            cfg.PcAudio = pcAudio.On; cfg.Mic = mic.On; cfg.Cursor = cursor.On; cfg.GameOnly = games.On; cfg.Sound = sound.On;
            cfg.PcVolume = pcVolume.Value; cfg.MicVolume = micVolume.Value;
            pcSlider.Enabled = pcVolume.Enabled = cfg.PcAudio; micSlider.Enabled = micVolume.Enabled = cfg.Mic;
            cfg.Hotkey = hotkey.Key;
            if (cfg.Language != "" || (string)language.Value != L.Code) cfg.Language = (string)language.Value;
            cfg.AutoClip = autoClip.On; cfg.Before = before.Value; cfg.After = after.Value;
            cfg.Plays = Chosen(plays, PlayKeys, cfg.AutoClip);
            before.Enabled = after.Enabled = cfg.AutoClip;
            cfg.RocketClip = rocketClip.On; cfg.RocketBefore = rocketBefore.Value; cfg.RocketAfter = rocketAfter.Value;
            cfg.RocketWanted = Chosen(rocketPlays, RocketKeys, cfg.RocketClip);
            rocketBefore.Enabled = rocketAfter.Enabled = cfg.RocketClip;
            cfg.Voice = voice.On; cfg.OnlyMe = onlyMe.Selected;
            cfg.Phrases = Chosen(phrases, VoiceListener.Keys, cfg.Voice);
            onlyMe.Enabled = teach.Enabled = cfg.Voice;

            for (int i = 0; i < 4; i++)
                presets[i].Selected = PresetValues[i, 0] == cfg.Height && PresetValues[i, 1] == cfg.Fps && PresetValues[i, 2] == cfg.Mbps;
            double mb = (cfg.Mbps * 1000.0 + cfg.AudioKbps) * cfg.Seconds / 8 / 1000;
            int tracks = (cfg.PcAudio ? 1 : 0) + (cfg.Mic ? 1 : 0);
            // Con CS2 abierto se guarda la ronda entera; con Rocket League, lo que dura el clip mas largo.
            int kept = cfg.AutoClip ? App.RoundSeconds(cfg) : cfg.RocketClip ? RocketPlays.KeepSeconds(cfg) : cfg.Seconds;
            double ram = Ram(cfg.Seconds, tracks), most = Ram(kept, tracks);
            estimate.Text = L.T("Por clip: ", "Per clip: ") + SizeText(mb) + L.T("   ·   Búfer en RAM: ", "   ·   RAM buffer: ")  + SizeText(ram) + (kept > cfg.Seconds ? " (" + SizeText(most) + (cfg.AutoClip ? L.T(" con CS2)", " in CS2)") : L.T(" con RL)", " in RL)")) : "");
            estimate.ForeColor = most > 2000 ? Theme.Accent : Theme.Dim;

            apply.Enabled = true;
            note.ForeColor = Theme.Dim;
            note.Text = cfg.Codec == "hevc" ? L.T("Para ver clips en HEVC, Windows puede pedir una extensión paga. Mejora la imagen solo con pocos Mbps.", "Windows may ask for a paid extension to play HEVC clips. It only looks better at low Mbps.")
                : TooWide() ? L.T("H.264 llega a 4096 píxeles de ancho: esta pantalla se graba achicada. HEVC la graba entera.", "H.264 goes up to 4096 pixels wide: this display is recorded scaled down. HEVC records it full size.")
                : app.Config.NeedsRestart(cfg) ? L.T("Al aplicar, el búfer actual se vacía y empieza de nuevo.", "Applying empties the current buffer and starts over.") : "";
        }

        readonly Dictionary<string, Size> sizes = new Dictionary<string, Size>(); // de cada pantalla

        /// <summary>La pantalla elegida no entra entera en H.264.</summary>
        bool TooWide()
        {
            Size s;
            if (!sizes.TryGetValue(cfg.Monitor, out s)) return false;
            int w = s.Width, h = s.Height;
            Recorder.Fit(cfg, ref w, ref h);
            return h < (cfg.Height > 0 ? Math.Min(cfg.Height, s.Height) : s.Height) - 1;
        }

        double Ram(int seconds, int tracks) { return cfg.Mbps * 1.04 * (seconds + 3) / 8 + tracks * 0.192 * (seconds + 5); }

        static string SizeText(double mb) { return mb < 1000 ? Math.Round(mb) + " MB" : (mb / 1000).ToString("0.0") + " GB"; }

        bool Teach()
        {
            app.Teaching(true);
            try { using (var f = new VoiceForm(cfg.MicDevice, Icon)) return f.ShowDialog(this) == DialogResult.OK; }
            finally { app.Teaching(false); }
        }

        void CommitNumbers() { secBox.Commit(); rateBox.Commit(); pcVolume.Commit(); micVolume.Commit(); before.Commit(); after.Commit(); rocketBefore.Commit(); rocketAfter.Commit(); }

        void Apply()
        {
            CommitNumbers();
            string err = app.Apply(cfg.Clone(), auto.On);
            apply.Enabled = err != null;
            note.ForeColor = err != null ? Theme.Accent : Theme.Dim;
            note.Text = err ?? L.T("Cambios guardados.", "Changes saved.");
        }

        void RefreshStatus()
        {
            save.Text = L.T("Guardar últimos ", "Save last ") + Config.TimeText(app.Config.Seconds);
            secText.Text = (app.HotkeyOk ? Config.HotkeyText(app.Config.Hotkey) + L.T(" guarda", " saves") : L.T("Atajo ocupado: elegí otro. Se guardan", "Hotkey in use: pick another. It saves"))
                + L.T(" los últimos ", " the last ") + Config.TimeText(cfg.Seconds) + ".";
            save.Enabled = app.CanSave;
            pause.Text = app.Paused ? L.T("Reanudar", "Resume") : L.T("Pausar", "Pause");
            status.Text = app.StatusText;
            if (tips.GetToolTip(status) != app.StatusDetail) tips.SetToolTip(status, app.StatusDetail);
            status.ForeColor = app.HasError ? Theme.Accent : app.CanSave ? Theme.Ok : Theme.Dim;
            buffer.Text = app.BufferText;
            buffer.ForeColor = app.SoundProblem != null ? Theme.Accent : Theme.Dim;
            cs2Status.Text = app.Cs2Status;
            rocketStatus.Text = app.RocketStatus;
            voiceStatus.Text = app.VoiceStatus;
        }
    }
}

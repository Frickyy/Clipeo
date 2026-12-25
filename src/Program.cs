using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Clipeo")]
[assembly: System.Reflection.AssemblyProduct("Clipeo")]
[assembly: System.Reflection.AssemblyVersion("1.8.1.0")]

namespace Clipeo
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0] : "";
            bool first;
            using (var mutex = new Mutex(true, "Clipeo.Instancia", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Clipeo.Mostrar"))
            using (var save = new EventWaitHandle(false, EventResetMode.AutoReset, "Clipeo.Guardar"))
            using (var exit = new EventWaitHandle(false, EventResetMode.AutoReset, "Clipeo.Salir"))
            {
                // Si ya esta abierto, se le pasa la orden. "Clipeo.exe --save" sirve para Stream Deck y similares.
                if (!first)
                {
                    (cmd == "--save" ? save : cmd == "--exit" ? exit : show).Set();
                    return;
                }
                if (cmd == "--save" || cmd == "--exit") return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var app = new App())
                {
                    app.Listen(show, app.ShowWindow);
                    app.Listen(save, app.SaveClip);
                    app.Listen(exit, app.Exit);
                    if (cmd != "--tray") app.ShowWindow();
                    Application.Run();
                }
                GC.KeepAlive(mutex);
            }
        }
    }

    /// <summary>Bandeja del sistema, atajo global y ciclo de vida de la grabacion.</summary>
    class App : NativeWindow, IDisposable
    {
        public Config Config { get; private set; }
        public readonly Icon AppIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        public bool HotkeyOk { get { return hotkeyOk; } }
        public bool Paused { get; private set; }
        public event Action StateChanged;

        readonly NotifyIcon tray = new NotifyIcon();
        readonly ToolStripMenuItem pauseItem = new ToolStripMenuItem("Pausar"), saveItem = new ToolStripMenuItem("Guardar");
        readonly Icon iconOn = DotIcon(Theme.Accent), iconOff = DotIcon(Color.Gray);
        readonly System.Windows.Forms.Timer gameTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        readonly Queue<Action> queue = new Queue<Action>();
        Recorder rec;
        MainForm form;
        bool locked, gameActive, hotkeyOk;
        DateTime lastGame;
        string gameName;
        long lastSave;           // hora del ultimo clip pedido a mano
        int storing, uncopied;   // clips en marcha, y los que aun no han tomado su parte del bufer
        volatile string lastClip; // el ultimo guardado desde que se abrio Clipeo
        readonly ManualResetEvent hurry = new ManualResetEvent(false);
        readonly Cs2Plays plays = new Cs2Plays();
        Cs2Listener cs2;
        bool cfgWritten;
        readonly RocketPlays rocketPlays = new RocketPlays();
        RocketLeague rocket;
        bool iniWritten;
        VoiceListener voice;
        VoiceProfile myVoice;
        bool teaching;
        string voiceNote; // por que no se guardo la ultima frase oida
        DateTime voiceNoteAt;
        DateTime failingSince, nextWarning; // desde cuando no se puede grabar, y hasta cuando no repetir el aviso

        public App()
        {
            Config = Config.Load();
            // Hasta la 1.8 se guardaba el numero de la salida, que puede cambiar; ahora, la pantalla en si.
            foreach (var m in MonitorInfo.All())
                if (m.Device == Config.Monitor && m.Id != m.Device)
                {
                    Config.Monitor = m.Id;
                    try { Config.Save(); } catch (Exception) { }
                    break;
                }
            CreateHandle(new CreateParams());

            var menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = Theme.Normal };
            saveItem.Click += delegate { SaveClip(); };
            pauseItem.Click += delegate { TogglePause(); };
            menu.Items.Add(saveItem);
            menu.Items.Add("Ajustes", null, delegate { ShowWindow(); });
            menu.Items.Add("Ver último clip", null, delegate { ShowLastClip(); });
            menu.Items.Add("Abrir carpeta de clips", null, delegate { OpenFolder(); });
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Buscar versión nueva (tenés la " + Clipeo.Update.Text(Clipeo.Update.Mine) + ")", null, delegate { CheckUpdate(); });
            menu.Items.Add("Salir", null, delegate { Exit(); });
            foreach (ToolStripItem i in menu.Items) i.ForeColor = Theme.Text;
            menu.Opening += delegate
            {
                saveItem.Text = "Guardar últimos " + Config.TimeText(Config.Seconds);
                saveItem.Enabled = CanSave;
                pauseItem.Text = Paused ? "Reanudar" : "Pausar";
            };
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

            gameTimer.Tick += delegate { CheckGame(); };
            SystemEvents.SessionSwitch += OnSessionSwitch;
            hotkeyOk = RegisterKey(Config.Hotkey);
            if (Config.FirstRun)
            {
                // La primera vez se busca un atajo libre; Medal, por ejemplo, ya usa F8.
                foreach (Keys k in new[] { Keys.Alt | Keys.F8, Keys.Control | Keys.F8, Keys.Alt | Keys.F7, Keys.Control | Keys.F7 })
                    if (!hotkeyOk && (hotkeyOk = RegisterKey(k))) Config.Hotkey = k;
                // Se anota ya: si no, hasta tocar los ajustes se elegiria de nuevo en cada arranque, y la tecla cambiaria sola.
                try { Config.Save(); } catch (Exception) { }
            }
            if (!hotkeyOk)
                Toast.Show("El atajo " + Config.HotkeyText(Config.Hotkey) + " está ocupado", "Otro programa lo usa. Elegí otro en Ajustes.", false, false);
            plays.Found = (label, from, to) => Post(delegate { SavePlay(label, "Counter-Strike 2", PlayFolder(label), from, to); });
            plays.RoundWon = (from, alive, ct, done) => Post(delegate { CheckClutch(from, alive, ct, done); });
            rocketPlays.Found = (label, sub, from, to) => Post(delegate { SavePlay(label, RocketLeague.GameName, sub, from, to); });
            StartCs2();
            StartRocket();
            string clips = Config.Folder;
            ThreadPool.QueueUserWorkItem(delegate { CleanTemp(Path.GetTempPath()); CleanTemp(clips); }); // con el disco de Windows lleno se usa la otra
            gameTimer.Start();
            Update();
            tray.Visible = true;
        }

        // ---- Estado ----
        /// <summary>Aunque la captura se este reiniciando (Alt+Tab, pantalla completa...), lo grabado hasta ahi se puede guardar.</summary>
        public bool CanSave { get { return rec != null && (rec.Running || rec.Has(Clock.Now - Config.Seconds * Clock.Second)); } }
        public bool HasError { get { return rec != null && !rec.Running && (rec.Error != null || Ffmpeg.Path == null); } }
        public string StatusText
        {
            get
            {
                if (Paused) return "En pausa";
                if (rec == null) return Config.GameOnly ? "Esperando a un juego" : "Detenido";
                if (rec.Running && rec.CpuReason != null) return "Grabando con el procesador" + (gameActive ? ": " + gameName : "");
                if (rec.Running) return gameActive ? "Grabando: " + gameName : "Grabando en segundo plano";
                if (Ffmpeg.Path == null) return "Falta ffmpeg.exe";
                return rec.Error != null ? "Error al capturar" : "Iniciando…";
            }
        }
        /// <summary>Lo que se ve al dejar el mouse sobre el estado, o "" si no hay nada que explicar.</summary>
        public string StatusDetail
        {
            get
            {
                string why = rec != null && rec.Running ? rec.CpuReason : null;
                return why == null ? "" : why + "\nGraba igual, pero gasta bastante más. Está explicado en el README.";
            }
        }
        public string BufferText
        {
            get
            {
                if (rec == null) return "No se está capturando nada";
                if (Ffmpeg.Path == null) return "Copialo junto a Clipeo.exe";
                if (HasError) return rec.Error;
                if (SoundProblem != null) return SoundProblem;
                int s = (int)Math.Min(Config.Seconds, rec.BufferedSeconds);
                return "Búfer: " + s + " de " + Config.Seconds + " s  ·  " + rec.Bytes / 1000000 + " MB en RAM";
            }
        }

        public string SoundProblem { get { return rec != null && rec.Running ? rec.SoundProblem : null; } }

        /// <summary>El icono dice la verdad: sin la ventana abierta es lo unico que se ve.</summary>
        void ShowTray()
        {
            tray.Icon = rec != null && !HasError ? iconOn : iconOff;
            tray.Text = "Clipeo · " + (HasError ? rec.Error == Recorder.NoScreen ? "la pantalla está apagada" : "no está grabando" : rec != null ? "grabando" : Paused ? "en pausa" : "en espera");
        }

        /// <summary>Si hace rato que no se puede grabar se avisa: si no, uno se entera al pedir el clip.</summary>
        void CheckTrouble()
        {
            DateTime now = DateTime.UtcNow;
            if (!HasError || rec.Error == Recorder.NoScreen) { failingSince = DateTime.MinValue; return; }
            if (failingSince == DateTime.MinValue) failingSince = now;
            if ((now - failingSince).TotalSeconds < 10 || now < nextWarning) return;
            nextWarning = now.AddMinutes(30);
            Toast.Show("Clipeo no está grabando", Ffmpeg.Path == null ? "Falta ffmpeg.exe. Está explicado en el README." : rec.Error ?? "", false, false);
        }

        void Update()
        {
            bool want = !Paused && !locked && (!Config.GameOnly || gameActive);
            if (want && rec == null) { rec = new Recorder(Config); rec.SetSeconds(KeepSeconds); rec.Start(); }
            else if (!want) StopRecorder();
            UpdateVoice();
            ShowTray();
            if (StateChanged != null) StateChanged();
        }

        void StopRecorder()
        {
            if (rec == null) return;
            // Los clips que esperaban su margen final se guardan con lo que haya, en vez de perderse.
            hurry.Set();
            for (int i = 0; i < 60 && Thread.VolatileRead(ref uncopied) > 0; i++) Thread.Sleep(50);
            hurry.Reset();
            rec.Stop();
            rec = null;
            GC.Collect(); // devolver el bufer a Windows en el momento
        }

        /// <summary>Con CS2 abierto hace falta bufer para una ronda larga, aunque los clips manuales sean cortos.</summary>
        /// <summary>Ronda competitiva entera (1:55 + 40 s de bomba = 155 s), los margenes elegidos y algo de holgura.</summary>
        public static int RoundSeconds(Config c) { return Math.Max(c.Seconds, 166 + c.Before + c.After); }

        int KeepSeconds
        {
            get
            {
                if (cs2 != null && cs2.Connected) return RoundSeconds(Config);
                // La jugada se pide cuando acaba su margen final: tiene que seguir entera en el bufer.
                if (rocket != null && rocket.Connected) return RocketPlays.KeepSeconds(Config);
                return Config.Seconds;
            }
        }

        /// <summary>Solo se escucha mientras se graba: sin bufer no habria nada que guardar.</summary>
        void UpdateVoice()
        {
            bool want = rec != null && Config.Voice && Config.Phrases != "" && !teaching;
            if (voice != null && (!want || voice.Phrases != Config.Phrases))
            {
                if (rec != null) rec.Listen(null);
                voice.Dispose();
                voice = null;
            }
            if (!want) return;
            if (voice == null) { myVoice = VoiceProfile.Load(); voice = new VoiceListener(Config.Phrases, OnPhrase); }
            rec.Listen(voice.Feed);
        }

        /// <summary>Llega desde el hilo de la voz. Ante la duda no se guarda nada.</summary>
        void OnPhrase(string key, short[] pcm)
        {
            string note = null;
            if (Config.OnlyMe)
                try
                {
                    var mine = myVoice;
                    float score = 0;
                    float[] print = null;
                    // El modelo se carga solo al oir una frase: tarda poco y asi no ocupa RAM mientras tanto.
                    if (mine != null) using (var m = new SpeakerModel(SpeakerModel.FilePath)) print = m.Embed(pcm);
                    if (print == null || !mine.Matches(key, print, out score))
                        note = "Oí «" + VoiceListener.NameOf(key) + "», pero no parece tu voz (" + Math.Round(Math.Max(0, score) * 100) + " %)";
                }
                catch (Exception e) { note = "No pude comprobar la voz: " + e.Message; }
            Post(delegate
            {
                voiceNote = note; voiceNoteAt = DateTime.UtcNow;
                if (note == null) SaveClip();
            });
        }

        /// <summary>Mientras se ensena la voz, las frases no guardan clips.</summary>
        public void Teaching(bool on)
        {
            teaching = on;
            if (!on) myVoice = VoiceProfile.Load();
            UpdateVoice();
        }

        public string VoiceStatus
        {
            get
            {
                if (!Config.Voice) return "Desactivado";
                if (Config.Phrases == "") return "Elegí al menos una frase";
                if (voice == null) return "En espera: no se está grabando";
                if (voice.Problem != null) return voice.Problem;
                if (Config.OnlyMe && !File.Exists(SpeakerModel.FilePath)) return "Falta el archivo voz.onnx junto a Clipeo.exe";
                if (Config.OnlyMe && myVoice == null) return "Falta enseñarle tu voz";
                if (voiceNote != null && (DateTime.UtcNow - voiceNoteAt).TotalSeconds < 15) return voiceNote;
                return voice.Ready ? Config.OnlyMe ? "Escuchando solo tu voz" : "Escuchando el micrófono elegido" : "Iniciando…";
            }
        }

        void StartCs2()
        {
            if (cs2 != null) { cs2.Dispose(); cs2 = null; }
            plays.Configure(Config, RoundSeconds(Config));
            if (!Config.AutoClip) { Cs2Listener.RemoveCfg(); return; }
            cs2 = new Cs2Listener(Config.Token, plays);
            cfgWritten |= cs2.CfgChanged;
            if (cs2.CfgChanged) try { Config.Save(); } catch { } // la clave tiene que sobrevivir al reinicio
        }

        public string Cs2Status
        {
            get
            {
                if (!Config.AutoClip) return "Desactivado";
                if (Config.Plays == "") return "Elegí al menos una jugada";
                if (cs2 == null) return "";
                if (cs2.Problem != null) return cs2.Problem;
                if (cs2.Connected && plays.InWorkshop) return "Mapa del workshop: sin clips automáticos";
                if (cs2.Connected) return "Conectado a Counter-Strike 2";
                return cfgWritten ? "Listo. Si CS2 ya estaba abierto, reinicialo una vez." : "Esperando a Counter-Strike 2";
            }
        }

        void StartRocket()
        {
            if (rocket != null) { rocket.Dispose(); rocket = null; }
            rocketPlays.Configure(Config);
            if (!Config.RocketClip) return;
            rocket = new RocketLeague(rocketPlays, RocketLeague.DefaultDir);
            iniWritten |= rocket.IniChanged;
        }

        public string RocketStatus
        {
            get
            {
                if (!Config.RocketClip) return "Desactivado";
                if (Config.RocketWanted == "") return "Elegí al menos una jugada";
                if (rocket == null) return "";
                if (rocket.Problem != null) return rocket.Problem;
                if (rocket.Connected) return rocketPlays.KnowsMe ? "Conectado: guarda las jugadas elegidas" : "Conectado. Esperando una partida en línea";
                return iniWritten ? "Listo. Si el juego ya estaba abierto, reinicialo una vez." : "Esperando a Rocket League";
            }
        }

        void CheckGame()
        {
            plays.Tick();
            rocketPlays.Tick(Clock.Now);
            if (rec != null) rec.SetSeconds(KeepSeconds);
            ShowTray();
            CheckTrouble();
            bool before = gameActive;
            string g = Game.Current();
            if (g != null) { gameName = g; lastGame = DateTime.UtcNow; gameActive = true; }
            // Margen para hacer Alt+Tab sin perder el bufer.
            else if (gameActive && (DateTime.UtcNow - lastGame).TotalSeconds > 60) gameActive = false;
            if (rocket != null) rocket.SetActive(gameActive && RocketLeague.IsIt(gameName));
            if (gameActive != before && Config.GameOnly) Update();
        }

        void OnSessionSwitch(object s, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false;
            else return;
            Post(Update);
        }

        public void TogglePause() { Paused = !Paused; Update(); }

        /// <summary>Devuelve null si todo fue bien, o un aviso para mostrar.</summary>
        public string Apply(Config c, bool autoStart)
        {
            try { Directory.CreateDirectory(c.Folder); }
            catch (Exception e) { return "No puedo usar esa carpeta: " + e.Message; }
            hotkeyOk = RegisterKey(c.Hotkey);
            string busy = hotkeyOk ? null : "El atajo " + Config.HotkeyText(c.Hotkey) + " lo usa otro programa. Elegí otro.";
            if (!hotkeyOk && c.Hotkey != Config.Hotkey)
            {
                hotkeyOk = RegisterKey(Config.Hotkey);
                return busy;
            }

            bool restart = Config.NeedsRestart(c), autoChanged = Config.AutoClip != c.AutoClip, rocketChanged = Config.RocketClip != c.RocketClip;
            Config = c;
            if (restart) StopRecorder(); else if (rec != null) rec.SetSeconds(KeepSeconds);
            if (autoChanged) StartCs2(); else plays.Configure(c, RoundSeconds(c));
            if (rocketChanged)
            {
                bool changed;
                // Al desactivarlo, el ajuste del juego vuelve a como estaba.
                if (!c.RocketClip) try { RocketLeague.SetUp(RocketLeague.DefaultDir, false, out changed); } catch (Exception) { }
                StartRocket();
            }
            else rocketPlays.Configure(c);
            Update();

            try { c.Save(); if (Config.AutoStart != autoStart) Config.AutoStart = autoStart; }
            catch (Exception e) { return "Aplicado, pero no pude guardar los ajustes: " + e.Message; }
            return busy; // el resto de cambios ya esta aplicado
        }

        // ---- Clips ----
        /// <summary>El juego activo o, si se acaba de salir de el, el que aparece en el tramo que se guarda.</summary>
        string GameInClip()
        {
            string g = Game.Current();
            if (g != null) return g;
            return gameName != null && (DateTime.UtcNow - lastGame).TotalSeconds < Config.Seconds ? gameName : null;
        }

        public void SaveClip()
        {
            long now = Clock.Now;
            Recorder r = rec;
            Config c = Config;
            if (!CanSave) { Toast.Show("No se guardó ningún clip", StatusText, false, c.Sound); return; }
            if (now - lastSave < 2 * Clock.Second) return; // doble pulsacion; que haya otro guardandose no impide pedir uno nuevo
            lastSave = now;
            string game = GameInClip() ?? "Desktop";
            // En CS2 las jugadas automaticas tienen sus carpetas; los manuales van aparte.
            string sub = game == "Counter-Strike 2" ? "Clips manuales" : "";
            Store(r, c, now - c.Seconds * Clock.Second, now, "Clip", game, sub);
        }

        /// <summary>Carpeta de la jugada. Si el clip tiene varias, manda la mas importante.</summary>
        static string PlayFolder(string label)
        {
            string[] parts = label.Split(new[] { " + " }, StringSplitOptions.None);
            bool clutch = parts[0].StartsWith("Clutch"); // con 3K, 4K o ace tiene carpeta propia: "Clutch 4K"
            foreach (string f in new[] { "Ace", "4K", "3K", "Cuchillo", "Zeus", "One tap" })
                // El one tap lleva detras cuantos fueron y las kills: "One Tap x2 3K".
                if (Array.Exists(parts, p => p == f || f == "One tap" && p.StartsWith("One Tap")))
                    return !clutch ? f : f == "Ace" || f == "4K" || f == "3K" ? "Clutch " + f : "Clutch";
            return clutch ? "Clutch" : "";
        }

        void CheckClutch(long from, long alive, bool ct, Action<int, long> done)
        {
            Recorder r = rec;
            ThreadPool.QueueUserWorkItem(delegate
            {
                long start = 0;
                int rivals = 0;
                try { if (r != null) rivals = r.FindClutch(from, alive, ct, out start); }
                catch (Exception) { rivals = 0; }
                done(rivals, start);
            });
        }

        void SavePlay(string label, string game, string sub, long from, long to)
        {
            if (rec != null) Store(rec, Config, from, to, label, game, sub); // si no se puede, avisa
        }

        void Store(Recorder r, Config c, long from, long to, string label, string game, string sub)
        {
            Interlocked.Increment(ref storing);
            Interlocked.Increment(ref uncopied);
            ThreadPool.QueueUserWorkItem(delegate
            {
                // El final puede no haber ocurrido todavia (cambio de ronda justo tras la jugada).
                long wait = (to - Clock.Now) / 10000;
                if (wait > 0) hurry.WaitOne((int)Math.Min(wait, 30000));
                string file = null, err = null, moved = null;
                int held = 1;
                Action copied = delegate { if (Interlocked.Exchange(ref held, 0) == 1) Interlocked.Decrement(ref uncopied); };
                try { file = r.SaveClip(from, to, label, Path.Combine(Game.FolderFor(c.Folder, game), sub), c, copied, why => moved = why); }
                catch (Exception e) { err = e.Message; }
                if (file != null) lastClip = file;
                copied();
                Interlocked.Decrement(ref storing);
                string mute = r.SoundProblem, saved = label == "Clip" ? "Clip guardado" : label + ": clip guardado";
                Post(delegate
                {
                    if (moved != null) Toast.Show(saved + " en otra carpeta", moved + "\nEstá en " + Path.GetDirectoryName(file), false, c.Sound);
                    else if (err == null) Toast.Show(label == "Clip" ? saved + " en " + game : saved, Path.GetFileName(file) + (mute == null ? "" : "\n" + mute), true, c.Sound);
                    else Toast.Show("No se pudo guardar " + (label == "Clip" ? "el clip" : "la jugada: " + label), err, false, c.Sound);
                });
            });
        }

        public void OpenFolder()
        {
            try { Directory.CreateDirectory(Config.Folder); Process.Start("explorer.exe", "\"" + Config.Folder + "\""); }
            catch (Exception e) { Toast.Show("No puedo abrir la carpeta", e.Message, false, false); }
        }

        /// <summary>Abre el ultimo clip con el programa que Windows tenga para los .mp4.</summary>
        public void ShowLastClip()
        {
            string root = Config.Folder;
            ThreadPool.QueueUserWorkItem(delegate // el disco puede estar dormido, o haber miles de clips
            {
                // Si se acaba de pedir uno se espera a que termine, para no abrir el anterior.
                for (int i = 0; i < 100 && Thread.VolatileRead(ref storing) > 0; i++) Thread.Sleep(50);
                string file = lastClip, when = "";
                if (file == null || !File.Exists(file)) { file = null; FindNewest(root, 2, ref file, ref when); }
                Post(delegate
                {
                    if (file == null) { Toast.Show("Todavía no hay clips para ver", root, false, false); return; }
                    try { using (Process.Start(file)) { } }
                    catch (Exception e) { Toast.Show("No puedo abrir el clip", e.Message, false, false); }
                });
            });
        }

        static readonly Regex ClipDate = new Regex(@" (\d{4}-\d\d-\d\d \d\d-\d\d-\d\d)( \(\d+\))?\.mp4$", RegexOptions.IgnoreCase);

        /// <summary>
        /// El clip mas nuevo de la carpeta, por la fecha del nombre: la del archivo cambia al copiarlo, y puede haber otros videos.
        /// Los clips estan como mucho en juego\jugada: no se busca mas adentro, por si se eligio un disco entero.
        /// </summary>
        static void FindNewest(string dir, int levels, ref string best, ref string when)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.mp4"))
                {
                    Match m = ClipDate.Match(f);
                    if (m.Success && string.CompareOrdinal(m.Groups[1].Value, when) > 0) { when = m.Groups[1].Value; best = f; }
                }
                if (levels > 0) foreach (string d in Directory.GetDirectories(dir)) FindNewest(d, levels - 1, ref best, ref when);
            }
            catch (Exception) { } // sin permiso, o borrada mientras se busca
        }

        void CheckUpdate()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Version last = null;
                string err = null;
                try { last = Clipeo.Update.Latest(); } catch (Exception e) { err = e.Message; }
                Post(delegate
                {
                    if (err != null) { Toast.Show("No pude buscar la versión nueva", err, false, false); return; }
                    if (last <= Clipeo.Update.Mine) { Toast.Show("Ya tenés la última versión", "Clipeo " + Clipeo.Update.Text(Clipeo.Update.Mine), true, false); return; }
                    if (MessageBox.Show("Hay una versión nueva: Clipeo " + Clipeo.Update.Text(last) + ".\n¿Abrir la página de descarga?", "Clipeo",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                    try { using (Process.Start(Clipeo.Update.Page)) { } }
                    catch (Exception e) { Toast.Show("No pude abrir el navegador", e.Message, false, false); }
                });
            });
        }

        // ---- Ventana ----
        public void ShowWindow()
        {
            if (form == null)
            {
                form = new MainForm(this);
                form.FormClosed += delegate { form.Dispose(); form = null; GC.Collect(); };
            }
            form.Show();
            form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        /// <summary>La primera vez que se cierra la ventana: quien no conoce Clipeo cree que ya no esta grabando.</summary>
        public void WindowClosed()
        {
            if (Config.CloseTold) return;
            Config.CloseTold = true;
            try { Config.Save(); } catch (Exception) { } // si no se puede anotar, se repite la proxima vez que se abra
            Toast.Show("Clipeo sigue abierto", "Está junto al reloj, en la flecha ^. Clic derecho para salir.", true, false);
        }

        public void Exit() { Application.Exit(); }

        // ---- Atajo global y mensajes ----
        bool RegisterKey(Keys k)
        {
            Native.UnregisterHotKey(Handle, 1);
            uint mods = 0x4000; // sin repeticion al mantener pulsado
            if ((k & Keys.Alt) != 0) mods |= 1;
            if ((k & Keys.Control) != 0) mods |= 2;
            if ((k & Keys.Shift) != 0) mods |= 4;
            return Native.RegisterHotKey(Handle, 1, mods, (uint)(k & Keys.KeyCode));
        }

        /// <summary>Mientras se elige un atajo nuevo, el actual no debe dispararse.</summary>
        public void SuspendHotkey(bool on)
        {
            if (on) Native.UnregisterHotKey(Handle, 1); else hotkeyOk = RegisterKey(Config.Hotkey);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312) { SaveClip(); return; }
            if (m.Msg == 0x8001)
            {
                Action a = null;
                lock (queue) if (queue.Count > 0) a = queue.Dequeue();
                if (a != null) a();
                return;
            }
            base.WndProc(ref m);
        }

        [DllImport("user32.dll")]
        static extern bool PostMessageW(IntPtr h, int msg, IntPtr w, IntPtr l);

        IntPtr hwnd; // copia accesible desde otros hilos
        protected override void OnHandleChange() { hwnd = Handle; base.OnHandleChange(); }
        void Post(Action a) { lock (queue) queue.Enqueue(a); PostMessageW(hwnd, 0x8001, IntPtr.Zero, IntPtr.Zero); }

        public void Listen(WaitHandle h, Action a)
        {
            ThreadPool.RegisterWaitForSingleObject(h, delegate { Post(a); }, null, -1, false);
        }

        static Icon DotIcon(Color c)
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    Theme.Fill(g, new RectangleF(1, 1, 30, 30), 9, Theme.Back);
                    using (var pen = new Pen(c, 3.5f)) g.DrawEllipse(pen, 7, 7, 18, 18);
                    using (var b = new SolidBrush(c)) g.FillEllipse(b, 12, 12, 8, 8);
                }
                return Icon.FromHandle(bmp.GetHicon()); // vive lo que dure el proceso
            }
        }

        /// <summary>Si la PC se apago a mitad de un guardado, en la carpeta temporal quedan cientos de MB que nadie borraria.</summary>
        static void CleanTemp(string root)
        {
            try
            {
                foreach (string d in Directory.GetDirectories(root, "clipeo-*"))
                    try
                    {
                        if (Regex.IsMatch(Path.GetFileName(d), "^clipeo-[0-9a-f]{32}$") && (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d)).TotalHours > 1)
                            Directory.Delete(d, true);
                    }
                    catch (Exception) { } // en uso: se intenta la proxima vez
            }
            catch (Exception) { }
        }

        public void Dispose()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            gameTimer.Dispose();
            if (cs2 != null) cs2.Dispose();
            if (rocket != null) rocket.Dispose();
            Native.UnregisterHotKey(Handle, 1);
            tray.Visible = false;
            if (voice != null) voice.Dispose();
            StopRecorder();
            // Cerrar a mitad de un guardado dejaria un .mp4 roto. Media hora a muchos Mbps, en un disco lento, lleva minutos.
            for (int i = 0; i < 12000 && Thread.VolatileRead(ref storing) > 0; i++) Thread.Sleep(50);
            tray.Dispose();
            DestroyHandle();
        }
    }
}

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
[assembly: System.Reflection.AssemblyVersion("1.10.0.0")]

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
                L.Use(Config.Load().Language); // antes de crear nada que tenga textos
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
        readonly ContextMenuStrip menu = new ContextMenuStrip { Renderer = new DarkRenderer(), ShowImageMargin = false, Font = Theme.Normal };
        readonly ToolStripMenuItem pauseItem = new ToolStripMenuItem(L.T("Pausar", "Pause")), saveItem = new ToolStripMenuItem(L.T("Guardar", "Save"));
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

            saveItem.Click += delegate { SaveClip(); };
            pauseItem.Click += delegate { TogglePause(); };
            FillMenu();
            menu.Opening += delegate
            {
                saveItem.Text = L.T("Guardar últimos ", "Save last ") + Config.TimeText(Config.Seconds);
                saveItem.Enabled = CanSave;
                pauseItem.Text = Paused ? L.T("Reanudar", "Resume") : L.T("Pausar", "Pause");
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
                Toast.Show(L.T("El atajo " + Config.HotkeyText(Config.Hotkey) + " está ocupado", "The hotkey " + Config.HotkeyText(Config.Hotkey) + " is taken"), L.T("Otro programa lo usa. Elegí otro en Ajustes.", "Another program is using it. Pick another one in Settings."), false, false);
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

        void FillMenu()
        {
            menu.Items.Clear();
            menu.Items.Add(saveItem);
            menu.Items.Add(L.T("Ajustes", "Settings"), null, delegate { ShowWindow(); });
            menu.Items.Add(L.T("Ver último clip", "View last clip"), null, delegate { ShowLastClip(); });
            menu.Items.Add(L.T("Abrir carpeta de clips", "Open clips folder"), null, delegate { OpenFolder(); });
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("Buscar versión nueva (tenés la ", "Check for updates (you have ") + Clipeo.Update.Text(Clipeo.Update.Mine) + ")", null, delegate { CheckUpdate(); });
            menu.Items.Add(L.T("Salir", "Exit"), null, delegate { Exit(); });
            foreach (ToolStripItem i in menu.Items) i.ForeColor = Theme.Text;
        }

        // ---- Estado ----
        /// <summary>Aunque la captura se este reiniciando (Alt+Tab, pantalla completa...), lo grabado hasta ahi se puede guardar.</summary>
        public bool CanSave { get { return rec != null && (rec.Running || rec.Has(Clock.Now - Config.Seconds * Clock.Second)); } }
        public bool HasError { get { return rec != null && !rec.Running && (rec.Error != null || Ffmpeg.Path == null); } }
        public string StatusText
        {
            get
            {
                if (Paused) return L.T("En pausa", "Paused");
                if (rec == null) return Config.GameOnly ? L.T("Esperando a un juego", "Waiting for a game") : L.T("Detenido", "Stopped");
                if (rec.Running && rec.CpuReason != null) return L.T("Grabando con el procesador", "Recording on the CPU") + (gameActive ? ": " + gameName : "");
                if (rec.Running) return gameActive ? L.T("Grabando: ", "Recording: ") + gameName : L.T("Grabando en segundo plano", "Recording in the background");
                if (Ffmpeg.Path == null) return L.T("Falta ffmpeg.exe", "ffmpeg.exe is missing");
                return rec.Error != null ? L.T("Error al capturar", "Capture error") : L.T("Iniciando…", "Starting…");
            }
        }
        /// <summary>Lo que se ve al dejar el mouse sobre el estado, o "" si no hay nada que explicar.</summary>
        public string StatusDetail
        {
            get
            {
                string why = rec != null && rec.Running ? rec.CpuReason : null;
                return why == null ? "" : why + L.T("\nGraba igual, pero gasta bastante más. Está explicado en el README.", "\nIt still records, but uses quite a bit more. The README explains it.");
            }
        }
        public string BufferText
        {
            get
            {
                if (rec == null) return L.T("No se está capturando nada", "Nothing is being captured");
                if (Ffmpeg.Path == null) return L.T("Copialo junto a Clipeo.exe", "Copy it next to Clipeo.exe");
                if (HasError) return rec.Error;
                if (SoundProblem != null) return SoundProblem;
                int s = (int)Math.Min(Config.Seconds, rec.BufferedSeconds);
                return L.T("Búfer: ", "Buffer: ") + s + L.T(" de ", " of ") + Config.Seconds + " s  ·  " + rec.Bytes / 1000000 + L.T(" MB en RAM", " MB in RAM");
            }
        }

        public string SoundProblem { get { return rec != null && rec.Running ? rec.SoundProblem : null; } }

        /// <summary>El icono dice la verdad: sin la ventana abierta es lo unico que se ve.</summary>
        void ShowTray()
        {
            tray.Icon = rec != null && !HasError ? iconOn : iconOff;
            tray.Text = "Clipeo · " + (HasError ? rec.Error == Recorder.NoScreen ? L.T("la pantalla está apagada", "the display is off") : L.T("no está grabando", "not recording") : rec != null ? L.T("grabando", "recording") : Paused ? L.T("en pausa", "paused") : L.T("en espera", "waiting"));
        }

        /// <summary>Si hace rato que no se puede grabar se avisa: si no, uno se entera al pedir el clip.</summary>
        void CheckTrouble()
        {
            DateTime now = DateTime.UtcNow;
            if (!HasError || rec.Error == Recorder.NoScreen) { failingSince = DateTime.MinValue; return; }
            if (failingSince == DateTime.MinValue) failingSince = now;
            if ((now - failingSince).TotalSeconds < 10 || now < nextWarning) return;
            nextWarning = now.AddMinutes(30);
            Toast.Show(L.T("Clipeo no está grabando", "Clipeo is not recording"), Ffmpeg.Path == null ? L.T("Falta ffmpeg.exe. Está explicado en el README.", "ffmpeg.exe is missing. The README explains it.") : rec.Error ?? "", false, false);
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
            if (voice != null && (!want || voice.Phrases != Config.Phrases || voice.English != VoiceListener.UseEnglish))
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
                        note = L.T("Oí «" + VoiceListener.NameOf(key) + "», pero no parece tu voz (", "I heard “" + VoiceListener.NameOf(key) + "”, but it does not sound like you (") + Math.Round(Math.Max(0, score) * 100) + " %)";
                }
                catch (Exception e) { note = L.T("No pude comprobar la voz: ", "Could not check the voice: ") + e.Message; }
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
                if (!Config.Voice) return L.T("Desactivado", "Off");
                if (Config.Phrases == "") return L.T("Elegí al menos una frase", "Pick at least one phrase");
                if (voice == null) return L.T("En espera: no se está grabando", "Waiting: not recording");
                if (voice.Problem != null) return voice.Problem;
                if (Config.OnlyMe && !File.Exists(SpeakerModel.FilePath)) return L.T("Falta el archivo voz.onnx junto a Clipeo.exe", "voz.onnx is missing next to Clipeo.exe");
                if (Config.OnlyMe && myVoice == null) return L.T("Falta enseñarle tu voz", "Teach it your voice first");
                if (voiceNote != null && (DateTime.UtcNow - voiceNoteAt).TotalSeconds < 15) return voiceNote;
                return voice.Ready ? Config.OnlyMe ? L.T("Escuchando solo tu voz", "Listening to your voice only") : L.T("Escuchando el micrófono elegido", "Listening to the selected microphone") : L.T("Iniciando…", "Starting…");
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
                if (!Config.AutoClip) return L.T("Desactivado", "Off");
                if (Config.Plays == "") return L.T("Elegí al menos una jugada", "Pick at least one play");
                if (cs2 == null) return "";
                if (cs2.Problem != null) return cs2.Problem;
                if (cs2.Connected && plays.InWorkshop) return L.T("Mapa del workshop: sin clips automáticos", "Workshop map: no automatic clips");
                if (cs2.Connected) return L.T("Conectado a Counter-Strike 2", "Connected to Counter-Strike 2");
                return cfgWritten ? L.T("Listo. Si CS2 ya estaba abierto, reinicialo una vez.", "Ready. If CS2 was already open, restart it once.") : L.T("Esperando a Counter-Strike 2", "Waiting for Counter-Strike 2");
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
                if (!Config.RocketClip) return L.T("Desactivado", "Off");
                if (Config.RocketWanted == "") return L.T("Elegí al menos una jugada", "Pick at least one play");
                if (rocket == null) return "";
                if (rocket.Problem != null) return rocket.Problem;
                if (rocket.Connected) return rocketPlays.KnowsMe ? L.T("Conectado: guarda las jugadas elegidas", "Connected: saving the selected plays") : L.T("Conectado. Esperando una partida en línea", "Connected. Waiting for an online match");
                return iniWritten ? L.T("Listo. Si el juego ya estaba abierto, reinicialo una vez.", "Ready. If the game was already open, restart it once.") : L.T("Esperando a Rocket League", "Waiting for Rocket League");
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
            catch (Exception e) { return L.T("No puedo usar esa carpeta: ", "Cannot use that folder: ") + e.Message; }
            hotkeyOk = RegisterKey(c.Hotkey);
            string busy = hotkeyOk ? null : L.T("El atajo " + Config.HotkeyText(c.Hotkey) + " lo usa otro programa. Elegí otro.", "Another program uses " + Config.HotkeyText(c.Hotkey) + ". Pick another hotkey.");
            if (!hotkeyOk && c.Hotkey != Config.Hotkey)
            {
                hotkeyOk = RegisterKey(Config.Hotkey);
                return busy;
            }

            string before = L.Code;
            L.Use(c.Language);
            bool translated = L.Code != before;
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
            if (translated)
            {
                FillMenu();
                Post(Reopen);
                // Lo que no pudo arrancar tiene el motivo escrito en el otro idioma.
                if (cs2 != null && cs2.Problem != null) StartCs2();
                if (rocket != null && rocket.Problem != null) StartRocket();
            }
            Update();

            try { c.Save(); if (Config.AutoStart != autoStart) Config.AutoStart = autoStart; }
            catch (Exception e) { return L.T("Aplicado, pero no pude guardar los ajustes: ", "Applied, but the settings could not be saved: ") + e.Message; }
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
            if (!CanSave) { Toast.Show(L.T("No se guardó ningún clip", "No clip was saved"), StatusText, false, c.Sound); return; }
            if (now - lastSave < 2 * Clock.Second) return; // doble pulsacion; que haya otro guardandose no impide pedir uno nuevo
            lastSave = now;
            string game = GameInClip() ?? "Desktop";
            // En CS2 las jugadas automaticas tienen sus carpetas; los manuales van aparte.
            string sub = game == "Counter-Strike 2" ? L.T("Clips manuales", "Manual clips") : "";
            Store(r, c, now - c.Seconds * Clock.Second, now, "Clip", game, sub);
        }

        /// <summary>Carpeta de la jugada. Si el clip tiene varias, manda la mas importante.</summary>
        static string PlayFolder(string label)
        {
            string[] parts = label.Split(new[] { " + " }, StringSplitOptions.None);
            bool clutch = parts[0].StartsWith("Clutch"); // con 3K, 4K o ace tiene carpeta propia: "Clutch 4K"
            foreach (string f in new[] { "Ace", "4K", "3K", L.T("Cuchillo", "Knife"), "Zeus", "One tap" })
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
                string mute = r.SoundProblem, saved = label == "Clip" ? L.T("Clip guardado", "Clip saved") : label + L.T(": clip guardado", ": clip saved");
                Post(delegate
                {
                    if (moved != null) Toast.Show(saved + L.T(" en otra carpeta", " in another folder"), moved + L.T("\nEstá en ", "\nIt is in ") + Path.GetDirectoryName(file), false, c.Sound);
                    else if (err == null) Toast.Show(label == "Clip" ? saved + L.T(" en ", " in ") + game : saved, Path.GetFileName(file) + (mute == null ? "" : "\n" + mute), true, c.Sound);
                    else Toast.Show((label == "Clip" ? L.T("No se pudo guardar el clip", "The clip could not be saved") : L.T("No se pudo guardar la jugada: ", "The play could not be saved: ") + label), err, false, c.Sound);
                });
            });
        }

        public void OpenFolder()
        {
            try { Directory.CreateDirectory(Config.Folder); Process.Start("explorer.exe", "\"" + Config.Folder + "\""); }
            catch (Exception e) { Toast.Show(L.T("No puedo abrir la carpeta", "Cannot open the folder"), e.Message, false, false); }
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
                    if (file == null) { Toast.Show(L.T("Todavía no hay clips para ver", "No clips to view yet"), root, false, false); return; }
                    try { using (Process.Start(file)) { } }
                    catch (Exception e) { Toast.Show(L.T("No puedo abrir el clip", "Cannot open the clip"), e.Message, false, false); }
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
                    if (err != null) { Toast.Show(L.T("No pude buscar la versión nueva", "Could not check for updates"), err, false, false); return; }
                    if (last <= Clipeo.Update.Mine) { Toast.Show(L.T("Ya tenés la última versión", "You have the latest version"), "Clipeo " + Clipeo.Update.Text(Clipeo.Update.Mine), true, false); return; }
                    if (MessageBox.Show(L.T("Hay una versión nueva: Clipeo " + Clipeo.Update.Text(last) + ".\n¿Abrir la página de descarga?", "There is a new version: Clipeo " + Clipeo.Update.Text(last) + ".\nOpen the download page?"), "Clipeo",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
                    try { using (Process.Start(Clipeo.Update.Page)) { } }
                    catch (Exception e) { Toast.Show(L.T("No pude abrir el navegador", "Could not open the browser"), e.Message, false, false); }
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

        /// <summary>La ventana se arma entera en un idioma: al cambiarlo se hace otra en el mismo lugar.</summary>
        void Reopen()
        {
            if (form == null) return;
            var old = form;
            form = null;
            ShowWindow();
            form.Location = old.Location;
            old.Dispose();
        }

        /// <summary>La primera vez que se cierra la ventana: quien no conoce Clipeo cree que ya no esta grabando.</summary>
        public void WindowClosed()
        {
            if (Config.CloseTold) return;
            Config.CloseTold = true;
            try { Config.Save(); } catch (Exception) { } // si no se puede anotar, se repite la proxima vez que se abra
            Toast.Show(L.T("Clipeo sigue abierto", "Clipeo is still running"), L.T("Está junto al reloj, en la flecha ^. Clic derecho para salir.", "It is next to the clock, under the ^ arrow. Right-click to exit."), true, false);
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

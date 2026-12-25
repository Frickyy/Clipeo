using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Clipeo
{
    /// <summary>
    /// Recibe los goles y las atajadas de Rocket League por su Stats API, el sistema oficial de Psyonix: el juego
    /// abre un puerto en este PC y avisa el mismo. Viene apagada; se enciende con PacketSendRate en su archivo de ajustes.
    /// </summary>
    class RocketLeague : IDisposable
    {
        public const string GameName = "Rocket League";

        /// <summary>Si no se puede leer el manifiesto de la tienda, el nombre es el de la carpeta: "rocketleague".</summary>
        public static bool IsIt(string game) { return game != null && game.Replace(" ", "").Equals("RocketLeague", StringComparison.OrdinalIgnoreCase); }

        readonly RocketPlays plays;
        readonly string dir; // Documentos\My Games\Rocket League\TAGame
        readonly int port;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        volatile bool active, stopped, connected;
        TcpClient client;

        public string Problem { get; private set; }
        public bool IniChanged { get; private set; } // el juego solo lo lee al arrancar
        public bool Connected { get { return connected; } }

        public static string DefaultDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Rocket League\TAGame"); }
        }

        public RocketLeague(RocketPlays plays, string dir)
        {
            this.plays = plays; this.dir = dir;
            try
            {
                if (!File.Exists(IniPath(dir))) { Problem = "No encuentro Rocket League. Ábrelo una vez y reinicia Clipeo."; return; }
                bool changed;
                port = SetUp(dir, true, out changed);
                IniChanged = changed;
                if (port == 0) { Problem = "Los avisos del juego están apagados: Port=0 en TAStatsAPI.ini"; return; }
                new Thread(Run) { IsBackground = true, Name = "rocket" }.Start();
            }
            catch (Exception e) { Problem = e.Message; }
        }

        static string IniPath(string dir) { return Path.Combine(dir, @"Config\TAStatsAPI.ini"); }

        /// <summary>
        /// Con PacketSendRate en 0 el juego no avisa nada. Se pone en 1, lo minimo: los goles llegan igual en el momento.
        /// Si ya tenia otro valor lo usa otro programa, y no se toca. Devuelve el puerto.
        /// </summary>
        public static int SetUp(string dir, bool on, out bool changed)
        {
            changed = false;
            string file = IniPath(dir);
            if (!File.Exists(file)) return 0;
            var enc = Encoding.GetEncoding(28591); // cada byte vuelve igual, sea cual sea el resto del archivo
            string text = File.ReadAllText(file, enc);
            string fixedText = Regex.Replace(text, @"(?im)^(\s*PacketSendRate\s*=\s*)" + (on ? "0" : "1") + @"(?:\.0*)?(?=\s*$)", "${1}" + (on ? "1" : "0"));
            if (on && !Regex.IsMatch(text, @"(?im)^\s*PacketSendRate\s*="))
                fixedText = Regex.Replace(text, @"(?im)^(\[TAGame\.MatchStatsExporter_TA\][^\r\n]*)", "$1\r\nPacketSendRate=1");
            if (fixedText != text) { File.WriteAllText(file, fixedText, enc); changed = true; }
            Match m = Regex.Match(text, @"(?im)^\s*Port\s*=\s*(\d+)");
            int p = 49123;
            if (m.Success && (!int.TryParse(m.Groups[1].Value, out p) || p > 65535)) p = 0;
            return p;
        }

        /// <summary>Las cuentas usadas en este PC: el juego guarda la partida de cada una con su identificador.</summary>
        public static HashSet<string> Accounts(string dir)
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string sub in new[] { "SaveDataEpic", "SaveData" })
            {
                string d = Path.Combine(dir, sub);
                if (!Directory.Exists(d)) continue;
                foreach (string f in Directory.GetFiles(d, "*.save", SearchOption.AllDirectories))
                {
                    Match m = Regex.Match(Path.GetFileName(f), @"^([0-9a-f]{32}|\d{17})(?=[_.])", RegexOptions.IgnoreCase);
                    if (m.Success) r.Add(m.Value);
                }
            }
            return r;
        }

        /// <summary>Solo se busca la conexion mientras se juega; con el juego cerrado no se hace nada.</summary>
        public void SetActive(bool on)
        {
            if (on && !active) { active = true; wake.Set(); }
            active = on;
        }

        void Run()
        {
            var buffer = new byte[32768];
            while (!stopped)
            {
                if (!active) { wake.WaitOne(); continue; }
                try
                {
                    using (var c = new TcpClient())
                    {
                        client = c;
                        if (stopped) return;
                        c.Connect("127.0.0.1", port);
                        plays.Reset(Accounts(dir));
                        connected = true;
                        var split = new JsonStream();
                        int n;
                        while ((n = c.GetStream().Read(buffer, 0, buffer.Length)) > 0)
                        {
                            long now = Clock.Now;
                            foreach (string s in split.Add(buffer, n))
                                try { plays.Message(Json.Parse(s), now); } catch (Exception) { } // un aviso raro no corta los demas
                        }
                    }
                }
                catch (Exception) { } // juego cerrado, o todavia sin abrir el puerto
                connected = false;
                if (!stopped) wake.WaitOne(5000);
            }
        }

        public void Dispose()
        {
            stopped = true;
            wake.Set();
            var c = client;
            if (c != null) try { c.Close(); } catch (Exception) { }
        }
    }

    /// <summary>Separa los mensajes: el juego los manda pegados uno a otro, y uno puede llegar en varios trozos.</summary>
    class JsonStream
    {
        const int Max = 1 << 20;
        readonly List<byte> message = new List<byte>();
        int depth;
        bool text, escaped;

        public List<string> Add(byte[] data, int count)
        {
            var r = new List<string>();
            for (int i = 0; i < count; i++)
            {
                byte b = data[i];
                if (depth == 0 && b != '{') continue;
                message.Add(b);
                if (escaped) escaped = false;
                else if (text) { if (b == '\\') escaped = true; else if (b == '"') text = false; }
                else if (b == '"') text = true;
                else if (b == '{') depth++;
                else if (b == '}' && --depth == 0) { r.Add(Encoding.UTF8.GetString(message.ToArray())); message.Clear(); }
                if (message.Count > Max) { message.Clear(); depth = 0; text = escaped = false; }
            }
            return r;
        }
    }

    /// <summary>Elige los avisos que son tuyos y pide un clip para cada jugada.</summary>
    class RocketPlays
    {
        /// <summary>Nombre de la jugada, carpeta, hora de inicio y hora de fin.</summary>
        public Action<string, string, long, long> Found;

        readonly object sync = new object();
        HashSet<string> accounts = new HashSet<string>();
        long before, after;
        string match, name;
        int team, goals;
        bool replay;

        readonly List<string> labels = new List<string>();
        bool goal;
        long from, to;

        public bool KnowsMe { get { lock (sync) return name != null; } }

        public void Configure(Config c) { lock (sync) { before = c.Before * Clock.Second; after = c.After * Clock.Second; } }

        public void Reset(HashSet<string> mine) { lock (sync) { accounts = mine; match = name = null; goals = 0; replay = false; } }

        public void Message(object j, long now)
        {
            string what = Json.Str(j, "Event");
            object d = Json.Get(j, "Data");
            if (d is string) d = Json.Parse((string)d); // segun la version del juego llega como texto
            // En entrenamiento y contra bots no hay identificador de partida: saldria un clip por cada tiro.
            string id = Json.Str(d, "MatchGuid");
            if (string.IsNullOrEmpty(id)) return;
            lock (sync)
            {
                if (id != match) { match = id; name = null; goals = 0; replay = false; }
                switch (what)
                {
                    case "UpdateState": FindMe(d); break;
                    // Desde la 2.76 el gol se avisa otra vez en su repeticion.
                    case "GoalReplayStart": replay = true; break;
                    case "GoalReplayEnd": case "CountdownBegin": case "RoundStarted": case "MatchEnded": replay = false; break;
                    case "GoalScored":
                        if (replay || !IsMe(Json.Get(d, "Scorer"))) break;
                        goals++;
                        Play(goals == 3 ? "Hat-trick" : "Gol", true, now);
                        break;
                    case "StatfeedEvent":
                        if (!replay && IsMe(Json.Get(d, "MainTarget")) && (Json.Str(d, "EventName") ?? "").Replace(" ", "") == "EpicSave")
                            Play("Atajada épica", false, now);
                        break;
                }
            }
        }

        void FindMe(object d)
        {
            object g = Json.Get(d, "Game", "bReplay");
            if (g is bool && (bool)g) replay = true;
            var players = Json.Get(d, "Players") as List<object>;
            if (players == null) return;
            foreach (object p in players)
            {
                string[] id = (Json.Str(p, "PrimaryId") ?? "").Split('|'); // "Epic|cuenta|0"; el ultimo numero es la pantalla dividida
                if (id.Length < 2 || !accounts.Contains(id[1]) || id.Length > 2 && id[2] != "0") continue;
                if (name == null) goals = Json.Int(p, "Goals"); // si Clipeo se abrio a mitad de partida
                name = Json.Str(p, "Name");
                team = Json.Int(p, "TeamNum");
                return;
            }
        }

        bool IsMe(object p) { return name != null && Json.Str(p, "Name") == name && Json.Int(p, "TeamNum") == team; }

        void Play(string label, bool isGoal, long now)
        {
            if (labels.Count > 0 && now > to) Emit();
            if (labels.Count == 0) { from = now - before; goal = false; }
            if (!labels.Contains(label)) labels.Add(label);
            goal |= isGoal;
            to = now + after;
        }

        /// <summary>Se espera al final del margen por si enseguida hay otra jugada: van juntas en un solo clip.</summary>
        public void Tick(long now) { lock (sync) if (labels.Count > 0 && now >= to) Emit(); }

        void Emit()
        {
            string label = string.Join(" + ", labels.ToArray());
            labels.Clear();
            Found(label, goal ? "Goles" : "Atajadas", from, to);
        }
    }
}

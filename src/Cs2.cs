using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Clipeo
{
    /// <summary>
    /// Recibe el estado de la partida que Counter-Strike 2 envia por Game State Integration, el sistema oficial
    /// de Valve. Es el juego quien avisa: aqui no se lee su memoria ni se modifica nada.
    /// </summary>
    class Cs2Listener : IDisposable
    {
        const string GameDir = @"steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg";
        const string CfgName = "gamestate_integration_clipeo.cfg";
        const int MaxUnknown = 8;

        readonly string token;
        readonly Cs2Plays plays;
        TcpListener server;
        long lastPost;
        readonly List<TcpClient> unknown = new List<TcpClient>(); // conexiones que todavia no dieron la clave

        public string Problem { get; private set; }
        public bool CfgChanged { get; private set; } // CS2 solo lee el archivo al arrancar
        public bool Connected { get { long t = Interlocked.Read(ref lastPost); return t != 0 && Clock.Now - t < 45 * Clock.Second; } }

        public Cs2Listener(string token, Cs2Plays plays)
        {
            this.token = token; this.plays = plays;
            try
            {
                string dir = FindCfgDir();
                if (dir == null) { Problem = L.T("No encuentro Counter-Strike 2 instalado", "Counter-Strike 2 is not installed"); return; }
                plays.MapsDir = Path.GetFullPath(Path.Combine(dir, @"..\maps"));
                int port = Listen(SavedPort(dir));
                if (port == 0) { Problem = L.T("No hay ningún puerto local libre", "No free local port"); return; }
                WriteCfg(dir, port);
                new Thread(Accept) { IsBackground = true, Name = "cs2" }.Start();
            }
            catch (Exception e) { Problem = e.Message; }
        }

        /// <summary>Puerto que ya conoce CS2. Si se cambiara con el juego abierto, dejaria de avisar hasta reiniciarlo.</summary>
        static int SavedPort(string dir)
        {
            try
            {
                Match m = Regex.Match(File.ReadAllText(Path.Combine(dir, CfgName)), @"127\.0\.0\.1:(\d+)");
                int port = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                return port >= 39170 && port < 39180 ? port : 0;
            }
            catch (Exception) { return 0; }
        }

        int Listen(int saved)
        {
            var ports = new List<int>();
            // Al reabrir Clipeo, Windows puede tardar un instante en soltar el puerto: se insiste un poco.
            if (saved != 0) for (int i = 0; i < 6; i++) ports.Add(saved);
            for (int p = 39170; p < 39180; p++) ports.Add(p);
            int last = 0;
            foreach (int port in ports)
                try
                {
                    if (port == last) Thread.Sleep(250);
                    last = port;
                    var s = new TcpListener(IPAddress.Loopback, port); // solo accesible desde este PC
                    s.ExclusiveAddressUse = true;
                    s.Start();
                    server = s;
                    return port;
                }
                catch (SocketException) { }
            return 0;
        }

        static string FindCfgDir()
        {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) return null;
            var roots = new List<string> { steam.Replace('/', '\\') };
            string vdf = Path.Combine(roots[0], @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf, Encoding.UTF8), "\"path\"\\s+\"([^\"]+)\""))
                    roots.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            foreach (string r in roots)
            {
                string d = Path.Combine(r, GameDir);
                if (Directory.Exists(d)) return d;
            }
            return null;
        }

        void WriteCfg(string dir, int port)
        {
            string text = "\"Clipeo\"\r\n{\r\n\t\"uri\"\t\"http://127.0.0.1:" + port + "/\"\r\n"
                + "\t\"timeout\"\t\"2.0\"\r\n\t\"buffer\"\t\"0.05\"\r\n\t\"throttle\"\t\"0.05\"\r\n\t\"heartbeat\"\t\"15.0\"\r\n"
                + "\t\"auth\"\r\n\t{\r\n\t\t\"token\"\t\"" + token + "\"\r\n\t}\r\n\t\"data\"\r\n\t{\r\n";
            foreach (string s in new[] { "provider", "map", "round", "player_id", "player_state", "player_weapons" })
                text += "\t\t\"" + s + "\"\t\"1\"\r\n";
            text += "\t}\r\n}\r\n";
            string file = Path.Combine(dir, CfgName);
            if (File.Exists(file) && File.ReadAllText(file) == text) return;
            File.WriteAllText(file, text);
            CfgChanged = true;
        }

        /// <summary>Al desactivar la funcion se quita nuestro archivo de la carpeta del juego.</summary>
        public static void RemoveCfg()
        {
            try
            {
                string dir = FindCfgDir();
                if (dir != null) File.Delete(Path.Combine(dir, CfgName));
            }
            catch (Exception) { }
        }

        void Accept()
        {
            while (true)
            {
                TcpClient c;
                try { c = server.AcceptTcpClient(); }
                catch (Exception) { return; } // cerrado al salir
                // Hilo propio, no el pool: ahi se guardan los clips, y otro programa que abra muchas conexiones los frenaria.
                lock (unknown)
                {
                    unknown.Add(c);
                    if (unknown.Count > MaxUnknown) { unknown[0].Close(); unknown.RemoveAt(0); } // la mas vieja: la nueva puede ser CS2
                }
                new Thread(delegate()
                {
                    try { using (c) Serve(c); }
                    catch (Exception) { }
                    finally { lock (unknown) unknown.Remove(c); }
                }) { IsBackground = true, Name = "cs2 aviso" }.Start();
            }
        }

        void Serve(TcpClient c)
        {
            c.ReceiveTimeout = 5000; c.SendTimeout = 2000; c.NoDelay = true;
            var s = new BufferedStream(c.GetStream(), 16384);
            while (true)
            {
                int length = 0;
                bool any = false;
                string line;
                while ((line = ReadLine(s)) != null && line != "")
                {
                    any = true;
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line.Substring(15).Trim(), out length);
                    else if (line.StartsWith("Expect:", StringComparison.OrdinalIgnoreCase)) Send(c, "HTTP/1.1 100 Continue\r\n\r\n");
                }
                if (line == null || !any || length < 0 || length > 1 << 20) return;
                var body = new byte[length];
                for (int got = 0; got < length; )
                {
                    int n = s.Read(body, got, length - got);
                    if (n <= 0) return;
                    got += n;
                }
                long now = Clock.Now;
                Send(c, "HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n");
                var j = Json.Parse(Encoding.UTF8.GetString(body));
                if (Json.Str(j, "auth", "token") != token) continue; // no viene de nuestro archivo
                lock (unknown) unknown.Remove(c);
                c.ReceiveTimeout = 60000; // es CS2: puede pasar un rato entre avisos
                Interlocked.Exchange(ref lastPost, now);
                plays.Update(j, now);
            }
        }

        static void Send(TcpClient c, string s) { var b = Encoding.ASCII.GetBytes(s); c.GetStream().Write(b, 0, b.Length); }

        static string ReadLine(Stream s)
        {
            var b = new StringBuilder();
            while (true)
            {
                int c = s.ReadByte();
                if (c < 0 || b.Length > 8192) return null;
                if (c == '\n') return b.ToString().TrimEnd('\r');
                b.Append((char)c);
            }
        }

        public void Dispose() { if (server != null) server.Stop(); }
    }

    /// <summary>Convierte los cambios de estado en jugadas y pide un clip para cada una.</summary>
    class Cs2Plays
    {
        class Kill { public long Time; public bool Headshot, Knife, Zeus; public string Weapon, Type; }
        /// <summary>Posible clutch de la ronda que acaba de ganarse, a la espera de leer la imagen.</summary>
        class Clutch { public int Rivals = -1; public long Start, FirstKill, Over; public List<Kill> Kills; public int Total; }
        class Shot { public long Time; public int Count; public string Weapon, Type; }

        /// <summary>Nombre de la jugada, hora de inicio y hora de fin.</summary>
        public Action<string, long, long> Found;

        /// <summary>
        /// Ronda ganada en la que se jugo: inicio, ultimo momento vivo, si se iba de CT y a quien avisar
        /// de cuantos rivales quedaban al quedarse solo (0 si no hubo clutch) y cuando fue. Hay que avisar siempre.
        /// </summary>
        public Action<long, long, bool, Action<int, long>> RoundWon;

        public string MapsDir;
        public volatile bool InWorkshop;
        string mapName;
        bool mapIsWorkshop;

        readonly object sync = new object();
        HashSet<string> wanted = new HashSet<string>();
        long before, after, keep;

        readonly List<Kill> kills = new List<Kill>();
        readonly List<Shot> shots = new List<Shot>();
        Dictionary<string, int> ammo = new Dictionary<string, int>();
        int lastKills = -1, lastHeadshots, total, aceSize = 5, grenades;
        long lastGrenade, lastUpdate, activeSince, awaySince;
        string active = "", activeType = "";
        bool closing;

        string team;
        long roundStart, diedAt, firstKill, overSince;
        bool playing, roundDone, waitBomb;
        Clutch clutch;

        public void Configure(Config c, int keepSeconds)
        {
            lock (sync)
            {
                wanted = new HashSet<string>(c.Plays.Split(','));
                before = c.Before * Clock.Second; after = c.After * Clock.Second; keep = keepSeconds * Clock.Second;
            }
        }

        public void Update(object j, long now)
        {
            lock (sync)
            {
                lastUpdate = now;
                string mode = Json.Str(j, "map", "mode"), phase = Json.Str(j, "round", "phase");
                InWorkshop = mode != null && IsWorkshop(Json.Str(j, "map", "name"));
                // En calentamiento, deathmatch o carrera de armas saldria un clip cada pocos segundos.
                bool ignore = InWorkshop || mode == "deathmatch" || mode == "gungameprogressive" || mode == "training"
                    || Json.Str(j, "map", "phase") == "warmup";
                if (mode == null || ignore) { closing = true; lastKills = -1; awaySince = 0; playing = waitBomb = false; Flush(now); return; }
                aceSize = mode == "scrimcomp2v2" ? 2 : 5;

                // Al morir, el juego pasa a informar del jugador al que se esta mirando: esas kills no son tuyas.
                string me = Json.Str(j, "provider", "steamid");
                bool isMe = me != null && Json.Str(j, "player", "steamid") == me && Json.Get(j, "player", "state") != null;
                TrackRound(j, phase, isMe, now);
                if (!isMe)
                {
                    // La cuenta se conserva: al volver a informar de ti, el juego puede traer una kill hecha mientras tanto.
                    if (phase != "live" && phase != "over") lastKills = -1;
                    if (awaySince == 0) awaySince = now;
                    closing = lastKills < 0 || AwayLong(now);
                    Flush(now);
                    return;
                }

                int k = Json.Int(j, "player", "state", "round_kills"), hs = Json.Int(j, "player", "state", "round_killhs");
                if (lastKills >= 0 && k < lastKills) { closing = true; Flush(now, true); } // ronda nueva
                ReadWeapons(j, now);

                if (lastKills >= 0 && k > lastKills)
                {
                    int heads = Math.Max(0, hs - lastHeadshots);
                    // Si la kill llega tarde no se sabe con que arma fue: cuenta, pero no como cuchillo, Zeus ni one tap.
                    bool late = awaySince != 0 && now - awaySince > Clock.Second / 2;
                    for (int i = lastKills; i < k; i++) kills.Add(late ? new Kill { Time = now } : MakeKill(now, heads-- > 0));
                    total = k;
                    if (firstKill == 0) firstKill = now;
                }
                lastKills = k; lastHeadshots = hs; awaySince = 0;
                // Tras ganar o perder la ronda aun se puede matar a alguien: se espera a que empiece la siguiente.
                if (phase != "over") overSince = 0; else if (overSince == 0) overSince = now;
                closing = phase == "freezetime" || Json.Str(j, "map", "phase") == "gameover"
                    || overSince != 0 && now - overSince > 10 * Clock.Second || Json.Int(j, "player", "state", "health") == 0 && !waitBomb;
                Flush(now);
            }
        }

        /// <summary>Una ausencia corta puede ser solo un aviso incompleto: no se cierra la ronda todavia.</summary>
        bool AwayLong(long now) { return awaySince != 0 && !waitBomb && now - awaySince > 3 * Clock.Second; }

        void TrackRound(object j, string phase, bool isMe, long now)
        {
            if (phase == "freezetime" || phase == "live" && roundDone)
            {
                roundStart = now; firstKill = 0; diedAt = 0; playing = false; roundDone = false;
            }
            if (phase == "live")
            {
                if (isMe && Json.Int(j, "player", "state", "health") > 0)
                {
                    playing = true; diedAt = 0;
                    team = Json.Str(j, "player", "team");
                }
                else if (playing && diedAt == 0) diedAt = now;
            }
            // Muerto con la bomba puesta aun se puede ganar un clutch: las jugadas esperan al final de la ronda.
            waitBomb = phase == "live" && playing && diedAt != 0 && team == "T" && wanted.Contains("clutch")
                && Json.Str(j, "round", "bomb") == "planted";
            string winner = Json.Str(j, "round", "win_team");
            if (phase != "over" || roundDone || winner == null) return;
            roundDone = true;
            if (!playing || winner != team || !wanted.Contains("clutch") || RoundWon == null) return;
            if (Json.Str(j, "map", "mode") == "casual") return; // hay hasta 10 vivos y solo se leen numeros del 0 al 5
            var cl = clutch = new Clutch { FirstKill = firstKill, Over = now };
            RoundWon(Math.Max(roundStart, now - keep), diedAt != 0 ? diedAt : now, team == "CT", (rivals, start) =>
            {
                lock (sync)
                {
                    cl.Rivals = rivals; cl.Start = start;
                    if (cl.Kills != null) Emit(cl.Kills, cl.Total, cl); // la ronda ya se habia cerrado
                }
            });
        }

        /// <summary>
        /// CS2 da solo el nombre del mapa ("aim_rush"), sin decir que es del workshop. Los oficiales
        /// vienen con el juego en su carpeta de mapas; los del workshop se descargan en otro sitio.
        /// </summary>
        bool IsWorkshop(string map)
        {
            if (map == null || MapsDir == null || !Directory.Exists(MapsDir)) return false;
            if (map == mapName) return mapIsWorkshop;
            mapName = map;
            return mapIsWorkshop = map.IndexOfAny(new[] { '/', '\\' }) >= 0 || !File.Exists(Path.Combine(MapsDir, map + ".vpk"));
        }

        void ReadWeapons(object j, long now)
        {
            var list = Json.Get(j, "player", "weapons") as Dictionary<string, object>;
            if (list == null) return;
            var current = new Dictionary<string, int>();
            int nades = 0;
            string name = "", type = "";
            foreach (object w in list.Values)
            {
                string n = Json.Str(w, "name") ?? "", t = Json.Str(w, "type") ?? "", st = Json.Str(w, "state");
                if (st == "active" || st == "reloading") { name = n; type = t; }
                if (t == "Grenade") nades += Math.Max(1, Json.Int(w, "ammo_reserve"));
                if (Json.Get(w, "ammo_clip") == null) continue;
                int clip = Json.Int(w, "ammo_clip"), old;
                current[n] = clip;
                if (ammo.TryGetValue(n, out old) && clip < old) shots.Add(new Shot { Time = now, Count = old - clip, Weapon = n, Type = t });
            }
            if (nades < grenades) lastGrenade = now;
            if (name != active) activeSince = now;
            grenades = nades; ammo = current; active = name; activeType = type;
            shots.RemoveAll(s => s.Time < now - 300 * Clock.Second);
        }

        Kill MakeKill(long now, bool headshot)
        {
            var k = new Kill { Time = now, Headshot = headshot, Weapon = active, Type = activeType };
            Shot last = shots.Count > 0 ? shots[shots.Count - 1] : null;
            if (last != null && now - last.Time < Clock.Second * 6 / 10) { k.Weapon = last.Weapon; k.Type = last.Type; }
            k.Zeus = k.Weapon == "weapon_taser";
            // Con el cuchillo en la mano tambien se puede matar con una granada lanzada antes, o cambiar de arma justo tras disparar.
            k.Knife = k.Type == "Knife" && now - activeSince > Clock.Second / 4 && now - lastGrenade > 9 * Clock.Second;
            return k;
        }

        /// <summary>Headshot con una sola bala, sin otros disparos alrededor. Francotiradores y escopetas no cuentan.</summary>
        bool IsOneTap(Kill k)
        {
            if (!k.Headshot || k.Type != "Rifle" && k.Type != "Pistol" && k.Type != "Submachine Gun" && k.Type != "Machine Gun") return false;
            int n = 0;
            foreach (var s in shots)
                if (s.Weapon == k.Weapon && s.Time >= k.Time - Clock.Second * 12 / 10 && s.Time <= k.Time + Clock.Second * 15 / 100) n += s.Count;
            return n == 1;
        }

        public void Tick()
        {
            lock (sync)
            {
                if (kills.Count > 0 && Clock.Now - lastUpdate > 40 * Clock.Second) closing = true; // juego cerrado
                if (AwayLong(Clock.Now)) closing = true;
                Flush(Clock.Now);
            }
        }

        void Flush(long now, bool force = false)
        {
            if (kills.Count == 0) { if (closing) { total = 0; if (clutch != null) Close(); } return; }
            bool settled = now >= kills[kills.Count - 1].Time + after;
            if (closing && settled || force) { Close(); total = 0; return; }

            // Rondas largas: pedir el clip antes de que el principio de la jugada salga del bufer.
            while (settled && kills.Count > 0 && kills[0].Time - before < now - keep + 6 * Clock.Second)
            {
                if (Emit(kills, total, null)) { kills.Clear(); return; }
                kills.RemoveAt(0);
            }
        }

        string Tier(int n) { return n >= aceSize ? "Ace" : n == 4 ? "4K" : n == 3 ? "3K" : null; }

        List<string> Specials(Kill k)
        {
            var r = new List<string>();
            if (k.Knife && wanted.Contains("cuchillo")) r.Add(L.T("Cuchillo", "Knife"));
            if (k.Zeus && wanted.Contains("zeus")) r.Add("Zeus");
            return r;
        }

        /// <summary>Ronda terminada: pide sus clips, o los deja para cuando se sepa si hubo clutch.</summary>
        void Close()
        {
            var cl = clutch;
            clutch = null;
            if (cl != null && cl.Rivals < 0) { cl.Kills = new List<Kill>(kills); cl.Total = total; }
            else Emit(kills, total, cl);
            kills.Clear();
        }

        /// <summary>
        /// Un solo clip por ronda, con todas las jugadas en el nombre: de la primera kill a la ultima o, si hubo clutch,
        /// hasta el final de la ronda. En un clutch se indica siempre el 3K, 4K o ace, que decide la carpeta.
        /// Con one taps se dice cuantos fueron y, si el nombre no lo indica ya, cuantas kills hay: "One Tap x2 3K".
        /// </summary>
        bool Emit(List<Kill> list, int count, Clutch cl)
        {
            var labels = new List<string>();
            bool isClutch = cl != null && cl.Rivals > 0;
            if (isClutch) labels.Add("Clutch 1v" + cl.Rivals);
            string tier = list.Count > 0 ? Tier(count) : null;
            bool tiered = tier != null && (isClutch || wanted.Contains(tier.ToLowerInvariant()));
            if (tiered) labels.Add(tier);
            foreach (var k in list)
                foreach (string s in Specials(k)) if (!labels.Contains(s)) labels.Add(s);
            int taps = wanted.Contains("onetap") ? list.FindAll(IsOneTap).Count : 0;
            if (taps > 0) labels.Add("One Tap" + (taps > 1 ? " x" + taps : "") + (tiered ? "" : " " + list.Count + "K"));
            if (labels.Count == 0) return false;

            long from = long.MaxValue, to = 0;
            if (list.Count > 0) { from = list[0].Time; to = list[list.Count - 1].Time; }
            if (isClutch)
            {
                from = Math.Min(from, cl.FirstKill != 0 ? Math.Min(cl.Start, cl.FirstKill) : cl.Start);
                to = Math.Max(to, cl.Over);
            }
            Found(string.Join(" + ", labels.ToArray()), from - before, to + after);
            return true;
        }
    }

    /// <summary>Lector de JSON minimo: evita cargar System.Web solo para esto.</summary>
    static class Json
    {
        public static object Get(object o, params string[] path)
        {
            foreach (string p in path)
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }
        public static string Str(object o, params string[] path) { return Get(o, path) as string; }
        public static int Int(object o, params string[] path) { object v = Get(o, path); return v is double ? (int)(double)v : 0; }

        public static object Parse(string s) { int i = 0; return Value(s, ref i, 0); }

        static void Space(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i, int depth)
        {
            if (depth > 32) throw new FormatException();
            Space(s, ref i);
            char c = s[i];
            if (c == '"') return Text(s, ref i);
            if (c == '{' || c == '[')
            {
                char end = c == '{' ? '}' : ']';
                var d = new Dictionary<string, object>();
                var l = new List<object>();
                i++;
                while (true)
                {
                    Space(s, ref i);
                    if (s[i] == end) { i++; break; }
                    if (s[i] == ',') { i++; continue; }
                    if (end == ']') { l.Add(Value(s, ref i, depth + 1)); continue; }
                    string k = Text(s, ref i);
                    Space(s, ref i);
                    if (s[i++] != ':') throw new FormatException();
                    d[k] = Value(s, ref i, depth + 1);
                }
                return end == '}' ? (object)d : l;
            }
            int a = i;
            while (i < s.Length && ",]} \t\r\n".IndexOf(s[i]) < 0) i++;
            if (i == a) throw new FormatException();
            string w = s.Substring(a, i - a);
            if (w == "true") return true;
            if (w == "false") return false;
            if (w == "null") return null;
            return double.Parse(w, CultureInfo.InvariantCulture);
        }

        static string Text(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException();
            var b = new StringBuilder();
            for (i++; s[i] != '"'; i++)
            {
                if (s[i] != '\\') { b.Append(s[i]); continue; }
                char e = s[++i];
                if (e == 'u') { b.Append((char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber)); i += 4; }
                else b.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e == 'r' ? '\r' : e);
            }
            i++;
            return b.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Clipeo
{
    /// <summary>
    /// Averigua a que juego pertenece la ventana activa. Primero por la biblioteca donde esta instalado
    /// (Steam, Epic, Xbox...) y, si no, por ser un programa a pantalla completa que no sea navegador, video, etc.
    /// </summary>
    static class Game
    {
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "brave", "firefox", "msedge", "opera", "vivaldi", "zen", "arc", "explorer", "discord", "spotify", "vlc", "mpv",
            "mpc-hc", "mpc-hc64", "mpc-be64", "potplayermini64", "wmplayer", "microsoft.media.player", "photos", "applicationframehost",
            "obs64", "medal", "medalencoder", "clipeo", "vistazo", "reproductor", "ffplay", "steam", "steamwebhelper", "epicgameslauncher", "eadesktop",
            "upc", "ubisoftconnect", "battle.net", "riotclientservices", "riotclientux", "galaxyclient", "xboxpcapp", "gamebar",
            "nvidia overlay", "nvidia app", "powerpnt", "winword", "excel", "acrobat", "code", "devenv", "claude", "windowsterminal",
            "mstsc", "parsec", "anydesk", "teamviewer", "lockapp", "searchhost", "startmenuexperiencehost", "shellexperiencehost",
            "wallpaper32", "wallpaper64", "soundpad", "blender", "dwm", "scrnsave", "stremio", "telegram", "whatsapp", "teams", "zoom"
        };

        // Carpetas de biblioteca: lo siguiente en la ruta es el nombre del juego.
        static readonly Regex Library = new Regex(
            @"\\(?:steamapps\\common|Epic Games|Riot Games|XboxGames|EA Games|Origin Games|GOG Games|GOG Galaxy\\Games|Rockstar Games|Ubisoft Game Launcher\\games)\\([^\\]+)\\",
            RegexOptions.IgnoreCase);
        static readonly Regex NotInLibrary = new Regex(@"^(Launcher|Riot Client|DirectXRedist|GameSave|Steamworks Shared|Social Club|SteamVR|wallpaper_engine)$",
            RegexOptions.IgnoreCase);
        static readonly Regex Generic = new Regex(@"unreal|unity|bootstrap|shipping|launcher|java|openjdk|windows|electron|^game$|^client$", RegexOptions.IgnoreCase);

        static uint cachedPid;
        static string cachedPath;
        static string cachedName; // nombre segun la biblioteca, o null

        /// <summary>Nombre del juego que esta en primer plano, o null.</summary>
        public static string Current()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return null;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            if (pid != cachedPid)
            {
                cachedPid = pid;
                cachedPath = ProcessPath(pid);
                cachedName = cachedPath == null ? null : FromLibrary(cachedPath);
            }
            string exe = cachedPath == null ? "" : Path.GetFileNameWithoutExtension(cachedPath);
            if (NotGames.Contains(exe)) return null;
            if (cachedName != null) return cachedName;

            string title = Title(h);
            if (exe.StartsWith("RobloxPlayer", StringComparison.OrdinalIgnoreCase)) return "Roblox";
            if ((exe == "javaw" || exe == "java") && title.StartsWith("Minecraft")) return "Minecraft";
            return Native.IsFullscreen(h) ? FromProgram(cachedPath, exe, title) : null;
        }

        static string FromLibrary(string path)
        {
            Match m = Library.Match(path);
            if (!m.Success || NotInLibrary.IsMatch(m.Groups[1].Value)) return null;
            string folder = m.Groups[1].Value, name = null;
            try
            {
                name = m.Value.IndexOf("steamapps", StringComparison.OrdinalIgnoreCase) >= 0
                    ? SteamName(path.Substring(0, m.Index) + "\\steamapps", folder)
                    : EpicName(path);
            }
            catch (Exception) { } // sin manifiesto legible basta con el nombre de la carpeta
            return Clean(name) ?? Clean(BetterSpelling(path, folder));
        }

        /// <summary>"rocketleague" pasa a "Rocket League" si el propio programa lo escribe asi.</summary>
        static string BetterSpelling(string path, string folder)
        {
            var options = new List<string>();
            try
            {
                var v = FileVersionInfo.GetVersionInfo(path);
                options.Add(v.ProductName);
                options.Add(v.FileDescription);
            }
            catch (Exception) { }
            options.Add(Path.GetFileNameWithoutExtension(path));
            foreach (string o in options)
                if (o != null && o.Length > folder.Length && Normalize(o) == Normalize(folder)) return o;
            return folder;
        }

        static string SteamName(string steamapps, string folder)
        {
            foreach (string f in Directory.GetFiles(steamapps, "appmanifest_*.acf"))
            {
                string t = File.ReadAllText(f, Encoding.UTF8);
                Match dir = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\""), name = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\"");
                if (dir.Success && name.Success && dir.Groups[1].Value.Equals(folder, StringComparison.OrdinalIgnoreCase))
                    return name.Groups[1].Value;
            }
            return null;
        }

        static string EpicName(string path)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(dir)) return null;
            foreach (string f in Directory.GetFiles(dir, "*.item"))
            {
                string t = File.ReadAllText(f, Encoding.UTF8);
                Match loc = Regex.Match(t, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\""), name = Regex.Match(t, "\"DisplayName\"\\s*:\\s*\"([^\"]+)\"");
                if (!loc.Success || !name.Success) continue;
                string root = loc.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\').TrimEnd('\\') + "\\";
                if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return Regex.Unescape(name.Groups[1].Value);
            }
            return null;
        }

        static string FromProgram(string path, string exe, string title)
        {
            if (path != null)
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(path);
                    foreach (string s in new[] { v.ProductName, v.FileDescription })
                        if (!string.IsNullOrWhiteSpace(s) && !Generic.IsMatch(s)) return Clean(s);
                }
                catch (Exception) { }
            return Clean(title) ?? Clean(exe);
        }

        /// <summary>Deja un texto valido como nombre de carpeta, o null si no queda nada.</summary>
        static string Clean(string s)
        {
            if (s == null) return null;
            s = Regex.Replace(s, "[™®©]", "");
            s = Regex.Replace(s, "[\\\\/|]", "-");
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c.ToString(), "");
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '.', '-');
            if (s.Length > 80) s = s.Substring(0, 80).Trim(' ', '.');
            if (Regex.IsMatch(s, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase)) s = L.T("Juego ", "Game ") + s;
            return s.Length == 0 ? null : s;
        }

        static string Normalize(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s) if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
            return b.ToString();
        }

        /// <summary>
        /// Carpeta del juego dentro de la de clips. Reutiliza la que ya exista aunque cambien
        /// mayusculas, espacios o signos ("AmongUs" = "Among Us"); si no hay, se creara al guardar.
        /// </summary>
        public static string FolderFor(string root, string game)
        {
            if (game == null) return root;
            string key = Normalize(game), exact = Path.Combine(root, game);
            try
            {
                if (!Directory.Exists(exact) && key.Length > 0 && Directory.Exists(root))
                    foreach (string d in Directory.GetDirectories(root))
                        if (Normalize(Path.GetFileName(d)) == key) return d;
            }
            catch (Exception) { } // sin permiso o desconectada: al guardar se vera
            return exact;
        }

        // ---- Win32 ----
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder s, ref int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);

        static string ProcessPath(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid); // permiso minimo: solo consultar la ruta
            if (p == IntPtr.Zero) return null;
            var sb = new StringBuilder(1024);
            int n = sb.Capacity;
            bool ok = QueryFullProcessImageNameW(p, 0, sb, ref n);
            CloseHandle(p);
            return ok ? sb.ToString() : null;
        }

        static string Title(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetWindowTextW(h, sb, 256);
            return sb.ToString();
        }
    }
}

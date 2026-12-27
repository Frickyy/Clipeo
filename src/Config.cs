using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Clipeo
{
    class Config
    {
        public const int MinSeconds = 5, MaxSeconds = 1800, MinMbps = 1, MaxMbps = 150, MaxVolume = 200;

        public int Seconds = 60;
        public int Height = 0;            // 0 = nativa
        public int Fps = 60;
        public int Mbps = 25;
        public string Codec = "h264";     // h264 | hevc
        public int AudioKbps = 192;
        public string Monitor = "";       // "" = principal
        public bool PcAudio = true;
        public bool Mic = false;
        public int PcVolume = 100, MicVolume = 100;  // % en los clips; no toca el volumen de Windows
        public string PcDevice = "", MicDevice = ""; // id de Windows; "" = predeterminado
        public bool Cursor = true;
        public bool GameOnly = false;
        public bool Sound = true;
        public bool CloseTold = false;    // ya se aviso que al cerrar la ventana sigue abierto
        public bool AutoClip = true;      // jugadas de CS2
        public string Plays = "ace,4k,3k,clutch,onetap,cuchillo,zeus";
        public int Before = 7, After = 3; // margen de las jugadas, en segundos
        public bool RocketClip = false;   // jugadas de Rocket League; apagado porque cambia un ajuste del juego
        public string RocketWanted = "gol,hattrick,extra,epica"; // sin las que pasan a cada rato
        public int RocketBefore = 7, RocketAfter = 3;
        public string Language = "";      // "" = el de Windows; si no, es | en
        public bool Voice = false;        // clip al decir una frase
        public bool OnlyMe = false;       // solo con la voz de huella.txt
        public string Phrases = "that,eso,clip,clipeo,saca";
        public string Token = Guid.NewGuid().ToString("N");
        public Keys Hotkey = Keys.F8;
        public static string DefaultFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clipeo"); } }
        public string Folder = DefaultFolder;

        static string FilePath { get { return Path.Combine(Application.StartupPath, "clipeo.ini"); } }

        public static bool FirstRun { get { return !File.Exists(FilePath); } }

        public Config Clone() { return (Config)MemberwiseClone(); }

        /// <summary>True si el cambio obliga a reiniciar la captura.</summary>
        public bool NeedsRestart(Config o)
        {
            return Height != o.Height || Fps != o.Fps || Mbps != o.Mbps || Codec != o.Codec || Monitor != o.Monitor
                || PcDevice != o.PcDevice || MicDevice != o.MicDevice || PcAudio != o.PcAudio || Mic != o.Mic || Cursor != o.Cursor;
        }

        public static Config Load()
        {
            var c = new Config();
            if (!File.Exists(FilePath)) return c;
            foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq < 1) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                int n; int.TryParse(v, out n);
                switch (k)
                {
                    case "segundos": c.Seconds = Clamp(n, MinSeconds, MaxSeconds); break;
                    case "altura": c.Height = n == 0 ? 0 : Clamp(n, 240, 4320); break;
                    case "fps": c.Fps = Clamp(n, 10, 240); break;
                    case "mbps": c.Mbps = Clamp(n, MinMbps, MaxMbps); break;
                    case "codec": c.Codec = v == "hevc" ? "hevc" : "h264"; break;
                    case "audio_kbps": c.AudioKbps = Clamp(n, 64, 320); break;
                    case "monitor": c.Monitor = v; break;
                    case "audio_pc": c.PcAudio = n == 1; break;
                    case "microfono": c.Mic = n == 1; break;
                    case "volumen_pc": c.PcVolume = Clamp(n, 0, MaxVolume); break;
                    case "volumen_microfono": c.MicVolume = Clamp(n, 0, MaxVolume); break;
                    case "dispositivo_pc": c.PcDevice = v; break;
                    case "dispositivo_microfono": c.MicDevice = v; break;
                    case "cursor": c.Cursor = n == 1; break;
                    case "solo_juegos": c.GameOnly = n == 1; break;
                    case "sonido": c.Sound = n == 1; break;
                    case "aviso_cierre": c.CloseTold = n == 1; break;
                    case "cs2_auto": c.AutoClip = n == 1; break;
                    case "cs2_jugadas": c.Plays = v; break;
                    case "cs2_antes": c.Before = Clamp(n, 0, 30); break;
                    case "cs2_despues": c.After = Clamp(n, 0, 30); break;
                    case "rocket_auto": c.RocketClip = n == 1; break;
                    case "rocket_jugadas": c.RocketWanted = v; break;
                    case "rocket_antes": c.RocketBefore = Clamp(n, 1, 30); break; // con 0 y 0 no quedaria clip
                    case "rocket_despues": c.RocketAfter = Clamp(n, 0, 30); break;
                    case "idioma": c.Language = v; break;
                    case "voz": c.Voice = n == 1; break;
                    case "voz_propia": c.OnlyMe = n == 1; break;
                    case "voz_frases": c.Phrases = v; break;
                    case "cs2_clave": if (v.Length > 0) c.Token = v; break;
                    case "atajo": if (n != 0) c.Hotkey = (Keys)n; break;
                    case "carpeta": if (v.Length > 0) c.Folder = v; break;
                }
            }
            return c;
        }

        public void Save()
        {
            var l = new List<string>();
            l.Add("segundos=" + Seconds);
            l.Add("altura=" + Height);
            l.Add("fps=" + Fps);
            l.Add("mbps=" + Mbps);
            l.Add("codec=" + Codec);
            l.Add("audio_kbps=" + AudioKbps);
            l.Add("monitor=" + Monitor);
            l.Add("audio_pc=" + (PcAudio ? 1 : 0));
            l.Add("microfono=" + (Mic ? 1 : 0));
            l.Add("volumen_pc=" + PcVolume);
            l.Add("volumen_microfono=" + MicVolume);
            l.Add("dispositivo_pc=" + PcDevice);
            l.Add("dispositivo_microfono=" + MicDevice);
            l.Add("cursor=" + (Cursor ? 1 : 0));
            l.Add("solo_juegos=" + (GameOnly ? 1 : 0));
            l.Add("sonido=" + (Sound ? 1 : 0));
            l.Add("aviso_cierre=" + (CloseTold ? 1 : 0));
            l.Add("cs2_auto=" + (AutoClip ? 1 : 0));
            l.Add("cs2_jugadas=" + Plays);
            l.Add("cs2_antes=" + Before);
            l.Add("cs2_despues=" + After);
            l.Add("rocket_auto=" + (RocketClip ? 1 : 0));
            l.Add("rocket_jugadas=" + RocketWanted);
            l.Add("rocket_antes=" + RocketBefore);
            l.Add("rocket_despues=" + RocketAfter);
            l.Add("idioma=" + Language);
            l.Add("voz=" + (Voice ? 1 : 0));
            l.Add("voz_propia=" + (OnlyMe ? 1 : 0));
            l.Add("voz_frases=" + Phrases);
            l.Add("cs2_clave=" + Token);
            l.Add("atajo=" + (int)Hotkey);
            l.Add("carpeta=" + Folder);
            File.WriteAllLines(FilePath, l.ToArray(), Encoding.UTF8);
        }

        public static int Clamp(int v, int lo, int hi) { return Math.Max(lo, Math.Min(hi, v)); }

        // ---- Inicio con Windows ----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string RunValue { get { return "\"" + Application.ExecutablePath + "\" --tray"; } }

        public static bool AutoStart
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && RunValue.Equals(k.GetValue("Clipeo") as string, StringComparison.OrdinalIgnoreCase);
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("Clipeo", RunValue);
                    else k.DeleteValue("Clipeo", false);
                }
            }
        }

        public static string HotkeyText(Keys k)
        {
            string s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl + ";
            if ((k & Keys.Alt) != 0) s += "Alt + ";
            if ((k & Keys.Shift) != 0) s += L.T("Mayús + ", "Shift + ");
            Keys c = k & Keys.KeyCode;
            if (c >= Keys.D0 && c <= Keys.D9) return s + (char)('0' + (c - Keys.D0));
            return s + c;
        }

        public static string TimeText(int sec)
        {
            if (sec < 60) return sec + " s";
            return sec / 60 + " min" + (sec % 60 == 0 ? "" : " " + sec % 60 + " s");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Clipeo
{
    /// <summary>
    /// Huella de la voz del usuario: una por frase, porque comparar la misma frase acierta mucho mas. Son numeros
    /// que describen el timbre, no grabaciones, y se quedan en este PC, junto al programa.
    /// </summary>
    class VoiceProfile
    {
        readonly Dictionary<string, float[]> prints = new Dictionary<string, float[]>();
        float[] all;
        float limit;

        static string FilePath { get { return Path.Combine(Application.StartupPath, "huella.txt"); } }
        public static bool Exists { get { return File.Exists(FilePath); } }
        public static void Delete() { File.Delete(FilePath); }

        /// <summary>Arma la huella con varias repeticiones de cada frase.</summary>
        public static VoiceProfile Build(Dictionary<string, List<float[]>> samples)
        {
            var p = new VoiceProfile();
            double sum = 0;
            int n = 0;
            foreach (var s in samples)
            {
                if (s.Value.Count == 0) continue;
                p.prints[s.Key] = Mean(s.Value);
                if (s.Value.Count < 2) continue;
                // Cada repeticion contra las demas: cuanto se parece esta voz a si misma con este microfono.
                foreach (var one in s.Value)
                {
                    sum += SpeakerModel.Compare(one, Mean(s.Value.FindAll(x => x != one)));
                    n++;
                }
            }
            p.limit = n == 0 ? 0.5f : Math.Max(0.45f, Math.Min(0.6f, (float)(sum / n) * 0.72f));
            p.Prepare();
            return p;
        }

        void Prepare() { all = Mean(new List<float[]>(prints.Values)); }

        static float[] Mean(List<float[]> v)
        {
            var r = new float[v[0].Length];
            foreach (var x in v) for (int i = 0; i < r.Length; i++) r[i] += x[i];
            return SpeakerModel.Normalize(r);
        }

        /// <summary>Si la voz se parece lo suficiente. "score" va de 0 a 1.</summary>
        public bool Matches(string phrase, float[] print, out float score)
        {
            float[] mine;
            bool same = prints.TryGetValue(phrase, out mine);
            score = SpeakerModel.Compare(print, same ? mine : all);
            return score >= limit;
        }

        public void Save()
        {
            var l = new List<string>();
            l.Add("limite=" + limit.ToString("R", CultureInfo.InvariantCulture));
            foreach (var p in prints)
                l.Add(p.Key + "=" + string.Join(" ", Array.ConvertAll(p.Value, x => x.ToString("R", CultureInfo.InvariantCulture))));
            File.WriteAllLines(FilePath, l.ToArray(), Encoding.UTF8);
        }

        /// <summary>Null si no hay huella o no se puede leer.</summary>
        public static VoiceProfile Load()
        {
            try
            {
                if (!Exists) return null;
                var p = new VoiceProfile();
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 1) continue;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                    if (k == "limite") p.limit = float.Parse(v, CultureInfo.InvariantCulture);
                    else p.prints[k] = Array.ConvertAll(v.Split(' '), x => float.Parse(x, CultureInfo.InvariantCulture));
                }
                if (p.prints.Count == 0 || p.limit <= 0) return null;
                p.Prepare();
                return p;
            }
            catch (Exception) { return null; }
        }
    }
}

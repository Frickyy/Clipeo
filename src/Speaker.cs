using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Windows.AI.MachineLearning;

namespace Clipeo
{
    /// <summary>
    /// Convierte un trozo de voz en una huella de su timbre. Usa el motor de modelos que trae Windows (WinML)
    /// y el archivo voz.onnx: ResNet34 de WeSpeaker, entrenado con miles de voces.
    /// </summary>
    class SpeakerModel : IDisposable
    {
        const int Window = 400, Hop = 160, Fft = 512, Mels = 80; // 25 y 10 ms a 16 kHz
        static readonly float[] Shape = MakeWindow();
        static readonly float[][] Bank = MakeBank();

        readonly LearningModel model;
        readonly LearningModelSession session;

        public static string FilePath { get { return Path.Combine(Application.StartupPath, "voz.onnx"); } }

        public SpeakerModel(string path)
        {
            model = LearningModel.LoadFromFilePath(path);
            session = new LearningModelSession(model, new LearningModelDevice(LearningModelDeviceKind.Cpu));
        }

        public void Dispose() { session.Dispose(); model.Dispose(); }

        /// <summary>Huella de largo 1, o null si hay menos de 0,2 s de voz.</summary>
        public float[] Embed(short[] pcm)
        {
            pcm = Trim(pcm);
            if (pcm.Length < 3200) return null;
            int frames;
            float[] feats = Features(pcm, out frames);
            var binding = new LearningModelBinding(session);
            binding.Bind("feats", TensorFloat.CreateFromArray(new long[] { 1, frames, Mels }, feats));
            var o = (TensorFloat)session.Evaluate(binding, "").Outputs["embs"];
            var r = new List<float>(o.GetAsVectorView()).ToArray();
            return Normalize(r);
        }

        public static float[] Normalize(float[] v)
        {
            double s = 0;
            foreach (float x in v) s += x * x;
            s = Math.Sqrt(s) + 1e-9;
            var r = new float[v.Length];
            for (int i = 0; i < v.Length; i++) r[i] = (float)(v[i] / s);
            return r;
        }

        /// <summary>Parecido entre dos huellas: 1 es identico y cerca de 0, voces distintas.</summary>
        public static float Compare(float[] a, float[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
            return (float)s;
        }

        /// <summary>Quita el silencio de las puntas, que no dice nada de quien habla.</summary>
        static short[] Trim(short[] p)
        {
            const int step = 160;
            int n = p.Length / step;
            var level = new double[n];
            double top = 0;
            for (int i = 0; i < n; i++)
            {
                double s = 0;
                for (int k = 0; k < step; k++) { double x = p[i * step + k]; s += x * x; }
                level[i] = Math.Sqrt(s / step);
                if (level[i] > top) top = level[i];
            }
            int a = 0, b = n - 1;
            while (a < b && level[a] < top * 0.05) a++;
            while (b > a && level[b] < top * 0.05) b--;
            a = Math.Max(0, a - 3); b = Math.Min(n - 1, b + 3);
            var r = new short[Math.Max(0, (b - a + 1) * step)];
            if (r.Length > 0) Array.Copy(p, a * step, r, 0, r.Length);
            return r;
        }

        /// <summary>Energia en 80 bandas mel cada 10 ms, sin su media: la misma cuenta que uso el modelo al entrenarse.</summary>
        static float[] Features(short[] pcm, out int frames)
        {
            frames = 1 + (pcm.Length - Window) / Hop;
            var o = new float[frames * Mels];
            var x = new double[Window];
            var re = new double[Fft];
            var im = new double[Fft];
            var mean = new double[Mels];
            for (int f = 0; f < frames; f++)
            {
                double dc = 0;
                for (int i = 0; i < Window; i++) { x[i] = pcm[f * Hop + i]; dc += x[i]; }
                dc /= Window;
                for (int i = 0; i < Window; i++) x[i] -= dc;
                for (int i = Window - 1; i > 0; i--) x[i] -= 0.97 * x[i - 1];
                x[0] -= 0.97 * x[0];
                Array.Clear(re, 0, Fft); Array.Clear(im, 0, Fft);
                for (int i = 0; i < Window; i++) re[i] = x[i] * Shape[i];
                Transform(re, im);
                for (int m = 0; m < Mels; m++)
                {
                    double e = 0;
                    float[] w = Bank[m];
                    for (int k = 0; k < w.Length; k++) if (w[k] != 0) e += w[k] * (re[k] * re[k] + im[k] * im[k]);
                    double l = Math.Log(Math.Max(e, 1.1920929e-7));
                    o[f * Mels + m] = (float)l;
                    mean[m] += l;
                }
            }
            for (int f = 0; f < frames; f++) for (int m = 0; m < Mels; m++) o[f * Mels + m] -= (float)(mean[m] / frames);
            return o;
        }

        static float[] MakeWindow()
        {
            var w = new float[Window];
            for (int i = 0; i < Window; i++) w[i] = (float)(0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (Window - 1)));
            return w;
        }

        static double Mel(double hz) { return 1127 * Math.Log(1 + hz / 700); }

        static float[][] MakeBank()
        {
            double lo = Mel(20), step = (Mel(8000) - lo) / (Mels + 1);
            var b = new float[Mels][];
            for (int m = 0; m < Mels; m++)
            {
                b[m] = new float[Fft / 2];
                double left = lo + m * step, centre = left + step, right = centre + step;
                for (int k = 0; k < Fft / 2; k++)
                {
                    double x = Mel(k * 16000.0 / Fft);
                    if (x > left && x < right) b[m][k] = (float)(x <= centre ? (x - left) / step : (right - x) / step);
                }
            }
            return b;
        }

        static void Transform(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double a = -2 * Math.PI / len;
                for (int k = 0; k < len / 2; k++)
                {
                    double c = Math.Cos(a * k), s = Math.Sin(a * k);
                    for (int i = k; i < n; i += len)
                    {
                        int q = i + len / 2;
                        double x = re[q] * c - im[q] * s, y = re[q] * s + im[q] * c;
                        re[q] = re[i] - x; im[q] = im[i] - y; re[i] += x; im[i] += y;
                    }
                }
            }
        }
    }
}

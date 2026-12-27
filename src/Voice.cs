using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Threading;

namespace Clipeo
{
    /// <summary>
    /// Escucha el microfono y avisa al oir una de las frases elegidas, dicha sola. Usa el reconocimiento de voz
    /// que trae Windows: todo ocurre en este PC, sin internet, y no se guarda nada de lo que se oye.
    /// </summary>
    class VoiceListener : IDisposable
    {
        public static readonly string[] Keys = { "that", "eso", "clip", "clipeo", "saca" };
        static readonly string[] SpanishNames = { "Clip that", "Clipeá eso", "Clip", "Clipeo", "Sacá clip" }, EnglishNames = { "Clip that", "Clip it", "Clip", "Clipeo", "Save clip" };
        public static string[] Names { get { return UseEnglish ? EnglishNames : SpanishNames; } }

        static RecognizerInfo Recognizer(string language)
        {
            foreach (var r in SpeechRecognitionEngine.InstalledRecognizers())
                if (r.Culture.TwoLetterISOLanguageName == language) return r;
            return null;
        }

        static readonly bool hasSpanish = Recognizer("es") != null, hasEnglish = Recognizer("en") != null;

        /// <summary>Las frases van en el idioma de Clipeo si Windows sabe reconocerlo; si no, en el otro.</summary>
        public static bool UseEnglish { get { return L.Code == "en" ? hasEnglish || !hasSpanish : hasEnglish && !hasSpanish; } }

        // Con y sin tilde. El reconocedor es en espanol: "that" se escribe tambien como suena.
        static readonly string[][] Spanish =
        {
            new[] { "clip that", "clip dat", "clip zat", "clip da" }, new[] { "clipeá eso", "clipea eso" },
            new[] { "clip" }, new[] { "clipeo" }, new[] { "sacá clip", "saca clip" }
        };

        // Palabras parecidas, para que compitan con las frases y no se confundan con ellas.
        static readonly string[] Similar =
        {
            "click", "rip", "chip", "tip", "flip", "trip", "ship", "kit", "sí", "mirá eso", "mira eso", "dejá eso", "deja eso",
            "creo", "tipo", "equipo", "limpio", "quiero", "clínica", "cliente", "saca", "sacá", "sacá click"
        };

        static readonly string[][] EnglishWords =
        {
            new[] { "clip that" }, new[] { "clip it" }, new[] { "clip" }, new[] { "clipeo", "clip ayo", "clip eh oh" }, new[] { "save clip", "save the clip" }
        };
        static readonly string[] EnglishSimilar =
        {
            "click", "click that", "click it", "rip", "chip", "tip", "flip", "flip that", "flip it", "trip", "ship", "kit", "clips", "clap", "clear",
            "skip", "skip that", "skip it", "keep it", "keep that", "grip", "slip", "lip", "save", "save it", "save that", "clean", "quit", "claim it", "get it"
        };

        const float MinConfidence = 0.6f;

        readonly string phrases;
        readonly Action<string, short[]> heard;
        readonly Pipe pipe = new Pipe();
        readonly Thread thread;
        long last;
        public long Gap = 3 * Clock.Second; // para no guardar dos clips si se repite la frase

        public volatile string Problem;
        public volatile bool Ready;
        public string Phrases { get { return phrases; } }
        public readonly bool English = UseEnglish;

        public static string NameOf(string key) { return Names[Array.IndexOf(Keys, key)]; }

        /// <summary>"heard" se llama desde otro hilo, con la clave de la frase y su audio a 16 kHz.</summary>
        public VoiceListener(string phrases, Action<string, short[]> heard)
        {
            this.phrases = phrases; this.heard = heard;
            thread = new Thread(Run) { IsBackground = true, Name = "voz" };
            thread.Start();
        }

        /// <summary>Audio de 48 kHz estereo de 16 bits. Con data = null, ese tiempo de silencio.</summary>
        public void Feed(byte[] data, int bytes)
        {
            if (Problem != null) return;
            int n = bytes / (AudioCapture.Frame * 3);
            var o = new byte[n * 2];
            if (data != null)
                for (int i = 0, p = 0; i < n; i++)
                {
                    int sum = 0; // 3 muestras de 2 canales por cada una de 16 kHz
                    for (int k = 0; k < 6; k++, p += 2) sum += (short)(data[p] | data[p + 1] << 8);
                    sum /= 6;
                    o[i * 2] = (byte)sum; o[i * 2 + 1] = (byte)(sum >> 8);
                }
            pipe.Add(o);
        }

        void Run()
        {
            try
            {
                RecognizerInfo info = Recognizer(English ? "en" : "es");
                if (info == null) { Problem = L.T("Falta el reconocimiento de voz en español de Windows", "Windows speech recognition is not installed"); pipe.Close(); return; }
                using (var engine = new SpeechRecognitionEngine(info))
                {
                    var on = new HashSet<string>(phrases.Split(','));
                    var words = new Choices();
                    // Las frases apagadas tambien se reconocen, para no tomarlas por otra que si lo este.
                    for (int i = 0; i < Keys.Length; i++)
                        foreach (string s in (English ? EnglishWords : Spanish)[i]) words.Add(new SemanticResultValue(s, on.Contains(Keys[i]) ? Keys[i] : ""));
                    foreach (string s in English ? EnglishSimilar : Similar) words.Add(new SemanticResultValue(s, ""));
                    engine.LoadGrammar(new Grammar(new GrammarBuilder(words) { Culture = info.Culture }) { Name = "frases" });
                    engine.LoadGrammar(new DictationGrammar()); // el resto de lo que se hable
                    engine.SpeechRecognized += (s, e) =>
                    {
                        if (e.Result.Grammar.Name != "frases" || e.Result.Confidence < MinConfidence) return;
                        string key = e.Result.Semantics.Value as string;
                        if (string.IsNullOrEmpty(key)) return;
                        if (last != 0 && Clock.Now - last < Gap) return;
                        last = Clock.Now;
                        heard(key, Samples(e.Result.Audio));
                    };
                    var done = new ManualResetEvent(false);
                    engine.RecognizeCompleted += delegate { done.Set(); };
                    engine.SetInputToAudioStream(pipe, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
                    engine.RecognizeAsync(RecognizeMode.Multiple);
                    Ready = true;
                    done.WaitOne(); // termina al cerrarse el audio
                    Ready = false;
                }
            }
            catch (Exception e) { Problem = L.T("Reconocimiento de voz: ", "Speech recognition: ") + e.Message; Ready = false; pipe.Close(); }
        }

        static short[] Samples(RecognizedAudio a)
        {
            if (a == null) return new short[0];
            using (var m = new MemoryStream())
            {
                a.WriteToAudioStream(m);
                var o = new short[m.Length / 2];
                Buffer.BlockCopy(m.ToArray(), 0, o, 0, o.Length * 2);
                return o;
            }
        }

        public void Dispose() { pipe.Close(); }

        /// <summary>Audio que va llegando. Cada lectura espera a tener todo lo pedido; al cerrarse, se acaba.</summary>
        class Pipe : Stream
        {
            readonly Queue<byte[]> queue = new Queue<byte[]>();
            int offset, size;
            long position;
            bool closed;

            public void Add(byte[] b)
            {
                lock (queue)
                {
                    if (closed || b.Length == 0 || size > 32000 * 10) return; // si se atrasa 10 s, se descarta
                    queue.Enqueue(b); size += b.Length;
                    Monitor.PulseAll(queue);
                }
            }

            public override int Read(byte[] buffer, int at, int count)
            {
                int got = 0;
                lock (queue)
                    while (got < count)
                    {
                        while (queue.Count == 0 && !closed) Monitor.Wait(queue);
                        if (closed) break;
                        byte[] b = queue.Peek();
                        int n = Math.Min(count - got, b.Length - offset);
                        Buffer.BlockCopy(b, offset, buffer, at + got, n);
                        got += n; offset += n; size -= n;
                        if (offset == b.Length) { queue.Dequeue(); offset = 0; }
                    }
                position += got;
                return got;
            }

            public override void Close() { lock (queue) { closed = true; queue.Clear(); size = 0; Monitor.PulseAll(queue); } }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { return -1; } }
            public override long Position { get { return position; } set { } }
            public override long Seek(long o, SeekOrigin from) { return position; }
            public override void SetLength(long v) { }
            public override void Flush() { }
            public override void Write(byte[] b, int o, int n) { }
        }
    }
}

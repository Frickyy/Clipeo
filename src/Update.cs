using System;
using System.Net;
using System.Text;

namespace Clipeo
{
    /// <summary>Mira en GitHub cual es la ultima version. Solo cuando se pide: Clipeo no se conecta a internet por su cuenta.</summary>
    static class Update
    {
        public const string Page = "https://github.com/Frickyy/Clipeo/releases/latest";
        const string Api = "https://api.github.com/repos/Frickyy/Clipeo/releases/latest";

        public static Version Mine { get { return Short(typeof(Update).Assembly.GetName().Version); } }

        /// <summary>Tarda lo que tarde la red: llamar fuera del hilo de la ventana.</summary>
        public static Version Latest()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2, que GitHub exige
            var r = (HttpWebRequest)WebRequest.Create(Api);
            r.UserAgent = "Clipeo"; // GitHub rechaza los pedidos sin nombre
            r.Timeout = r.ReadWriteTimeout = 10000;
            using (var a = r.GetResponse())
            using (var s = new System.IO.StreamReader(a.GetResponseStream(), Encoding.UTF8))
                return Read(s.ReadToEnd());
        }

        public static Version Read(string json)
        {
            string tag = Json.Str(Json.Parse(json), "tag_name");
            Version v;
            if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out v)) throw new FormatException(L.T("GitHub contestó algo que no entiendo", "Unexpected answer from GitHub"));
            return Short(v);
        }

        /// <summary>1.8 y 1.8.0.0 son la misma version, pero para .NET no.</summary>
        static Version Short(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

        public static string Text(Version v) { return v.Build > 0 ? v.ToString(3) : v.ToString(2); }
    }
}

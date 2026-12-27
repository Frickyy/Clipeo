using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Clipeo
{
    /// <summary>En esa carpeta no se puede escribir. El mensaje ya esta en palabras simples.</summary>
    class DiskException : IOException { public DiskException(string why) : base(why) { } }

    /// <summary>Lugar libre y fallos de disco, dichos de forma que se sepa que hacer.</summary>
    static class Disk
    {
        const long Spare = 20000000; // para no dejar el disco en cero

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetDiskFreeSpaceExW(string dir, out long free, out long total, out long all);

        /// <summary>Bytes libres. Si no se puede saber, se supone que alcanza.</summary>
        static long Free(string dir)
        {
            long free, total, all;
            return GetDiskFreeSpaceExW(dir.TrimEnd('\\') + "\\", out free, out total, out all) ? free : long.MaxValue;
        }

        /// <summary>Crea la carpeta temporal donde se arma el clip: en la de Windows o, si no entra, en la de los clips.</summary>
        public static string TempFolder(long size, string clips)
        {
            string name = "clipeo-" + Guid.NewGuid().ToString("N"), windows = Path.GetTempPath(), dir = Path.Combine(windows, name);
            if (Free(windows) < size + Spare)
            {
                string full = Full(windows);
                try { Directory.CreateDirectory(clips); } catch (Exception) { throw new DiskException(full); }
                if (Free(clips) < 2 * size + Spare) throw new DiskException(full); // ahi tiene que entrar tambien el clip
                dir = Path.Combine(clips, name);
            }
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Crea la carpeta y comprueba que el clip entre.</summary>
        public static void Prepare(string folder, long size)
        {
            try { Directory.CreateDirectory(folder); }
            catch (Exception e)
            {
                if (e is UnauthorizedAccessException) throw new DiskException(Denied(folder));
                throw new DiskException(Lost(folder) ?? e.Message);
            }
            if (Free(folder) < size + Spare) throw new DiskException(Full(folder));
        }

        /// <summary>Que le paso al disco segun ffmpeg, o null si el problema es otro.</summary>
        public static string Explain(string err, string folder)
        {
            if (err.Contains("No space left on device")) return Full(folder);
            if (err.Contains("Permission denied")) return Denied(folder);
            if (err.Contains("No such file or directory") || err.Contains("Input/output error") || err.Contains("No such device"))
                return Lost(folder) ?? L.T("Falló el disco al escribir en ", "The disk failed while writing to ") + folder;
            return null;
        }

        static string Full(string dir) { return L.T("No hay lugar en el disco ", "No space left on disk ") + Root(dir); }
        static string Denied(string dir) { return L.T("Windows no deja escribir en ", "Windows does not allow writing to ") + dir; }
        static string Lost(string dir) { return Directory.Exists(Path.GetPathRoot(dir)) ? null : L.T("No encuentro el disco ", "Cannot find disk ") + Root(dir); }
        static string Root(string dir) { return Path.GetPathRoot(dir).TrimEnd('\\'); }
    }
}

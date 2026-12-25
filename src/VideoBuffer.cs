using System;
using System.Collections.Generic;

namespace Clipeo
{
    /// <summary>Una ejecucion continua de ffmpeg. Convierte sus PTS a la hora del reloj comun.</summary>
    class Session
    {
        public string Key;                     // codec + tamano + fps: solo se unen sesiones iguales
        public long Offset = long.MaxValue;    // hora real = Pts + Offset
        public byte[] Pat, Pmt;
        public bool Ended;                     // ffmpeg ya no sigue: despues de su ultimo fotograma no se sabe que hubo
    }

    /// <summary>Grupo de imagenes: empieza en un fotograma clave, asi que se puede cortar en el.</summary>
    class Gop
    {
        public Session S;
        public long Pts, LastPts; // del primer y del ultimo fotograma
        public List<byte[]> Blocks = new List<byte[]>();
        public int Length;      // bytes escritos
        public int KeyLength;   // bytes del fotograma clave con el que empieza
        public int SafeLength;  // bytes hasta el ultimo fotograma completo
        public long Wall { get { return Pts + S.Offset; } }
        public long End { get { return LastPts + S.Offset; } }
    }

    /// <summary>
    /// Bufer circular en RAM con el video ya comprimido (MPEG-TS). Reutiliza los bloques,
    /// por lo que en regimen estable casi no reserva memoria nueva, y no escribe en disco.
    /// </summary>
    class VideoBuffer
    {
        const int BlockSize = 188 * 1394; // ~256 KB, multiplo del paquete TS
        const int VideoPid = 0x100, PmtPid = 0x1000;

        readonly object sync = new object();
        readonly LinkedList<Gop> gops = new LinkedList<Gop>();
        readonly Stack<byte[]> pool = new Stack<byte[]>();
        int pins;
        long blocks, loose;
        long fed;               // hora de los ultimos datos

        Session session;
        Gop cur;
        long lastPts;
        readonly byte[] partial = new byte[188];
        int partialLen;

        public int KeepSeconds = 60;
        public long Bytes { get { return blocks * BlockSize; } }
        public long Loose { get { return loose * BlockSize; } } // soltado desde el principio: le queda a .NET devolverlo
        public bool InUse { get { return pins > 0; } }          // hay un clip guardandose

        public void BeginSession(string key)
        {
            lock (sync)
            {
                if (session != null && session.Key != key) ClearLocked();
                EndSession();
                session = new Session { Key = key };
                cur = null; partialLen = 0; lastPts = 0;
            }
        }

        /// <summary>Con "still", la pantalla estuvo quieta hasta ahora: la ultima imagen vale hasta este momento.</summary>
        public void EndSession(bool still = false)
        {
            lock (sync)
            {
                Settle();
                if (session == null || session.Ended) return;
                if (still && cur != null) cur.LastPts = Math.Max(cur.LastPts, Clock.Now - session.Offset);
                session.Ended = true;
            }
        }

        /// <summary>Un fotograma se da por entero al empezar el siguiente. Con la pantalla quieta, cuando hace rato que no llega nada.</summary>
        void Settle()
        {
            if (cur != null && !session.Ended && Clock.Now - fed > Clock.Second / 5) cur.SafeLength = cur.Length;
        }

        public void Clear() { lock (sync) { ClearLocked(); pool.Clear(); } }

        void ClearLocked()
        {
            while (gops.Count > 0) DropFirst();
            cur = null;
        }

        void DropFirst()
        {
            Gop g = gops.First.Value;
            gops.RemoveFirst();
            blocks -= g.Blocks.Count;
            // Si hay un clip guardandose puede estar leyendo estos bloques: no se reciclan.
            if (pins == 0) foreach (var b in g.Blocks) pool.Push(b); else loose += g.Blocks.Count;
            // Cada segundo pesa distinto: se guarda algo de reserva para el que sigue y se suelta el resto.
            for (; pool.Count > 32 + blocks / 8; loose++) pool.Pop();
        }

        public double BufferedSeconds
        {
            get
            {
                lock (sync)
                {
                    if (gops.Count == 0) return 0;
                    return Math.Max(0, (Clock.Now - gops.First.Value.Wall) / (double)Clock.Second);
                }
            }
        }

        /// <summary>Hay imagen de ese momento en adelante, aunque ahora mismo no este llegando.</summary>
        public bool Has(long from)
        {
            lock (sync) return gops.Count > 0 && (gops.Last.Value.End > from || !gops.Last.Value.S.Ended);
        }

        public void Feed(byte[] data, int n, long now)
        {
            lock (sync)
            {
                fed = now;
                int i = 0;
                if (partialLen > 0)
                {
                    int take = Math.Min(188 - partialLen, n);
                    Buffer.BlockCopy(data, 0, partial, partialLen, take);
                    partialLen += take; i = take;
                    if (partialLen < 188) return;
                    Packet(partial, 0, now);
                    partialLen = 0;
                }
                for (; i + 188 <= n; i += 188) Packet(data, i, now);
                partialLen = n - i;
                if (partialLen > 0) Buffer.BlockCopy(data, i, partial, 0, partialLen);
            }
        }

        void Packet(byte[] d, int p, long now)
        {
            if (d[p] != 0x47) return;
            int pid = (d[p + 1] & 0x1F) << 8 | d[p + 2];
            if (pid == 0) { if (session.Pat == null) session.Pat = Copy(d, p); return; }
            if (pid == PmtPid) { if (session.Pmt == null) session.Pmt = Copy(d, p); return; }
            if (pid != VideoPid) return;

            bool start = (d[p + 1] & 0x40) != 0;
            if (start)
            {
                bool hasAdapt = (d[p + 3] & 0x20) != 0;
                int adaptLen = hasAdapt ? d[p + 4] : 0;
                bool key = adaptLen > 0 && (d[p + 5] & 0x40) != 0;
                int h = p + 4 + (hasAdapt ? 1 + adaptLen : 0);
                if (h + 14 <= p + 188 && d[h] == 0 && d[h + 1] == 0 && d[h + 2] == 1 && (d[h + 7] & 0x80) != 0)
                {
                    long pts = (long)(d[h + 9] & 0x0E) << 29 | (long)d[h + 10] << 22 | (long)(d[h + 11] & 0xFE) << 14
                             | (long)d[h + 12] << 7 | (long)d[h + 13] >> 1;
                    while (pts < lastPts - (1L << 32)) pts += 1L << 33; // el contador da la vuelta cada 26 h
                    lastPts = pts;
                    long t = pts * 1000 / 9;
                    // El fotograma que llego con menos retraso marca la relacion entre PTS y hora real.
                    if (now - t < session.Offset) session.Offset = now - t;
                    if (cur != null)
                    {
                        cur.SafeLength = cur.Length;
                        if (cur.KeyLength == 0) cur.KeyLength = cur.Length;
                    }
                    if (key)
                    {
                        cur = new Gop { S = session, Pts = t };
                        gops.AddLast(cur);
                        Evict(now);
                    }
                    if (cur != null) cur.LastPts = t;
                }
            }
            if (cur == null) return;

            int used = cur.Length % BlockSize;
            if (used == 0)
            {
                cur.Blocks.Add(pool.Count > 0 ? pool.Pop() : new byte[BlockSize]);
                blocks++;
            }
            Buffer.BlockCopy(d, p, cur.Blocks[cur.Blocks.Count - 1], used, 188);
            cur.Length += 188;
        }

        void Evict(long now)
        {
            long limit = now - (KeepSeconds + 2) * Clock.Second;
            while (gops.Count > 1 && gops.First.Value.End <= limit) DropFirst();
        }

        /// <summary>Paquete TS vacio: ocupa lugar y no lleva nada.</summary>
        public static readonly byte[] EmptyPacket = NewEmptyPacket();
        static byte[] NewEmptyPacket()
        {
            var b = new byte[188];
            for (int i = 4; i < 188; i++) b[i] = 0xFF;
            b[0] = 0x47; b[1] = 0x1F; b[2] = 0xFF; b[3] = 0x10;
            return b;
        }

        static byte[] Copy(byte[] d, int p)
        {
            var r = new byte[188];
            Buffer.BlockCopy(d, p, r, 0, 188);
            return r;
        }

        /// <summary>Instantanea sin copiar datos. Hay que llamar a Release al terminar.</summary>
        public List<Gop> Snapshot(long from, long to)
        {
            var r = new List<Gop>();
            lock (sync)
            {
                Settle();
                for (var n = session == null ? null : gops.Last; n != null; n = n.Previous)
                {
                    Gop g = n.Value;
                    if (g.S.Key != session.Key) break;
                    if (g.Wall >= to || g.SafeLength == 0 || g.S.Pat == null || g.S.Pmt == null) continue;
                    // Lo que termino antes de lo pedido no entra: tras una ausencia larga saldria un clip larguisimo. Salvo que sea lo
                    // ultimo de una captura en marcha (la pantalla esta quieta, y se ve eso) o que lo pedido empiece en un corte breve.
                    if (g.End <= from && (g.S.Ended || n != gops.Last) && (r.Count == 0 || r[0].Wall - g.End > 10 * Clock.Second)) break;
                    r.Insert(0, new Gop
                    {
                        S = g.S, Pts = g.Pts, LastPts = g.LastPts, KeyLength = g.KeyLength, Length = g.SafeLength, SafeLength = g.SafeLength,
                        Blocks = new List<byte[]>(g.Blocks)
                    });
                    if (g.Wall <= from) break;
                }
                pins++;
            }
            return r;
        }

        public void Release() { lock (sync) pins--; }

        public static void Write(Gop g, System.IO.Stream s) { Write(g, s, g.Length); }

        public static void Write(Gop g, System.IO.Stream s, int left)
        {
            foreach (var b in g.Blocks)
            {
                if (left <= 0) break;
                int n = Math.Min(left, BlockSize);
                s.Write(b, 0, n);
                left -= n;
            }
        }
    }
}

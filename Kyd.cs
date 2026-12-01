using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace KullaniciYedek
{
    // .kyd: sona eklemeli tek dosya yedek biçimi.
    // Her kayıt kendi başına tamdır; elektrik kesilirse son yarım kayıt atılır, kalanından devam edilir.
    // [8 bayt "KYDYEDK1"] { [KYRE][ad uzunluğu][ad][tarih][yöntem][orijinal boyut][veri boyutu][veri][KYEN] } ...
    static class Kyd
    {
        public static readonly byte[] FileMagic = Encoding.ASCII.GetBytes("KYDYEDK1");
        public const uint RecMagic = 0x4552594B; // KYRE
        public const uint EndMagic = 0x4E45594B; // KYEN

        public class Rec
        {
            public string Name;
            public long Ticks;
            public byte Method; // 0 = düz, 1 = deflate
            public long OrigLen, DataLen, DataOffset;
        }

        public static bool IsKyd(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    var b = new byte[8];
                    return fs.Read(b, 0, 8) == 8 && Same(b, FileMagic);
                }
            }
            catch { return false; }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        // Geçerli kayıtları okur; validEnd = son tam kaydın bittiği yer
        public static List<Rec> Scan(Stream fs, out long validEnd)
        {
            var list = new List<Rec>();
            long len = fs.Length;
            fs.Position = 0;
            var m = new byte[8];
            if (fs.Read(m, 0, 8) != 8 || !Same(m, FileMagic)) throw new InvalidDataException("Bu dosya Kullanıcı Yedek dosyası değil.");
            validEnd = 8;
            var br = new BinaryReader(fs, Encoding.UTF8, true);
            while (true)
            {
                long start = fs.Position;
                if (start + 4 + 4 + 8 + 1 + 8 + 8 + 4 > len) break;
                try
                {
                    if (br.ReadUInt32() != RecMagic) break;
                    int n = br.ReadInt32();
                    if (n <= 0 || n > 16384 || fs.Position + n > len) break;
                    var r = new Rec { Name = Encoding.UTF8.GetString(br.ReadBytes(n)) };
                    r.Ticks = br.ReadInt64();
                    r.Method = br.ReadByte();
                    r.OrigLen = br.ReadInt64();
                    r.DataLen = br.ReadInt64();
                    if (r.DataLen < 0 || r.OrigLen < 0) break;
                    r.DataOffset = fs.Position;
                    if (r.DataOffset + r.DataLen + 4 > len) break;
                    fs.Position = r.DataOffset + r.DataLen;
                    if (br.ReadUInt32() != EndMagic) break;
                    list.Add(r);
                    validEnd = fs.Position;
                }
                catch (EndOfStreamException) { break; }
            }
            return list;
        }
    }

    class KydWriter : IDisposable
    {
        readonly FileStream fs;
        readonly BinaryWriter bw;
        public List<Kyd.Rec> Existing = new List<Kyd.Rec>();

        KydWriter(FileStream fs) { this.fs = fs; bw = new BinaryWriter(fs, Encoding.UTF8, true); }

        public static KydWriter Create(string path)
        {
            var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
            fs.Write(Kyd.FileMagic, 0, 8);
            return new KydWriter(fs);
        }

        // Yarım dosyayı açar, bozuk kuyruğu keser, sona konumlanır
        public static KydWriter Resume(string path)
        {
            var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
            long end;
            List<Kyd.Rec> recs;
            try { recs = Kyd.Scan(fs, out end); }
            catch { fs.Dispose(); throw; }
            fs.SetLength(end);
            fs.Position = end;
            var w = new KydWriter(fs);
            w.Existing = recs;
            return w;
        }

        public long Length { get { return fs.Length; } }

        // src'yi kayıt olarak ekler. onBytes: okunan bayt sayısı (ilerleme için)
        public void Add(string name, DateTime time, Stream src, bool compress, Action<int> onBytes, Func<bool> cancel)
        {
            var nb = Encoding.UTF8.GetBytes(name);
            bw.Write(Kyd.RecMagic);
            bw.Write(nb.Length);
            bw.Write(nb);
            bw.Write(time.Ticks);
            bw.Write((byte)(compress ? 1 : 0));
            long origPos = fs.Position;
            bw.Write(0L);   // orijinal boyut (sonra yazılır)
            bw.Write(-1L);  // veri boyutu (sonra yazılır; -1 = yarım)
            bw.Flush();
            long dataStart = fs.Position;
            long orig = 0;
            var buf = new byte[1 << 20];
            int n;
            Stream dst = compress ? (Stream)new DeflateStream(fs, CompressionLevel.Fastest, true) : fs;
            try
            {
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    orig += n;
                    if (onBytes != null) onBytes(n);
                    if (cancel != null && cancel()) throw new OperationCanceledException();
                }
            }
            finally { if (compress) dst.Dispose(); }
            long dataEnd = fs.Position;
            fs.Position = origPos;
            bw.Write(orig);
            bw.Write(dataEnd - dataStart);
            bw.Flush();
            fs.Position = dataEnd;
            bw.Write(Kyd.EndMagic);
            bw.Flush();
        }

        public void AddBytes(string name, byte[] data)
        {
            using (var ms = new MemoryStream(data)) Add(name, DateTime.Now, ms, true, null, null);
        }

        // Diske gerçekten yaz (elektrik kesintisine karşı)
        public void Commit() { bw.Flush(); fs.Flush(true); }

        public void Dispose()
        {
            try { Commit(); } catch { }
            bw.Dispose();
            fs.Dispose();
        }
    }

    class KydReader : IDisposable
    {
        readonly FileStream fs;
        public readonly List<Kyd.Rec> Records;
        readonly Dictionary<string, Kyd.Rec> map = new Dictionary<string, Kyd.Rec>(StringComparer.Ordinal);

        public KydReader(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            long end;
            try { Records = Kyd.Scan(fs, out end); }
            catch { fs.Dispose(); throw; }
            foreach (var r in Records) map[r.Name] = r;
        }

        public Kyd.Rec Get(string name)
        {
            Kyd.Rec r;
            return map.TryGetValue(name, out r) ? r : null;
        }

        public Stream Open(Kyd.Rec r)
        {
            fs.Position = r.DataOffset;
            Stream s = new SubStream(fs, r.DataLen);
            if (r.Method == 1) s = new DeflateStream(s, CompressionMode.Decompress, false);
            return s;
        }

        public byte[] ReadAll(Kyd.Rec r)
        {
            using (var s = Open(r))
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public void Dispose() { fs.Dispose(); }
    }

    // Ana akışın bir bölümünü okur (alttaki akışı kapatmaz)
    class SubStream : Stream
    {
        readonly Stream b;
        long left;
        public SubStream(Stream b, long len) { this.b = b; left = len; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (left <= 0) return 0;
            if (count > left) count = (int)left;
            int n = b.Read(buffer, offset, count);
            left -= n;
            return n;
        }
        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
        public override void SetLength(long v) { throw new NotSupportedException(); }
        public override void Write(byte[] a, int o, int c) { throw new NotSupportedException(); }
    }
}

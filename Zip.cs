using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace KullaniciYedek
{
    // Yedeğin içindeki bölüm adları (Windows'ta çift tıklayınca bu klasörler görünür)
    static class Bolum
    {
        public const int FormatVersion = 2;
        public const string Plan = "_yedek/plan.xml";
        public const string Manifest = "_yedek/manifest.xml";
        public const string Mail = "Mail/Mail Hesapları.txt";
        public const string Yazicilar = "Yazıcılar/Yazıcılar.printerExport";
        public const string Wifi = "Wi-Fi";                  // Wi-Fi/<ağ>.xml
        public const string Sql = "Veritabanları";           // Veritabanları/<örnek>/<ad>.bak
        public const string Programlar = "Kurulu Programlar.txt";
        public const string Imzalar = "Outlook İmzaları";     // Kullanıcılar/<ad>/Outlook İmzaları/Signatures/...
        public const string Tamamlama = "Outlook Otomatik Tamamlama";
        public const string Duzen = "Masaüstü Düzeni.txt";
        public const string Notlar = "Yapışkan Notlar";
        public const string PcBilgi = "PC Bilgileri.txt";
        public const string Kullanicilar = "Kullanıcılar";   // Kullanıcılar/<ad>/Dosyalar|Chrome|Edge|Firefox/...
        public const string Dosyalar = "Dosyalar";
        public const string AnaDizin = "Ana Dizin";          // Ana Dizin/<klasör>/...
        public const string Pst = "Outlook PST";              // Outlook PST/1_<ad>.pst
    }

    static class Crc32
    {
        static readonly uint[] T = Tablo();
        static uint[] Tablo()
        {
            var t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
        public static uint Ekle(uint crc, byte[] b, int n)
        {
            crc = ~crc;
            for (int i = 0; i < n; i++) crc = T[(crc ^ b[i]) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }
    }

    // Kaldığı yerden devam edebilen ZIP yazıcı (Zip64).
    // Her dosya tamamlanınca yerel başlığı düzeltilir; elektrik kesilirse yarım kalan son dosya atılır,
    // önceki dosyalar korunur ve sona eklemeye devam edilir. İçindekiler listesi en sonda yazılır.
    class ZipYazici : IDisposable
    {
        public class Kayit
        {
            public string Name;
            public byte[] NameBytes;
            public ushort Method, DosTime, DosDate;
            public uint Crc;
            public long Comp, Uncomp, Offset, DataOffset;
        }

        const uint LocalSig = 0x04034b50, CentralSig = 0x02014b50, EocdSig = 0x06054b50, Z64EocdSig = 0x06064b50, Z64LocSig = 0x07064b50;
        const ulong Yarim = ulong.MaxValue; // tamamlanmamış kayıt işareti

        readonly FileStream fs;
        readonly BinaryWriter bw;
        public readonly List<Kayit> Kayitlar = new List<Kayit>();

        ZipYazici(FileStream fs) { this.fs = fs; bw = new BinaryWriter(fs, Encoding.UTF8, true); }

        public static ZipYazici Olustur(string path)
        {
            return new ZipYazici(new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 20));
        }

        // Yarım zip'i açar, bozuk kuyruğu keser, sona konumlanır
        public static ZipYazici Devam(string path)
        {
            var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
            long end;
            List<Kayit> list;
            try
            {
                list = Tara(fs, out end);
                // Son yazılan dosyaları (~1 GB) CRC ile doğrula; bozuk olandan itibaren at
                long kontrol = 0;
                int bozuk = -1;
                for (int i = list.Count - 1; i >= 0 && kontrol < (1L << 30); i--)
                {
                    if (!CrcDogru(fs, list[i])) bozuk = i;
                    kontrol += list[i].Comp;
                }
                if (bozuk >= 0)
                {
                    end = list[bozuk].Offset;
                    list.RemoveRange(bozuk, list.Count - bozuk);
                }
            }
            catch { fs.Dispose(); throw; }
            fs.SetLength(end);
            fs.Position = end;
            var w = new ZipYazici(fs);
            w.Kayitlar.AddRange(list);
            return w;
        }

        // Yerel başlıkları baştan okur; tam kayıtları döndürür
        public static List<Kayit> Tara(Stream fs, out long validEnd)
        {
            var list = new List<Kayit>();
            long len = fs.Length;
            validEnd = 0;
            fs.Position = 0;
            var br = new BinaryReader(fs, Encoding.UTF8, true);
            while (true)
            {
                long start = fs.Position;
                if (start + 30 > len) break;
                try
                {
                    if (br.ReadUInt32() != LocalSig) break;
                    br.ReadUInt16();                 // sürüm
                    ushort flags = br.ReadUInt16();
                    ushort method = br.ReadUInt16();
                    ushort time = br.ReadUInt16(), date = br.ReadUInt16();
                    uint crc = br.ReadUInt32();
                    uint comp32 = br.ReadUInt32(), unc32 = br.ReadUInt32();
                    ushort nl = br.ReadUInt16(), el = br.ReadUInt16();
                    if ((flags & 8) != 0) break;
                    if (fs.Position + nl + el > len) break;
                    var nb = br.ReadBytes(nl);
                    var ex = br.ReadBytes(el);
                    long comp = comp32, unc = unc32;
                    bool z64ok = true;
                    for (int i = 0; i + 4 <= ex.Length;)
                    {
                        ushort id = BitConverter.ToUInt16(ex, i), sz = BitConverter.ToUInt16(ex, i + 2);
                        if (id == 1 && sz >= 16 && i + 4 + 16 <= ex.Length)
                        {
                            ulong u = BitConverter.ToUInt64(ex, i + 4), c = BitConverter.ToUInt64(ex, i + 12);
                            if (c == Yarim) { z64ok = false; break; }
                            if (unc32 == 0xFFFFFFFF) unc = (long)u;
                            if (comp32 == 0xFFFFFFFF) comp = (long)c;
                        }
                        i += 4 + sz;
                    }
                    if (!z64ok || comp < 0) break;
                    long data = fs.Position;
                    if (data + comp > len) break;
                    list.Add(new Kayit
                    {
                        Name = Encoding.UTF8.GetString(nb), NameBytes = nb, Method = method, DosTime = time, DosDate = date,
                        Crc = crc, Comp = comp, Uncomp = unc, Offset = start, DataOffset = data
                    });
                    fs.Position = data + comp;
                    validEnd = fs.Position;
                }
                catch (EndOfStreamException) { break; }
            }
            return list;
        }

        // Dosya sonunda içindekiler (EOCD) varsa zip tamamlanmıştır
        public static bool TamamMi(string path)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (f.Length < 22) return false;
                    f.Position = f.Length - 22;
                    var b = new byte[4];
                    f.Read(b, 0, 4);
                    return BitConverter.ToUInt32(b, 0) == EocdSig;
                }
            }
            catch { return false; }
        }

        static bool CrcDogru(Stream fs, Kayit k)
        {
            try
            {
                uint crc = 0;
                long n = 0;
                var buf = new byte[1 << 20];
                int r;
                using (var s = Ac(fs, k))
                    while ((r = s.Read(buf, 0, buf.Length)) > 0) { crc = Crc32.Ekle(crc, buf, r); n += r; }
                return crc == k.Crc && n == k.Uncomp;
            }
            catch { return false; }
        }

        public static Stream Ac(Stream fs, Kayit k)
        {
            fs.Position = k.DataOffset;
            Stream s = new SubStream(fs, k.Comp);
            if (k.Method == 8) s = new DeflateStream(s, CompressionMode.Decompress, false);
            return s;
        }

        static void Dos(DateTime t, out ushort time, out ushort date)
        {
            if (t.Year < 1980) t = new DateTime(1980, 1, 1);
            if (t.Year > 2107) t = new DateTime(2107, 12, 31);
            time = (ushort)((t.Hour << 11) | (t.Minute << 5) | (t.Second / 2));
            date = (ushort)(((t.Year - 1980) << 9) | (t.Month << 5) | t.Day);
        }

        public void Ekle(string name, DateTime time, Stream src, bool compress, Action<int> onBytes, Func<bool> cancel)
        {
            var k = new Kayit { Name = name, NameBytes = Encoding.UTF8.GetBytes(name), Method = (ushort)(compress ? 8 : 0), Offset = fs.Position };
            Dos(time, out k.DosTime, out k.DosDate);
            bw.Write(LocalSig);
            bw.Write((ushort)45);
            bw.Write((ushort)0x0800);           // UTF-8 ad
            bw.Write(k.Method);
            bw.Write(k.DosTime); bw.Write(k.DosDate);
            bw.Write(0u);                        // CRC (sonra)
            bw.Write(0xFFFFFFFFu); bw.Write(0xFFFFFFFFu);
            bw.Write((ushort)k.NameBytes.Length);
            bw.Write((ushort)20);
            bw.Write(k.NameBytes);
            long z64 = fs.Position + 4;
            bw.Write((ushort)1); bw.Write((ushort)16);
            bw.Write(0UL); bw.Write(Yarim);
            bw.Flush();
            k.DataOffset = fs.Position;

            uint crc = 0;
            long unc = 0;
            var buf = new byte[1 << 20];
            int n;
            Stream dst = compress ? (Stream)new DeflateStream(fs, CompressionLevel.Fastest, true) : fs;
            try
            {
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    crc = Crc32.Ekle(crc, buf, n);
                    dst.Write(buf, 0, n);
                    unc += n;
                    if (onBytes != null) onBytes(n);
                    if (cancel != null && cancel()) throw new OperationCanceledException();
                }
            }
            finally { if (compress) dst.Dispose(); }
            long end = fs.Position;
            k.Crc = crc; k.Uncomp = unc; k.Comp = end - k.DataOffset;

            fs.Position = k.Offset + 14; bw.Write(crc);
            fs.Position = z64; bw.Write((ulong)unc); bw.Write((ulong)k.Comp);
            bw.Flush();
            fs.Position = end;
            Kayitlar.Add(k);
        }

        public void EkleBayt(string name, byte[] data)
        {
            using (var ms = new MemoryStream(data)) Ekle(name, DateTime.Now, ms, true, null, null);
        }

        // İçindekiler listesini yazıp zip'i kapatır
        public void Bitir()
        {
            long cdStart = fs.Position;
            foreach (var k in Kayitlar)
            {
                bool z = k.Comp >= 0xFFFFFFFF || k.Uncomp >= 0xFFFFFFFF || k.Offset >= 0xFFFFFFFF;
                var ex = new List<byte>();
                if (z)
                {
                    var tmp = new List<byte>();
                    if (k.Uncomp >= 0xFFFFFFFF) tmp.AddRange(BitConverter.GetBytes(k.Uncomp));
                    if (k.Comp >= 0xFFFFFFFF) tmp.AddRange(BitConverter.GetBytes(k.Comp));
                    if (k.Offset >= 0xFFFFFFFF) tmp.AddRange(BitConverter.GetBytes(k.Offset));
                    ex.AddRange(BitConverter.GetBytes((ushort)1));
                    ex.AddRange(BitConverter.GetBytes((ushort)tmp.Count));
                    ex.AddRange(tmp);
                }
                bw.Write(CentralSig);
                bw.Write((ushort)(z ? 45 : 20));
                bw.Write((ushort)(z ? 45 : 20));
                bw.Write((ushort)0x0800);
                bw.Write(k.Method);
                bw.Write(k.DosTime); bw.Write(k.DosDate);
                bw.Write(k.Crc);
                bw.Write(k.Comp >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)k.Comp);
                bw.Write(k.Uncomp >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)k.Uncomp);
                bw.Write((ushort)k.NameBytes.Length);
                bw.Write((ushort)ex.Count);
                bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)0);
                bw.Write(0x20u); // arşiv özniteliği
                bw.Write(k.Offset >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)k.Offset);
                bw.Write(k.NameBytes);
                bw.Write(ex.ToArray());
            }
            long cdEnd = fs.Position;
            long cdSize = cdEnd - cdStart;
            bool z64 = Kayitlar.Count >= 0xFFFF || cdStart >= 0xFFFFFFFF || cdSize >= 0xFFFFFFFF;
            if (z64)
            {
                bw.Write(Z64EocdSig);
                bw.Write(44UL);
                bw.Write((ushort)45); bw.Write((ushort)45);
                bw.Write(0u); bw.Write(0u);
                bw.Write((ulong)Kayitlar.Count); bw.Write((ulong)Kayitlar.Count);
                bw.Write((ulong)cdSize); bw.Write((ulong)cdStart);
                bw.Write(Z64LocSig);
                bw.Write(0u); bw.Write((ulong)cdEnd); bw.Write(1u);
            }
            bw.Write(EocdSig);
            bw.Write((ushort)0); bw.Write((ushort)0);
            ushort cnt = (ushort)Math.Min(Kayitlar.Count, 0xFFFF);
            bw.Write(cnt); bw.Write(cnt);
            bw.Write(cdSize >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)cdSize);
            bw.Write(cdStart >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)cdStart);
            bw.Write((ushort)0);
            bw.Flush();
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

    class YedekOge
    {
        public string Name;
        public DateTime Time;
        public long Size;
        public ZipArchiveEntry Z;
    }

    // Tamamlanmış yedeği okur (standart zip)
    class YedekOkuyucu : IDisposable
    {
        readonly FileStream fs;
        readonly ZipArchive za;
        public readonly List<YedekOge> Items = new List<YedekOge>();
        readonly Dictionary<string, YedekOge> map = new Dictionary<string, YedekOge>(StringComparer.Ordinal);

        public YedekOkuyucu(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            try { za = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8); }
            catch { fs.Dispose(); throw; }
            foreach (var e in za.Entries)
            {
                if (e.FullName.EndsWith("/")) continue;
                var o = new YedekOge { Name = e.FullName.Replace('\\', '/'), Time = e.LastWriteTime.DateTime, Size = e.Length, Z = e };
                Items.Add(o);
                map[o.Name] = o;
            }
        }

        public YedekOge Get(string name)
        {
            YedekOge o;
            return map.TryGetValue(name, out o) ? o : null;
        }

        public Stream Open(YedekOge o) { return o.Z.Open(); }

        public byte[] ReadAll(YedekOge o)
        {
            using (var s = Open(o))
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                return ms.ToArray();
            }
        }

        public void Dispose() { za.Dispose(); fs.Dispose(); }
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

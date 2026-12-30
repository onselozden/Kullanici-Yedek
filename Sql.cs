using System;
using System.Collections.Generic;
#if NETFRAMEWORK
using System.Data.SqlClient;
#endif
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace KullaniciYedek
{
    // Yedeklenecek veritabanı: Dosya boşsa SQL Server'a BACKUP aldırılır, doluysa dosya kopyalanır
    public class SqlSec
    {
        public string Ornek;      // MSSQLSERVER, SQLEXPRESS...
        public string Ad;
        public long Boyut;
        public string Dosya;
        public bool Kapali;
        public override string ToString()
        {
            return (Dosya != null ? Dosya : Ornek + "  ›  " + Ad) + "     " + Util.FormatSize(Boyut) + (Kapali ? "     (kapalı, alınamaz)" : "");
        }
    }

    class SqlOrnek
    {
        public string Ad, Kimlik, YedekKlasor, VeriKlasor;
        public string Hata;       // null: giriş yapıldı
        public string Servis { get { return Ad.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase) ? "MSSQLSERVER" : "MSSQL$" + Ad; } }
        public string Sunucu { get { return Ad.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase) ? "(local)" : "(local)\\" + Ad; } }
    }

    static class Sql
    {
        // sa bilgisi yalnızca bellekte durur, yedeğe ve plana yazılmaz
        public static string Kullanici = "", Sifre = "";
        static readonly string[] SistemDosyalari = { "master", "mastlog", "model", "modellog", "msdbdata", "msdblog", "tempdb", "templog", "mssqlsystemresource", "distmdl", "model_msdbdata", "model_msdblog", "model_replicatedmaster" };

        public static List<SqlOrnek> Ornekler()
        {
            var l = new List<SqlOrnek>();
            if (Util.IsPE) return l;
            foreach (var g in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, g))
                using (var k = lm.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL"))
                {
                    if (k == null) continue;
                    foreach (var ad in k.GetValueNames())
                    {
                        if (l.Any(x => x.Ad.Equals(ad, StringComparison.OrdinalIgnoreCase))) continue;
                        var o = new SqlOrnek { Ad = ad, Kimlik = k.GetValue(ad) as string ?? "" };
                        using (var s = lm.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\" + o.Kimlik + @"\MSSQLServer"))
                            if (s != null) { o.YedekKlasor = s.GetValue("BackupDirectory") as string; o.VeriKlasor = s.GetValue("DefaultData") as string; }
                        using (var s = lm.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\" + o.Kimlik + @"\Setup"))
                        {
                            string kok = s == null ? null : s.GetValue("SQLDataRoot") as string;
                            if (kok != null)
                            {
                                if (string.IsNullOrEmpty(o.YedekKlasor)) o.YedekKlasor = Path.Combine(kok, "Backup");
                                if (string.IsNullOrEmpty(o.VeriKlasor)) o.VeriKlasor = Path.Combine(kok, "Data");
                            }
                        }
                        l.Add(o);
                    }
                }
            return l;
        }

        static string Koseli(string s) { return "[" + s.Replace("]", "]]") + "]"; }
        static string Metin(string s) { return "N'" + s.Replace("'", "''") + "'"; }

        public static string YedekKomutu(string db, string dosya)
        {
            return "BACKUP DATABASE " + Koseli(db) + " TO DISK = " + Metin(dosya) + " WITH COPY_ONLY, INIT, CHECKSUM, STATS = 5";
        }
        public static string DogrulaKomutu(string dosya) { return "RESTORE VERIFYONLY FROM DISK = " + Metin(dosya) + " WITH CHECKSUM"; }

#if NETFRAMEWORK
        static SqlConnection Baglan(SqlOrnek o)
        {
            Exception ilk = null;
            var dene = new List<string>();
            var b = new SqlConnectionStringBuilder { DataSource = o.Sunucu, InitialCatalog = "master", ConnectTimeout = 8, Pooling = false, ApplicationName = "Kullanici Yedek" };
            b.IntegratedSecurity = true; dene.Add(b.ConnectionString);
            if (Kullanici != "") { b.IntegratedSecurity = false; b.UserID = Kullanici; b.Password = Sifre; dene.Insert(0, b.ConnectionString); }
            foreach (var s in dene)
            {
                var c = new SqlConnection(s);
                try
                {
                    c.Open();
                    using (var k = new SqlCommand("SELECT IS_SRVROLEMEMBER('sysadmin')", c))
                        if (Convert.ToInt32(k.ExecuteScalar()) == 1) return c;
                    if (ilk == null) ilk = new Exception("Giriş yapıldı ama yedek alma yetkisi yok");
                }
                catch (SqlException ex) { if (ilk == null) ilk = ex; }
                c.Dispose();
            }
            throw ilk;
        }

        // Örneğin veritabanlarını listeler; giremezse o.Hata dolar
        public static List<SqlSec> Listele(SqlOrnek o)
        {
            var l = new List<SqlSec>();
            try
            {
                using (var c = Baglan(o))
                using (var k = new SqlCommand("SELECT d.name, d.state, SUM(CASE WHEN f.type=0 THEN CAST(f.size AS bigint) ELSE 0 END)*8192 FROM sys.databases d JOIN sys.master_files f ON f.database_id=d.database_id WHERE d.database_id>4 AND d.source_database_id IS NULL GROUP BY d.name, d.state ORDER BY d.name", c))
                using (var r = k.ExecuteReader())
                    while (r.Read()) l.Add(new SqlSec { Ornek = o.Ad, Ad = r.GetString(0), Kapali = Convert.ToInt32(r.GetValue(1)) != 0, Boyut = Convert.ToInt64(r.GetValue(2)) });
                o.Hata = null;
            }
            catch (Exception ex) { o.Hata = ex.Message; }
            return l;
        }

        // .bak dosyası oluşturur ve yolunu döndürür. Önce SQL'in kendi yedek klasörü, yer yetmezse hedefin yanı.
        public static string YedekAl(SqlSec s, string hedefKlasor, Func<bool> iptal, Action<string> durum, out string silinecek)
        {
            var o = Ornekler().FirstOrDefault(x => x.Ad.Equals(s.Ornek, StringComparison.OrdinalIgnoreCase));
            if (o == null) throw new Exception("SQL Server örneği bulunamadı: " + s.Ornek);
            silinecek = null;
            string kl = o.YedekKlasor;
            if (string.IsNullOrEmpty(kl) || !Directory.Exists(kl) || Util.BosAlan(kl) < s.Boyut + (1L << 30))
            {
                if (hedefKlasor.StartsWith(@"\\")) throw new Exception("Geçici yedek için diskte yer yok (gereken " + Util.FormatSize(s.Boyut + (1L << 30)) + ")");
                kl = Path.Combine(hedefKlasor, "_sql_gecici_" + Util.Stamp());
                Directory.CreateDirectory(kl); silinecek = kl;
                string hesap = "";
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + o.Servis)) if (k != null) hesap = k.GetValue("ObjectName") as string ?? "";
                if (hesap.StartsWith(".\\")) hesap = Environment.MachineName + hesap.Substring(1);
                string c;
                if (hesap != "" && !hesap.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase))
                    Sistem.Calistir(Path.Combine(Environment.SystemDirectory, "icacls.exe"), "\"" + kl + "\" /grant \"" + hesap + ":(OI)(CI)M\"", 30, null, out c);
            }
            string dosya = Path.Combine(kl, "KY_" + Guid.NewGuid().ToString("N") + ".bak");
            try
            {
                using (var c = Baglan(o))
                {
                    c.InfoMessage += (x, e) => { foreach (SqlError h in e.Errors) if (h.Number == 3211) durum(s.Ad + ": " + h.Message); };
                    Komut(c, YedekKomutu(s.Ad, dosya), iptal);
                    durum(s.Ad + ": yedek doğrulanıyor");
                    Komut(c, DogrulaKomutu(dosya), iptal);
                }
                return dosya;
            }
            catch
            {
                try { File.Delete(dosya); } catch { }
                if (silinecek != null) try { Directory.Delete(silinecek, true); } catch { }
                if (iptal()) throw new OperationCanceledException();
                throw;
            }
        }

        static void Komut(SqlConnection c, string sql, Func<bool> iptal)
        {
            using (var k = new SqlCommand(sql, c) { CommandTimeout = 0 })
            {
                Exception hata = null;
                var t = new Thread(() => { try { k.ExecuteNonQuery(); } catch (Exception ex) { hata = ex; } }) { IsBackground = true };
                t.Start();
                bool dur = false;
                while (!t.Join(300)) if (!dur && iptal()) { dur = true; try { k.Cancel(); } catch { } }
                if (dur) throw new OperationCanceledException();
                if (hata != null) throw hata;
            }
        }
#else
        // PE sürümü: SQL Server çalışmadığı için yalnızca dosya kopyası
        public static List<SqlSec> Listele(SqlOrnek o) { return new List<SqlSec>(); }
        public static string YedekAl(SqlSec s, string hedefKlasor, Func<bool> iptal, Action<string> durum, out string silinecek)
        { silinecek = null; throw new Exception("PE'de SQL yedeği alınamaz."); }
#endif

        // MDF/NDF/LDF dosyalarını bulur (PE'de ya da SQL'e girilemeyince). Sistem veritabanları alınmaz.
        public static List<SqlSec> Dosyalar(IEnumerable<SqlOrnek> ornekler, Func<bool> iptal)
        {
            var kokler = new List<string>();
            foreach (var o in ornekler) if (!string.IsNullOrEmpty(o.VeriKlasor)) kokler.Add(o.VeriKlasor);
            foreach (var pf in new[] { "Program Files", "Program Files (x86)" }) kokler.Add(Path.Combine(Util.WinDrive, pf, "Microsoft SQL Server"));
            var suruculer = new List<string> { Util.WinDrive };
            foreach (var d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady && !suruculer.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) suruculer.Add(d.Name); } catch { }
            foreach (var d in suruculer) foreach (var k in Util.GetRootFolders(d)) if (!k.Equals("Yedekler", StringComparison.OrdinalIgnoreCase)) kokler.Add(Path.Combine(d, k));
            var l = new List<SqlSec>(); var gor = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in kokler)
            {
                if (!Directory.Exists(k)) continue;
                foreach (var f in Util.EnumFiles(k, null, e => { }))
                {
                    if (iptal()) return l;
                    string u = f.Extension.ToLowerInvariant();
                    if (u != ".mdf" && u != ".ndf" && u != ".ldf") continue;
                    if (SistemDosyasiMi(f.FullName) || !gor.Add(f.FullName)) continue;
                    l.Add(new SqlSec { Ornek = "", Ad = Path.GetFileNameWithoutExtension(f.Name), Dosya = f.FullName, Boyut = f.Length });
                }
            }
            return l;
        }

        public static bool SistemDosyasiMi(string yol)
        {
            string ad = Path.GetFileNameWithoutExtension(yol);
            return SistemDosyalari.Contains(ad, StringComparer.OrdinalIgnoreCase) || ad.StartsWith("tempdb_mssql_", StringComparison.OrdinalIgnoreCase)
                || yol.IndexOf(@"\Binn\Templates\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ---- dosya kopyası için servisi durdur / başlat ----
        static string Net { get { return Path.Combine(Environment.SystemDirectory, "net.exe"); } }

        public static List<string> ServisleriDurdur(Action<string> log)
        {
            var l = new List<string>(); string o;
            foreach (var x in Ornekler())
            {
                Sistem.Calistir(Path.Combine(Environment.SystemDirectory, "sc.exe"), "query \"" + x.Servis + "\"", 30, null, out o);
                if (!System.Text.RegularExpressions.Regex.IsMatch(o, @":\s*4\s+RUNNING")) continue;
                l.Add(x.Servis); // yarıda kalsa da sonunda başlatılsın
                int k = Sistem.Calistir(Net, "stop \"" + x.Servis + "\" /y", 180, null, out o);
                log(k == 0 ? "  SQL servisi durduruldu: " + x.Servis : "  ! SQL servisi durdurulamadı: " + x.Servis);
            }
            return l;
        }

        public static void ServisleriBaslat(List<string> l, Action<string> log)
        {
            foreach (var s in l)
            {
                string o; int k = Sistem.Calistir(Net, "start \"" + s + "\"", 180, null, out o);
                string d; Sistem.Calistir(Path.Combine(Environment.SystemDirectory, "sc.exe"), "query \"" + s + "\"", 30, null, out d);
                bool acik = System.Text.RegularExpressions.Regex.IsMatch(d, @":\s*4\s+RUNNING");
                log(acik ? "  SQL servisi yeniden başlatıldı: " + s : "  ! SQL servisi başlatılamadı, elle başlat: " + s + " → " + o);
            }
            l.Clear();
        }

        public static string Giris(SqlSec s)
        {
            if (s.Dosya == null) return Util.Entry(Bolum.Sql, s.Ornek, Util.DosyaAdi(s.Ad) + ".bak");
            return Util.Entry(Bolum.Sql, "Dosyalar", s.Dosya.Replace(":", ""));
        }
    }
}

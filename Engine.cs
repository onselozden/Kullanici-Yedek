using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;

namespace KullaniciYedek
{
    class Job
    {
        public string Src;
        public string Entry;
        public long Size;
        public string Dest;   // geri yüklemede
        public YedekOge Rec;  // geri yüklemede
        public Func<string> Hazirla;   // dosya sırası gelince üretilecekse (SQL yedeği)
        public Action Bitti;
    }

    abstract class EngineBase
    {
        public Action<string> Log;
        public Action<long, long, string> Progress;
        public volatile bool Cancel;
        public bool DeleteOnCancel = true;
        protected Stopwatch sw = Stopwatch.StartNew();
        protected long done, total;
        public readonly List<string> Atlanan = new List<string>();
        public readonly List<string> Bulut = new List<string>();
        public long BulutBoyut;
        public string RaporYolu;
        public volatile bool Basarili;

        protected void L(string s) { if (Log != null) Log(s); }

        protected void P(string name, bool force)
        {
            if (!force && sw.ElapsedMilliseconds < 150) return;
            sw.Restart();
            if (Progress != null) Progress(done, total, name);
        }

        public static byte[] ToXml<T>(T o)
        {
            using (var ms = new MemoryStream())
            {
                new XmlSerializer(typeof(T)).Serialize(ms, o);
                return ms.ToArray();
            }
        }

        public static T FromXml<T>(byte[] b)
        {
            using (var ms = new MemoryStream(b)) return (T)new XmlSerializer(typeof(T)).Deserialize(ms);
        }
    }

    // Tarayıcı klasörlerinde gereksiz önbellekler ve geçmiş
    static class BrowserSkip
    {
        static readonly HashSet<string> Dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cache","Code Cache","GPUCache","ShaderCache","GrShaderCache","GraphiteDawnCache","DawnCache","DawnWebGPUCache",
            "DawnGraphiteCache","Crashpad","CacheStorage","ScriptCache","component_crx_cache","Safe Browsing",
            "optimization_guide_model_store","OnDeviceHeadSuggestModel","Snapshots","Crash Reports","Pending Pings","cache2","startupCache",
            "Sessions","sessionstore-backups"
        };
        public static bool Skip(DirectoryInfo d) { return Dirs.Contains(d.Name); }

        static readonly HashSet<string> HistoryFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "History","History-journal","Archived History","Archived History-journal","Visited Links","Top Sites","Top Sites-journal",
            "Shortcuts","Shortcuts-journal","Network Action Predictor","Network Action Predictor-journal","History Provider Cache",
            "Current Session","Current Tabs","Last Session","Last Tabs","Media History","Media History-journal",
            "formhistory.sqlite","sessionstore.jsonlz4","lockfile","parent.lock"
        };

        public static bool SkipFile(FileInfo f)
        {
            if (HistoryFiles.Contains(f.Name)) return true;
            // Firefox: places.sqlite = geçmiş + yer imleri. Yer imi yedeği varsa atla; Firefox yer imlerini oradan geri yükler.
            if (f.Name.StartsWith("places.sqlite", StringComparison.OrdinalIgnoreCase))
            {
                string bb = Path.Combine(f.DirectoryName, "bookmarkbackups");
                try { return Directory.Exists(bb) && Directory.GetFiles(bb).Length > 0; } catch { return false; }
            }
            return false;
        }
    }

    class BackupEngine : EngineBase
    {
        public const string PlanName = Bolum.Plan;
        public const string ManifestName = Bolum.Manifest;
        public const string MailName = Bolum.Mail;

        // Yarım yedeğin planını okur (null = tamamlanmış ya da okunamadı)
        public static BackupOptions ReadPlanIfIncomplete(string path)
        {
            try
            {
                if (!File.Exists(path) || ZipYazici.TamamMi(path)) return null;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long end;
                    var list = ZipYazici.Tara(fs, out end);
                    if (list.Any(k => k.Name == ManifestName)) return null;
                    var p = list.FirstOrDefault(k => k.Name == PlanName);
                    if (p == null) return null;
                    using (var s = ZipYazici.Ac(fs, p))
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return FromXml<BackupOptions>(ms.ToArray());
                    }
                }
            }
            catch { return null; }
        }

        List<UserEntry> jobsUsers;
        List<PstEntry> jobsPsts;
        List<string> jobsRoots;

        public void Run(BackupOptions o, bool resume)
        {
            string targetFull = Path.GetFullPath(o.Target);
            o.Target = targetFull;

            ZipYazici w;
            var have = new HashSet<string>(StringComparer.Ordinal);
            if (resume && File.Exists(targetFull))
            {
                w = ZipYazici.Devam(targetFull);
                foreach (var r in w.Kayitlar) have.Add(r.Name);
                L("Yarım yedek bulundu: " + w.Kayitlar.Count + " dosya hazır, kaldığı yerden devam ediliyor.");
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(targetFull));
                w = ZipYazici.Olustur(targetFull);
                w.EkleBayt(PlanName, ToXml(o));
                w.Commit();
                have.Add(PlanName);
            }
            Ayar.Yaz("YarimYedek", targetFull);

            string mailTmp = null, sisTmp = null;
            agSuruculeri = new List<AgSurucu>();
            bool cancelled = false;
            int ok = 0, fail = 0;
            try
            {
                var jobs = BuildJobs(o, targetFull);

                if (o.Mail && !have.Contains(MailName))
                {
                    mailTmp = RunMailPassView();
                    if (mailTmp != null) jobs.Add(new Job { Src = mailTmp, Size = new FileInfo(mailTmp).Length, Entry = MailName });
                }

                if (o.PcBilgi || o.Yazicilar || o.Programlar)
                {
                    sisTmp = Path.Combine(Path.GetTempPath(), "ky_" + Util.Stamp());
                    Directory.CreateDirectory(sisTmp);
                    SistemEkle(o, jobs, have, sisTmp);
                    if (Cancel) throw new OperationCanceledException();
                }

                SqlEkle(o, jobs, have, targetFull);

                total = jobs.Sum(j => j.Size);
                var todo = new List<Job>();
                foreach (var j in jobs) { if (have.Contains(j.Entry)) done += j.Size; else todo.Add(j); }
                L("Toplam " + jobs.Count + " dosya, " + Util.FormatSize(total) + (done > 0 ? " (" + Util.FormatSize(done) + " önceden yazılmış)" : "") + ". Yedek yazılıyor...");

                long lastCommitBytes = done;
                var commitTimer = Stopwatch.StartNew();
                foreach (var j in todo)
                {
                    if (Cancel) throw new OperationCanceledException();
                    FileStream src;
                    string ad = j.Src;
                    try { if (j.Hazirla != null) j.Src = j.Hazirla(); src = Util.OkumaAc(j.Src); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        if (j.Bitti != null) j.Bitti();
                        j.Src = ad;
                        fail++; done += j.Size;
                        Atlanan.Add(j.Src + "  →  " + ex.Message);
                        L("  ! Atlandı: " + j.Src + " → " + ex.Message);
                        continue;
                    }
                    long startDone = done;
                    try { using (src)
                    {
                        DateTime t = DateTime.Now;
                        try { t = File.GetLastWriteTime(j.Src); } catch { }
                        bool compress = !Util.StoreExt.Contains(Path.GetExtension(j.Src));
                        string name = ad;
                        w.Ekle(j.Entry, t, src, compress, n => { done += n; P(name, false); }, () => Cancel);
                    } }
                    finally { if (j.Bitti != null) j.Bitti(); }
                    done = startDone + j.Size;
                    ok++; yazilan.Add(j.Entry);
                    if (done - lastCommitBytes > (256L << 20) || commitTimer.ElapsedMilliseconds > 15000 || j.Entry.StartsWith(Bolum.Pst + "/") || j.Entry.StartsWith(Bolum.Sql + "/"))
                    {
                        w.Commit(); lastCommitBytes = done; commitTimer.Restart();
                    }
                }

                string rapor = Rapor(o, jobs.Count, ok, fail, total, todo);
                w.EkleBayt("_yedek/rapor.txt", Encoding.UTF8.GetBytes(rapor));
                try
                {
                    RaporYolu = Path.Combine(Path.GetDirectoryName(targetFull), Path.GetFileNameWithoutExtension(targetFull) + "_rapor.txt");
                    File.WriteAllText(RaporYolu, rapor, new UTF8Encoding(true));
                }
                catch { RaporYolu = null; }

                var man = new BackupManifest
                {
                    Customer = o.Customer, Kisi = o.Kisi,
                    Computer = o.Computer ?? Environment.MachineName,
                    Date = DateTime.Now,
                    AppVersion = typeof(BackupEngine).Assembly.GetName().Version.ToString(),
                    Users = jobsUsers,
                    Psts = jobsPsts,
                    RootDrive = o.RootDrive,
                    RootFolders = jobsRoots,
                    HasMailList = have.Contains(MailName) || todo.Any(j => j.Entry == MailName),
                    MailUser = o.MailUser,
                    HasPrinters = have.Contains(Bolum.Yazicilar) || todo.Any(j => j.Entry == Bolum.Yazicilar),
                    WifiCount = have.Concat(todo.Select(j => j.Entry)).Distinct().Count(x => x.StartsWith(Bolum.Wifi + "/")),
                    Veritabanlari = o.Veritabanlari.Where(v => yazilan.Contains(Sql.Giris(v)) || have.Contains(Sql.Giris(v))).Select(v => v.Dosya ?? v.Ornek + "\\" + v.Ad).ToList(),
                    AgSuruculeri = agSuruculeri
                };
                w.EkleBayt(ManifestName, ToXml(man));
                w.Bitir();
                w.Commit();
            }
            catch (OperationCanceledException) { cancelled = true; }
            finally
            {
                if (durdurulan.Count > 0) { L("SQL servisleri başlatılıyor..."); try { Sql.ServisleriBaslat(durdurulan, L); } catch (Exception ex) { L("  ! " + ex.Message); } }
                w.Dispose();
                if (mailTmp != null) try { File.Delete(mailTmp); } catch { }
                if (sisTmp != null) try { Directory.Delete(sisTmp, true); } catch { }
            }

            if (cancelled)
            {
                if (DeleteOnCancel)
                {
                    try { File.Delete(targetFull); } catch { }
                    Ayar.Yaz("YarimYedek", "");
                    L("İptal edildi, yarım yedek silindi.");
                }
                else L("Durduruldu. Programı tekrar açınca kaldığı yerden devam edebilirsin.");
                return;
            }
            Ayar.Yaz("YarimYedek", "");
            P("", true);
            Basarili = true;
            L("BİTTİ. " + ok + " dosya yazıldı" + (fail > 0 ? ", " + fail + " dosya atlandı" : "") + ".");
            L("Yedek: " + targetFull + " (" + Util.FormatSize(new FileInfo(targetFull).Length) + ")");
            if (RaporYolu != null) L("Rapor: " + RaporYolu);
        }

        List<AgSurucu> agSuruculeri;
        bool yaziciAtlandi;
        List<string> durdurulan = new List<string>();
        readonly HashSet<string> yazilan = new HashSet<string>(StringComparer.Ordinal);

        // SQL Server veritabanları: her biri sırası gelince yedeklenir, zip'e yazılır, geçici dosyası silinir
        void SqlEkle(BackupOptions o, List<Job> jobs, HashSet<string> have, string targetFull)
        {
            var secili = o.Veritabanlari.Where(v => !v.Kapali).ToList();
            if (secili.Count == 0) return;
            L("Veritabanları: " + secili.Count);
            if (o.SqlServisDurdur && !Util.IsPE && secili.Any(v => v.Dosya != null && !have.Contains(Sql.Giris(v)))) durdurulan = Sql.ServisleriDurdur(L);
            // Dosya kopyaları önce: servis kısa süre kapalı kalsın
            var dosyalar = secili.Where(v => v.Dosya != null).ToList();
            int kalan = dosyalar.Count(v => !have.Contains(Sql.Giris(v)));
            var yeni = new List<Job>();
            foreach (var v in dosyalar)
                yeni.Add(new Job { Src = v.Dosya, Size = v.Boyut, Entry = Sql.Giris(v), Bitti = () => { if (--kalan == 0 && durdurulan.Count > 0) Sql.ServisleriBaslat(durdurulan, L); } });
            foreach (var v0 in secili.Where(x => x.Dosya == null))
            {
                var v = v0; string bak = null, tmp = null;
                yeni.Add(new Job
                {
                    Src = "SQL: " + v.Ornek + "\\" + v.Ad, Size = v.Boyut, Entry = Sql.Giris(v),
                    Hazirla = () =>
                    {
                        L("  SQL yedeği alınıyor: " + v.Ornek + "\\" + v.Ad);
                        bak = Sql.YedekAl(v, Path.GetDirectoryName(targetFull), () => Cancel, s => P("SQL  " + s, true), out tmp);
                        L("  Alındı ve doğrulandı: " + v.Ad + " (" + Util.FormatSize(new FileInfo(bak).Length) + ")");
                        return bak;
                    },
                    Bitti = () =>
                    {
                        if (bak != null) try { File.Delete(bak); } catch (Exception ex) { L("  ! Geçici dosya silinemedi: " + bak + " → " + ex.Message); }
                        if (tmp != null) try { Directory.Delete(tmp, true); } catch { }
                        bak = tmp = null;
                    }
                });
            }
            jobs.InsertRange(0, yeni);
        }

        // Outlook imzaları, otomatik tamamlama ve Yapışkan Notlar
        void KisiselEkle(BackupOptions o, List<Job> jobs, UserSel u, UserEntry ue, string targetFull, Action<string> err)
        {
            int n = jobs.Count;
            if (o.Imzalar)
            {
                foreach (var k in Paths.ImzaKlasorleri)
                {
                    string d = Path.Combine(u.Profile, Paths.OutlookOrtak, k);
                    if (Directory.Exists(d)) AddDir(jobs, d, Util.Entry(Bolum.Kullanicilar, u.Name, Bolum.Imzalar, k), targetFull, err);
                }
                string rc = Path.Combine(u.Profile, Paths.RoamCache);
                if (Directory.Exists(rc))
                    foreach (var f in new DirectoryInfo(rc).GetFiles("Stream_Autocomplete*.dat"))
                        jobs.Add(new Job { Src = f.FullName, Size = f.Length, Entry = Util.Entry(Bolum.Kullanicilar, u.Name, Bolum.Tamamlama, f.Name) });
                ue.Imzalar = jobs.Count > n;
                if (ue.Imzalar) L("  " + u.Name + " Outlook imza / otomatik tamamlama: " + (jobs.Count - n) + " dosya");
            }
            n = jobs.Count;
            if (o.Notlar)
            {
                string d = Path.Combine(u.Profile, Paths.Notlar);
                if (File.Exists(Path.Combine(d, "plum.sqlite"))) AddDir(jobs, d, Util.Entry(Bolum.Kullanicilar, u.Name, Bolum.Notlar), targetFull, err);
                ue.Notlar = jobs.Count > n;
                if (ue.Notlar) L("  " + u.Name + " Yapışkan Notlar alındı");
            }
            string dz = o.Duzen ? Sistem.DuzenOku(u.Profile) : null;
            ue.Duzen = dz != null;
            if (dz != null)
            {
                string t = Path.Combine(Path.GetTempPath(), "ky_duzen_" + Guid.NewGuid().ToString("N") + ".txt");
                jobs.Add(new Job { Src = u.Name + " masaüstü düzeni", Size = dz.Length, Entry = Util.Entry(Bolum.Kullanicilar, u.Name, Bolum.Duzen),
                    Hazirla = () => { File.WriteAllText(t, dz, Encoding.ASCII); return t; }, Bitti = () => { try { File.Delete(t); } catch { } } });
                L("  " + u.Name + " masaüstü simge düzeni alındı");
            }
        }

        // Yazıcılar, Wi-Fi, ağ sürücüleri ve anahtarlar
        void SistemEkle(BackupOptions o, List<Job> jobs, HashSet<string> have, string tmp)
        {
            Action<string, string> ekle = (dosya, ad) => jobs.Add(new Job { Src = dosya, Size = new FileInfo(dosya).Length, Entry = ad });
            if (o.PcBilgi)
            {
                L("Ağ sürücüleri, Wi-Fi ve anahtarlar okunuyor...");
                try
                {
                    agSuruculeri = Sistem.AgSuruculeri(o.Users, L);
                    foreach (var a in agSuruculeri) L("  " + a.Kullanici + ": " + a.Harf + "  " + a.Yol);
                    if (!have.Contains(Bolum.PcBilgi))
                    {
                        string wk = Path.Combine(tmp, "wifi"); Directory.CreateDirectory(wk);
                        L("  Wi-Fi ağı: " + Sistem.WifiAl(wk, L));
                        foreach (var f in Directory.GetFiles(wk, "*.xml")) ekle(f, Util.Entry(Bolum.Wifi, Path.GetFileName(f)));
                        string t = Path.Combine(tmp, "pc.txt");
                        File.WriteAllText(t, (string.IsNullOrEmpty(o.Customer) ? "" : "Firma: " + o.Customer + "\r\n") + (string.IsNullOrEmpty(o.Kisi) ? "" : "Kullanan kişi: " + o.Kisi + "\r\n") + Sistem.PcBilgi(o.Users, agSuruculeri, wk, Disk.Liste()), new UTF8Encoding(true));
                        ekle(t, Bolum.PcBilgi);
                    }
                }
                catch (Exception ex) { L("  ! PC bilgileri alınamadı: " + ex.Message); Atlanan.Add("PC bilgileri  →  " + ex.Message); }
            }
            if (o.Programlar && !have.Contains(Bolum.Programlar))
                try
                {
                    string pr = Path.Combine(tmp, "programlar.txt");
                    File.WriteAllText(pr, Sistem.Programlar(o.Users), new UTF8Encoding(true));
                    ekle(pr, Bolum.Programlar);
                    L("Kurulu program listesi alındı.");
                }
                catch (Exception ex) { L("  ! Program listesi alınamadı: " + ex.Message); Atlanan.Add("Kurulu program listesi  →  " + ex.Message); }
            if (o.Yazicilar && !have.Contains(Bolum.Yazicilar) && !Cancel)
            {
                // Yalnızca PDF, XPS, faks gibi sanal yazıcılar varsa yedeklenecek bir şey yok
                bool yaziciYok = false; try { yaziciYok = Sistem.YaziciAdlari().Count == 0; } catch { }
                if (yaziciYok) { L("Bu PC'ye doğrudan kurulu yazıcı yok, yazıcı yedeği atlandı (paylaşımdan bağlılar PC Bilgileri'nde yazar)."); yaziciAtlandi = true; return; }
                L("Yazıcılar yedekleniyor (birkaç dakika sürebilir)...");
                string y = Path.Combine(tmp, "yazicilar.printerExport");
                bool ok = false;
                try { ok = Sistem.YaziciAl(y, () => Cancel, L); } catch (Exception ex) { L("  ! " + ex.Message); }
                if (ok) ekle(y, Bolum.Yazicilar); else if (!Cancel) Atlanan.Add("Yazıcılar  →  yedek alınamadı, listesi \"PC Bilgileri.txt\" içinde");
            }
        }

        string Rapor(BackupOptions o, int dosya, int ok, int fail, long toplam, List<Job> todo)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kullanıcı Yedek — yedek raporu");
            sb.AppendLine("Hazırlayan program: Kullanıcı Yedek " + typeof(BackupEngine).Assembly.GetName().Version.ToString(3));
            sb.AppendLine("Tarih        : " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"));
            sb.AppendLine("Bilgisayar   : " + (o.Computer ?? Environment.MachineName));
            if (!string.IsNullOrEmpty(o.Customer)) sb.AppendLine("Firma        : " + o.Customer);
            if (!string.IsNullOrEmpty(o.Kisi)) sb.AppendLine("Kullanan kişi: " + o.Kisi);
            sb.AppendLine("Yedek dosyası: " + o.Target);
            sb.AppendLine("Toplam       : " + dosya + " dosya, " + Util.FormatSize(toplam));
            sb.AppendLine("Bu oturumda yazılan: " + ok + " dosya" + (fail > 0 ? ", atlanan: " + fail : ""));
            sb.AppendLine();
            foreach (var u in jobsUsers)
            {
                sb.AppendLine("Kullanıcı: " + u.Name);
                if (u.Folders.Count > 0) sb.AppendLine("  Klasörler : " + string.Join(", ", u.Folders));
                var br = new List<string>();
                if (u.Chrome) br.Add("Chrome"); if (u.Edge) br.Add("Edge"); if (u.Firefox) br.Add("Firefox");
                if (br.Count > 0) sb.AppendLine("  Tarayıcı  : " + string.Join(", ", br));
                if (u.Imzalar) sb.AppendLine("  Outlook imzaları ve otomatik tamamlama");
                if (u.Notlar) sb.AppendLine("  Yapışkan Notlar");
                if (u.Duzen) sb.AppendLine("  Masaüstü simge düzeni");
            }
            if (jobsRoots.Count > 0) sb.AppendLine("Ana dizin klasörleri (" + o.RootDrive + "): " + string.Join(", ", jobsRoots));
            if (jobsPsts.Count > 0)
            {
                sb.AppendLine("Outlook PST:");
                foreach (var p in jobsPsts) sb.AppendLine("  " + p.OriginalPath + "  (" + Util.FormatSize(p.Size) + ")");
            }
            sb.AppendLine("Mail hesap listesi: " + (todo.Any(j => j.Entry == MailName) ? "alındı" : "yok"));
            if (o.Veritabanlari.Count > 0)
            {
                sb.AppendLine("Veritabanları:");
                foreach (var v in o.Veritabanlari)
                    sb.AppendLine("  " + (v.Dosya ?? v.Ornek + "\\" + v.Ad) + "  →  " + (v.Kapali ? "ALINMADI (kapalı)" : yazilan.Contains(Sql.Giris(v)) ? (v.Dosya != null ? "dosya kopyası" : "alındı, doğrulandı") : todo.Any(j => j.Entry == Sql.Giris(v)) ? "ALINMADI" : "önceki oturumda alındı"));
            }
            if (o.Yazicilar) sb.AppendLine("Yazıcılar: " + (todo.Any(j => j.Entry == Bolum.Yazicilar) ? "sürücüleriyle alındı" : yaziciAtlandi ? "doğrudan kurulu yazıcı yok" : "bu oturumda alınmadı"));
            if (o.PcBilgi)
            {
                sb.AppendLine("Ağ sürücüleri: " + (agSuruculeri.Count == 0 ? "yok" : ""));
                foreach (var a in agSuruculeri) sb.AppendLine("  " + a.Harf + "  " + a.Yol + "  [" + a.Kullanici + "]");
                sb.AppendLine("Wi-Fi şifreleri ve lisans anahtarları: zip içinde \"" + Bolum.PcBilgi + "\"");
            }
            if (o.Programlar) sb.AppendLine("Kurulu program listesi: zip içinde \"" + Bolum.Programlar + "\"");
            if (Bulut.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("BULUTTA OLDUĞU İÇİN ALINMAYAN DOSYALAR (" + Bulut.Count + ", " + Util.FormatSize(BulutBoyut) + ")");
                sb.AppendLine("Bu dosyalar bilgisayara indirilmemiş, sadece OneDrive'da duruyor. Müşteri OneDrive'a girince geri gelir.");
                foreach (var b in Bulut) sb.AppendLine("  " + b);
            }
            if (Atlanan.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("ATLANAN DOSYALAR (" + Atlanan.Count + "):");
                foreach (var a in Atlanan) sb.AppendLine("  " + a);
            }
            return sb.ToString();
        }

        List<Job> BuildJobs(BackupOptions o, string targetFull)
        {
            var jobs = new List<Job>();
            jobsUsers = new List<UserEntry>();
            jobsPsts = new List<PstEntry>();
            jobsRoots = new List<string>();
            int cloud = 0;
            Action<string> err = e => L("  ! Okunamadı: " + e);

            L("Dosyalar taranıyor...");
            foreach (var u in o.Users)
            {
                if (Cancel) throw new OperationCanceledException();
                var ue = new UserEntry { Name = u.Name, ProfilePath = u.Profile };
                var klasorler = u.Klasorler.Count > 0 ? u.Klasorler : u.Folders.Select(f => new KlasorSec { Rel = f, Canon = f }).ToList();
                foreach (var k in klasorler)
                {
                    string dir = Path.Combine(u.Profile, k.Rel);
                    if (!Directory.Exists(dir)) continue;
                    if (!ue.Folders.Contains(k.Canon)) ue.Folders.Add(k.Canon);
                    int before = jobs.Count;
                    var haric = new HashSet<string>(k.Haric.Select(h => Path.Combine(dir, h)), StringComparer.OrdinalIgnoreCase);
                    cloud += AddDir(jobs, dir, Util.Entry(Bolum.Kullanicilar, u.Name, Bolum.Dosyalar, k.Canon), targetFull, err, haric);
                    L("  " + u.Name + "\\" + k.Rel + (k.Rel != k.Canon ? " → " + k.Canon : "") + ": " + (jobs.Count - before) + " dosya");
                }
                ue.Files = ue.Folders.Count > 0;
                if (o.Chrome) ue.Chrome = AddBrowser(jobs, u, Paths.Chrome, "Chrome", err);
                if (o.Edge) ue.Edge = AddBrowser(jobs, u, Paths.Edge, "Edge", err);
                if (o.Firefox) ue.Firefox = AddBrowser(jobs, u, Paths.Firefox, "Firefox", err);
                KisiselEkle(o, jobs, u, ue, targetFull, err);
                jobsUsers.Add(ue);
            }

            // Ana dizin (C:\) klasörleri — yedekte ayrı bölümde ("R/")
            foreach (var rf in o.RootFolders)
            {
                if (Cancel) throw new OperationCanceledException();
                string dir = Path.Combine(o.RootDrive, rf);
                if (!Directory.Exists(dir)) { L("  ! Bulunamadı: " + dir); continue; }
                jobsRoots.Add(rf);
                int before = jobs.Count;
                cloud += AddDir(jobs, dir, Util.Entry(Bolum.AnaDizin, rf), targetFull, err);
                L("  " + dir + ": " + (jobs.Count - before) + " dosya");
            }
            if (cloud > 0) L("  Bulutta duran (bilgisayara indirilmemiş) " + cloud + " OneDrive dosyası alınmayacak (" + Util.FormatSize(BulutBoyut) + "). Raporda listeli.");

            int i = 1;
            foreach (var pst in o.Psts)
            {
                var fi = new FileInfo(pst);
                if (!fi.Exists) { L("  ! PST bulunamadı: " + pst); i++; continue; }
                string owner = o.Users.Where(u => pst.StartsWith(u.Profile.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).Select(u => u.Name).FirstOrDefault();
                var pe = new PstEntry { OriginalPath = fi.FullName, Size = fi.Length, User = owner ?? "", ZipName = Util.Entry(Bolum.Pst, i + "_" + fi.Name) };
                jobsPsts.Add(pe);
                jobs.Add(new Job { Src = fi.FullName, Size = fi.Length, Entry = pe.ZipName });
                L("  PST: " + fi.FullName + " (" + Util.FormatSize(fi.Length) + ")");
                i++;
            }
            return jobs;
        }

        // Klasördeki dosyaları ekler (PST/OST hariç); bulutta duran dosya sayısını döndürür
        int AddDir(List<Job> jobs, string dir, string prefix, string targetFull, Action<string> err, HashSet<string> haric = null)
        {
            int cloud = 0;
            Func<DirectoryInfo, bool> skip = null;
            if (haric != null && haric.Count > 0) skip = d => haric.Contains(d.FullName);
            foreach (var f in Util.EnumFiles(dir, skip, err))
            {
                string ext = f.Extension;
                if (ext.Equals(".pst", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ost", StringComparison.OrdinalIgnoreCase)) continue;
                if (Util.IsCloudOnly(f))
                {
                    cloud++;
                    long len = 0; try { len = f.Length; } catch { }
                    BulutBoyut += len;
                    Bulut.Add(f.FullName + "  (" + Util.FormatSize(len) + ")");
                    continue;
                }
                if (f.FullName.Equals(targetFull, StringComparison.OrdinalIgnoreCase)) continue;
                jobs.Add(new Job { Src = f.FullName, Size = f.Length, Entry = Util.Entry(prefix, Util.Rel(dir, f.FullName)) });
            }
            return cloud;
        }

        bool AddBrowser(List<Job> jobs, UserSel u, string rel, string name, Action<string> err)
        {
            string dir = Path.Combine(u.Profile, rel);
            if (!Directory.Exists(dir)) return false;
            int before = jobs.Count;
            foreach (var f in Util.EnumFiles(dir, BrowserSkip.Skip, err))
            {
                if (BrowserSkip.SkipFile(f)) continue;
                jobs.Add(new Job { Src = f.FullName, Size = f.Length, Entry = Util.Entry(Bolum.Kullanicilar, u.Name, name, Util.Rel(dir, f.FullName)) });
            }
            L("  " + u.Name + " " + name + ": " + (jobs.Count - before) + " dosya");
            return jobs.Count > before;
        }

        string RunMailPassView()
        {
            string exe = Path.Combine(Util.AppDir, "mailpv.exe");
            if (!File.Exists(exe)) { L("  ! mailpv.exe bulunamadı, mail hesapları atlandı."); return null; }
            string tmp = Path.Combine(Path.GetTempPath(), "mailpv_" + Util.Stamp() + ".txt");
            try
            {
                var psi = new ProcessStartInfo(exe, "/stext \"" + tmp + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() };
                using (var p = Process.Start(psi))
                {
                    if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } }
                }
                if (File.Exists(tmp))
                {
                    L("  Mail hesapları alındı (" + Environment.UserName + " kullanıcısı).");
                    return tmp;
                }
                L("  ! Mail PassView çıktı üretmedi (antivirüs engellemiş olabilir).");
            }
            catch (Exception ex) { L("  ! Mail PassView çalışmadı: " + ex.Message); }
            return null;
        }
    }

    class RestoreEngine : EngineBase
    {
        public static BackupManifest ReadManifest(string path)
        {
            if (!ZipYazici.TamamMi(path) && BackupEngine.ReadPlanIfIncomplete(path) != null)
                throw new InvalidDataException("Bu yedek tamamlanmamış. Yedeği alındığı bilgisayarda programı açıp devam ettir.");
            YedekOkuyucu r;
            try { r = new YedekOkuyucu(path); }
            catch (Exception ex) { throw new InvalidDataException("Yedek açılamadı: " + ex.Message); }
            using (r)
            {
                var m = r.Get(BackupEngine.ManifestName);
                if (m == null) throw new InvalidDataException("Bu dosya Kullanıcı Yedek ile alınmış bir yedek değil.");
                return FromXml<BackupManifest>(r.ReadAll(m));
            }
        }

        // Durum dosyası: yedeğin yanında (yazılamazsa ProgramData)
        public static string StateFile(string kydPath)
        {
            string side = kydPath + ".geriyukle.xml";
            try
            {
                string test = kydPath + ".yazmatest";
                File.WriteAllText(test, "");
                File.Delete(test);
                return side;
            }
            catch
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KullaniciYedek");
                Directory.CreateDirectory(dir);
                return Path.Combine(dir, Path.GetFileName(kydPath) + ".geriyukle.xml");
            }
        }

        public static RestoreOptions ReadState(string stateFile)
        {
            try { return FromXml<RestoreOptions>(File.ReadAllBytes(stateFile)); } catch { return null; }
        }

        public static void ClearState(string stateFile)
        {
            try { File.Delete(stateFile); } catch { }
            try { File.Delete(stateFile + ".log"); } catch { }
            Ayar.Yaz("YarimGeriYukle", "");
        }

        public void Run(RestoreOptions o, bool resume)
        {
            string state = StateFile(o.ZipPath);
            string logFile = state + ".log";
            var doneKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (resume && File.Exists(logFile))
            {
                foreach (var line in File.ReadAllLines(logFile, Encoding.UTF8)) if (line.Length > 0) doneKeys.Add(line);
                L("Yarım geri yükleme: " + doneKeys.Count + " dosya önceden yazılmış, kaldığı yerden devam ediliyor.");
            }
            else
            {
                o.Renamed = false;
                try { File.Delete(logFile); } catch { }
            }
            File.WriteAllBytes(state, ToXml(o));
            Ayar.Yaz("YarimGeriYukle", state);

            using (var rd = new YedekOkuyucu(o.ZipPath))
            {
                var jobs = new List<Job>();
                var renameDirs = new List<string>();
                var all = rd.Items;

                foreach (var m in o.Users)
                {
                    string n = m.Src.Name;
                    if (m.Files) AddPrefix(jobs, all, Util.Entry(Bolum.Kullanicilar, n, Bolum.Dosyalar) + "/", m.TargetProfile, true);
                    if (m.Chrome) AddBrowser(jobs, all, renameDirs, n, "Chrome", Path.Combine(m.TargetProfile, Paths.Chrome));
                    if (m.Edge) AddBrowser(jobs, all, renameDirs, n, "Edge", Path.Combine(m.TargetProfile, Paths.Edge));
                    if (m.Firefox) AddBrowser(jobs, all, renameDirs, n, "Firefox", Path.Combine(m.TargetProfile, Paths.Firefox));
                    if (m.Imzalar)
                    {
                        AddPrefix(jobs, all, Util.Entry(Bolum.Kullanicilar, n, Bolum.Imzalar) + "/", Path.Combine(m.TargetProfile, Paths.OutlookOrtak));
                        TamamlamaEkle(jobs, all, n, Path.Combine(m.TargetProfile, Paths.RoamCache));
                    }
                    if (m.Notlar) AddBrowser(jobs, all, renameDirs, n, Bolum.Notlar, Path.Combine(m.TargetProfile, Paths.Notlar));
                }

                if (!string.IsNullOrEmpty(o.SqlKlasor)) AddPrefix(jobs, all, Bolum.Sql + "/", o.SqlKlasor);

                foreach (var rm in o.Roots)
                    AddPrefix(jobs, all, Util.Entry(Bolum.AnaDizin, rm.Folder) + "/", rm.Target);

                var pstRename = new List<string>();
                foreach (var p in o.Psts)
                {
                    var r = rd.Get(p.Pst.ZipName);
                    if (r == null) { L("  ! Yedekte yok: " + p.Pst.ZipName); continue; }
                    jobs.Add(new Job { Rec = r, Dest = p.Target, Size = r.Size });
                    if (File.Exists(p.Target)) pstRename.Add(p.Target);
                }

                if (!string.IsNullOrEmpty(o.MailDesktop))
                {
                    var r = rd.Get(BackupEngine.MailName);
                    if (r != null) jobs.Add(new Job { Rec = r, Dest = Path.Combine(o.MailDesktop, "Mail Hesapları.txt"), Size = r.Size });
                }

                // Mevcut tarayıcı profillerini ve PST'leri kenara al (yalnız ilk seferde)
                if (!o.Renamed)
                {
                    foreach (var d in renameDirs)
                    {
                        if (!Directory.Exists(d)) continue;
                        string nd = d + ".eski_" + Util.Stamp();
                        try { Directory.Move(d, nd); L("  Eski klasör kenara alındı: " + nd); }
                        catch (Exception ex) { L("  ! Kenara alınamadı (üzerine yazılacak): " + d + " → " + ex.Message); }
                    }
                    foreach (var f in pstRename)
                    {
                        string nf = f + ".eski_" + Util.Stamp();
                        try { File.Move(f, nf); L("  Mevcut PST kenara alındı: " + nf); }
                        catch (Exception ex) { L("  ! PST kenara alınamadı: " + f + " → " + ex.Message); }
                    }
                    o.Renamed = true;
                    File.WriteAllBytes(state, ToXml(o));
                }

                total = jobs.Sum(j => j.Size);
                var todo = new List<Job>();
                foreach (var j in jobs) { if (doneKeys.Contains(j.Rec.Name + "|" + j.Dest)) done += j.Size; else todo.Add(j); }
                L("Toplam " + jobs.Count + " dosya, " + Util.FormatSize(total) + ". Geri yükleniyor...");

                int ok = 0, fail = 0;
                using (var log = new FileStream(logFile, FileMode.Append, FileAccess.Write, FileShare.Read))
                using (var lw = new StreamWriter(log, new UTF8Encoding(false)))
                {
                    var commitTimer = Stopwatch.StartNew();
                    try
                    {
                        foreach (var j in todo)
                        {
                            if (Cancel) throw new OperationCanceledException();
                            long startDone = done;
                            try
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(j.Dest));
                                if (File.Exists(j.Dest))
                                {
                                    var a = File.GetAttributes(j.Dest);
                                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(j.Dest, a & ~FileAttributes.ReadOnly);
                                }
                                using (var s = rd.Open(j.Rec))
                                using (var d = new FileStream(j.Dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                                {
                                    var buf = new byte[1 << 20];
                                    int n;
                                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                                    {
                                        d.Write(buf, 0, n);
                                        done += n; P(j.Dest, false);
                                        if (Cancel) throw new OperationCanceledException();
                                    }
                                }
                                try { File.SetLastWriteTime(j.Dest, j.Rec.Time); } catch { }
                                lw.WriteLine(j.Rec.Name + "|" + j.Dest);
                                if (commitTimer.ElapsedMilliseconds > 3000) { lw.Flush(); log.Flush(true); commitTimer.Restart(); }
                                ok++;
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { fail++; L("  ! Yazılamadı: " + j.Dest + " → " + ex.Message); }
                            done = startDone + j.Size;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        lw.Flush(); log.Flush(true);
                        L("Durduruldu. Programı tekrar açınca kaldığı yerden devam edebilirsin.");
                        return;
                    }
                }

                SistemYukle(o, rd, all);

                P("", true);
                ClearState(state);
                Basarili = true;
                L("BİTTİ. " + ok + " dosya geri yüklendi" + (fail > 0 ? ", " + fail + " dosya yazılamadı" : "") + ".");
            }
        }

        // Otomatik tamamlama dosyasının adı Outlook profiline özel; yeni profildeki dosyanın adıyla yazılır
        void TamamlamaEkle(List<Job> jobs, List<YedekOge> all, string user, string hedef)
        {
            var r = all.Where(x => x.Name.StartsWith(Util.Entry(Bolum.Kullanicilar, user, Bolum.Tamamlama) + "/", StringComparison.Ordinal)).OrderByDescending(x => x.Size).FirstOrDefault();
            if (r == null) return;
            FileInfo yeni = null;
            try { if (Directory.Exists(hedef)) yeni = new DirectoryInfo(hedef).GetFiles("Stream_Autocomplete*.dat").OrderByDescending(f => f.LastWriteTime).FirstOrDefault(); } catch { }
            if (yeni == null) L("  Not: Outlook bu PC'de henüz açılmamış; otomatik tamamlama için Outlook'u bir kez açıp yalnızca bu bölümü tekrar geri yükle.");
            else try { if (!File.Exists(yeni.FullName + ".eski")) File.Copy(yeni.FullName, yeni.FullName + ".eski"); } catch { }
            jobs.Add(new Job { Rec = r, Dest = yeni != null ? yeni.FullName : Path.Combine(hedef, Path.GetFileName(r.Name.Replace('/', '\\'))), Size = r.Size });
        }

        void SistemYukle(RestoreOptions o, YedekOkuyucu rd, List<YedekOge> all)
        {
            foreach (var a in o.AgSuruculeri)
                try { L("Ağ sürücüleri: " + a.Profil); Sistem.AgSurucuYaz(a.Profil, a.Suruculer, L); }
                catch (Exception ex) { L("  ! " + ex.Message); }
            foreach (var m in o.Users.Where(x => x.Duzen))
                try
                {
                    var r = rd.Get(Util.Entry(Bolum.Kullanicilar, m.Src.Name, Bolum.Duzen));
                    if (r != null) Sistem.DuzenYaz(m.TargetProfile, Encoding.ASCII.GetString(rd.ReadAll(r)), L);
                }
                catch (Exception ex) { L("  ! Masaüstü düzeni: " + ex.Message); }
            if ((!o.Wifi && !o.Yazicilar) || Util.IsPE) return;
            string tmp = Path.Combine(Path.GetTempPath(), "ky_" + Util.Stamp());
            Directory.CreateDirectory(tmp);
            try
            {
                if (o.Wifi)
                {
                    L("Wi-Fi ağları ekleniyor...");
                    int i = 0;
                    foreach (var r in all.Where(x => x.Name.StartsWith(Bolum.Wifi + "/", StringComparison.Ordinal)))
                        try { string f = Path.Combine(tmp, "w" + ++i + ".xml"); File.WriteAllBytes(f, rd.ReadAll(r)); Sistem.WifiYukle(f, L); }
                        catch (Exception ex) { L("  ! " + r.Name + " → " + ex.Message); }
                }
                var y = o.Yazicilar ? rd.Get(Bolum.Yazicilar) : null;
                if (y != null)
                    try
                    {
                        L("Yazıcılar geri yükleniyor (birkaç dakika sürebilir)...");
                        string f = Path.Combine(tmp, "yazicilar.printerExport");
                        using (var s = rd.Open(y)) using (var d = File.Create(f)) s.CopyTo(d);
                        Sistem.YaziciYukle(f, () => Cancel, L);
                    }
                    catch (Exception ex) { L("  ! Yazıcılar: " + ex.Message); }
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        void AddPrefix(List<Job> jobs, List<YedekOge> all, string prefix, string targetRoot, bool oneDriveNormal = false)
        {
            string rootFull = Path.GetFullPath(targetRoot).TrimEnd('\\') + "\\";
            foreach (var r in all)
            {
                if (!r.Name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string rest = r.Name.Substring(prefix.Length).Replace('/', '\\');
                if (rest.Length == 0) continue;
                if (oneDriveNormal) rest = Util.OneDriveNormal(rest);
                string dest = Path.GetFullPath(Path.Combine(targetRoot, rest));
                if (!dest.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) continue; // güvenlik
                jobs.Add(new Job { Rec = r, Dest = dest, Size = r.Size });
            }
        }

        void AddBrowser(List<Job> jobs, List<YedekOge> all, List<string> renameDirs, string user, string name, string targetDir)
        {
            string prefix = Util.Entry(Bolum.Kullanicilar, user, name) + "/";
            if (!all.Any(r => r.Name.StartsWith(prefix, StringComparison.Ordinal))) return;
            renameDirs.Add(targetDir);
            AddPrefix(jobs, all, prefix, targetDir);
        }
    }
}

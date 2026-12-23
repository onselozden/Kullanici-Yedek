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

            string mailTmp = null;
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
                    try { src = Util.OkumaAc(j.Src); }
                    catch (Exception ex)
                    {
                        fail++; done += j.Size;
                        Atlanan.Add(j.Src + "  →  " + ex.Message);
                        L("  ! Atlandı: " + j.Src + " → " + ex.Message);
                        continue;
                    }
                    long startDone = done;
                    using (src)
                    {
                        DateTime t = DateTime.Now;
                        try { t = File.GetLastWriteTime(j.Src); } catch { }
                        bool compress = !Util.StoreExt.Contains(Path.GetExtension(j.Src));
                        string name = j.Src;
                        w.Ekle(j.Entry, t, src, compress, n => { done += n; P(name, false); }, () => Cancel);
                    }
                    done = startDone + j.Size;
                    ok++;
                    if (done - lastCommitBytes > (256L << 20) || commitTimer.ElapsedMilliseconds > 15000 || j.Entry.StartsWith(Bolum.Pst + "/"))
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
                    Customer = o.Customer,
                    Computer = o.Computer ?? Environment.MachineName,
                    Date = DateTime.Now,
                    AppVersion = typeof(BackupEngine).Assembly.GetName().Version.ToString(),
                    Users = jobsUsers,
                    Psts = jobsPsts,
                    RootDrive = o.RootDrive,
                    RootFolders = jobsRoots,
                    HasMailList = have.Contains(MailName) || todo.Any(j => j.Entry == MailName),
                    MailUser = o.MailUser
                };
                w.EkleBayt(ManifestName, ToXml(man));
                w.Bitir();
                w.Commit();
            }
            catch (OperationCanceledException) { cancelled = true; }
            finally
            {
                w.Dispose();
                if (mailTmp != null) try { File.Delete(mailTmp); } catch { }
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

        string Rapor(BackupOptions o, int dosya, int ok, int fail, long toplam, List<Job> todo)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Kullanıcı Yedek — yedek raporu");
            sb.AppendLine("Hazırlayan program: Kullanıcı Yedek " + typeof(BackupEngine).Assembly.GetName().Version.ToString(3));
            sb.AppendLine("Tarih        : " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"));
            sb.AppendLine("Bilgisayar   : " + (o.Computer ?? Environment.MachineName));
            if (!string.IsNullOrEmpty(o.Customer)) sb.AppendLine("Müşteri      : " + o.Customer);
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
            }
            if (jobsRoots.Count > 0) sb.AppendLine("Ana dizin klasörleri (" + o.RootDrive + "): " + string.Join(", ", jobsRoots));
            if (jobsPsts.Count > 0)
            {
                sb.AppendLine("Outlook PST:");
                foreach (var p in jobsPsts) sb.AppendLine("  " + p.OriginalPath + "  (" + Util.FormatSize(p.Size) + ")");
            }
            sb.AppendLine("Mail hesap listesi: " + (todo.Any(j => j.Entry == MailName) ? "alındı" : "yok"));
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
                }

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

                P("", true);
                ClearState(state);
                Basarili = true;
                L("BİTTİ. " + ok + " dosya geri yüklendi" + (fail > 0 ? ", " + fail + " dosya yazılamadı" : "") + ".");
            }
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

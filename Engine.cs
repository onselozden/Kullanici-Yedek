using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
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
        public string Dest; // geri yüklemede
        public ZipArchiveEntry ZipEntry;
    }

    abstract class EngineBase
    {
        public Action<string> Log;
        public Action<long, long, string> Progress;
        public volatile bool Cancel;
        protected Stopwatch sw = new Stopwatch();
        protected long done, total;

        protected void L(string s) { if (Log != null) Log(s); }

        protected void P(string name, bool force)
        {
            if (!force && sw.ElapsedMilliseconds < 150) return;
            sw.Restart();
            if (Progress != null) Progress(done, total, name);
        }

        protected void CopyStream(Stream from, Stream to, string name)
        {
            var buf = new byte[1 << 20];
            int n;
            while ((n = from.Read(buf, 0, buf.Length)) > 0)
            {
                to.Write(buf, 0, n);
                done += n;
                P(name, false);
                if (Cancel) throw new OperationCanceledException();
            }
        }
    }

    // Tarayıcı klasörlerinde gereksiz önbellekler
    static class BrowserSkip
    {
        static readonly HashSet<string> Dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cache","Code Cache","GPUCache","ShaderCache","GrShaderCache","GraphiteDawnCache","DawnCache","DawnWebGPUCache",
            "DawnGraphiteCache","Crashpad","CacheStorage","ScriptCache","component_crx_cache","Safe Browsing",
            "optimization_guide_model_store","OnDeviceHeadSuggestModel","Snapshots","Crash Reports","Pending Pings","cache2","startupCache"
        };
        public static bool Skip(DirectoryInfo d) { return Dirs.Contains(d.Name) || d.Name.Equals("Sessions", StringComparison.OrdinalIgnoreCase) || d.Name.Equals("sessionstore-backups", StringComparison.OrdinalIgnoreCase); }

        // Geçmiş dosyaları (yedeklenmez)
        static readonly HashSet<string> HistoryFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Chrome / Edge
            "History","History-journal","Archived History","Archived History-journal","Visited Links","Top Sites","Top Sites-journal",
            "Shortcuts","Shortcuts-journal","Network Action Predictor","Network Action Predictor-journal","History Provider Cache",
            "Current Session","Current Tabs","Last Session","Last Tabs","Media History","Media History-journal",
            // Firefox
            "formhistory.sqlite","sessionstore.jsonlz4"
        };

        public static bool SkipFile(FileInfo f)
        {
            if (HistoryFiles.Contains(f.Name)) return true;
            // Firefox: places.sqlite = geçmiş + yer imleri. Yer imi yedeği (bookmarkbackups) varsa atla,
            // Firefox açılışta yer imlerini oradan geri yükler.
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
        public void Run(BackupOptions o)
        {
            var jobs = new List<Job>();
            var man = new BackupManifest
            {
                Computer = Environment.MachineName,
                Date = DateTime.Now,
                AppVersion = typeof(BackupEngine).Assembly.GetName().Version.ToString()
            };
            string targetFull = Path.GetFullPath(o.Target);
            int cloud = 0;
            Action<string> err = e => L("  ! Okunamadı: " + e);

            L("Dosyalar taranıyor...");
            foreach (var u in o.Users)
            {
                var ue = new UserEntry { Name = u.Name, ProfilePath = u.Profile };

                foreach (var folder in u.Folders)
                {
                    string dir = Path.Combine(u.Profile, folder);
                    if (!Directory.Exists(dir)) continue;
                    ue.Folders.Add(folder);
                    int before = jobs.Count;
                    foreach (var f in Util.EnumFiles(dir, null, err))
                    {
                        string ext = f.Extension;
                        if (ext.Equals(".pst", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ost", StringComparison.OrdinalIgnoreCase)) continue;
                        if (Util.IsCloudOnly(f)) { cloud++; continue; }
                        if (f.FullName.Equals(targetFull, StringComparison.OrdinalIgnoreCase)) continue;
                        jobs.Add(new Job { Src = f.FullName, Size = f.Length, Entry = Util.Entry("U", u.Name, "Files", folder, Util.Rel(dir, f.FullName)) });
                    }
                    L("  " + u.Name + "\\" + folder + ": " + (jobs.Count - before) + " dosya");
                }
                ue.Files = ue.Folders.Count > 0;

                if (o.Chrome) ue.Chrome = AddBrowser(jobs, u, Paths.Chrome, "Chrome", err);
                if (o.Edge) ue.Edge = AddBrowser(jobs, u, Paths.Edge, "Edge", err);
                if (o.Firefox) ue.Firefox = AddBrowser(jobs, u, Paths.Firefox, "Firefox", err);

                man.Users.Add(ue);
            }
            if (cloud > 0) L("  Bulutta duran (indirilmemiş) " + cloud + " OneDrive dosyası atlandı.");

            int i = 1;
            foreach (var pst in o.Psts)
            {
                var fi = new FileInfo(pst);
                if (!fi.Exists) { L("  ! PST bulunamadı: " + pst); continue; }
                string owner = o.Users.Where(u => pst.StartsWith(u.Profile.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).Select(u => u.Name).FirstOrDefault();
                var pe = new PstEntry { OriginalPath = fi.FullName, Size = fi.Length, User = owner ?? "", ZipName = Util.Entry("PST", i + "_" + fi.Name) };
                man.Psts.Add(pe);
                jobs.Add(new Job { Src = fi.FullName, Size = fi.Length, Entry = pe.ZipName });
                L("  PST: " + fi.FullName + " (" + Util.FormatSize(fi.Length) + ")");
                i++;
            }

            string mailTmp = null;
            if (o.Mail)
            {
                mailTmp = RunMailPassView();
                if (mailTmp != null)
                {
                    man.HasMailList = true;
                    man.MailUser = Environment.UserName;
                    jobs.Add(new Job { Src = mailTmp, Size = new FileInfo(mailTmp).Length, Entry = "Mail/MailHesaplari.txt" });
                }
            }

            total = jobs.Sum(j => j.Size);
            L("Toplam " + jobs.Count + " dosya, " + Util.FormatSize(total) + ". Yedek yazılıyor...");
            Directory.CreateDirectory(Path.GetDirectoryName(targetFull));

            int ok = 0, fail = 0;
            bool cancelled = false;
            try
            {
                using (var fs = new FileStream(targetFull, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, false, Encoding.UTF8))
                {
                    foreach (var j in jobs)
                    {
                        if (Cancel) throw new OperationCanceledException();
                        FileStream src;
                        try { src = new FileStream(j.Src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); }
                        catch (Exception ex)
                        {
                            fail++; done += j.Size;
                            L("  ! Atlandı: " + j.Src + " → " + ex.Message);
                            continue;
                        }
                        using (src)
                        {
                            var level = Util.StoreExt.Contains(Path.GetExtension(j.Src)) ? CompressionLevel.NoCompression : CompressionLevel.Fastest;
                            var e = zip.CreateEntry(j.Entry, level);
                            try
                            {
                                var t = File.GetLastWriteTime(j.Src);
                                if (t.Year >= 1980 && t.Year < 2107) e.LastWriteTime = t;
                            }
                            catch { }
                            long startDone = done;
                            using (var es = e.Open()) CopyStream(src, es, j.Src);
                            done = startDone + j.Size;
                            ok++;
                        }
                    }

                    var me = zip.CreateEntry("manifest.xml", CompressionLevel.Optimal);
                    using (var ms = me.Open())
                        new XmlSerializer(typeof(BackupManifest)).Serialize(ms, man);
                }
            }
            catch (OperationCanceledException) { cancelled = true; }
            finally
            {
                if (mailTmp != null) try { File.Delete(mailTmp); } catch { }
            }

            if (cancelled)
            {
                try { File.Delete(targetFull); } catch { }
                L("İptal edildi, yarım yedek silindi.");
                return;
            }
            P("", true);
            L("BİTTİ. " + ok + " dosya yedeklendi" + (fail > 0 ? ", " + fail + " dosya atlandı" : "") + ".");
            L("Yedek: " + targetFull + " (" + Util.FormatSize(new FileInfo(targetFull).Length) + ")");
        }

        bool AddBrowser(List<Job> jobs, UserSel u, string rel, string name, Action<string> err)
        {
            string dir = Path.Combine(u.Profile, rel);
            if (!Directory.Exists(dir)) return false;
            int before = jobs.Count;
            foreach (var f in Util.EnumFiles(dir, BrowserSkip.Skip, err))
            {
                if (f.Name.Equals("lockfile", StringComparison.OrdinalIgnoreCase) || f.Name.Equals("parent.lock", StringComparison.OrdinalIgnoreCase)) continue;
                if (BrowserSkip.SkipFile(f)) continue;
                jobs.Add(new Job { Src = f.FullName, Size = f.Length, Entry = Util.Entry("U", u.Name, name, Util.Rel(dir, f.FullName)) });
            }
            L("  " + u.Name + " " + name + ": " + (jobs.Count - before) + " dosya");
            return jobs.Count > before;
        }

        string RunMailPassView()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mailpv.exe");
            if (!File.Exists(exe)) { L("  ! mailpv.exe bulunamadı, mail hesapları atlandı."); return null; }
            string tmp = Path.Combine(Path.GetTempPath(), "mailpv_" + Util.Stamp() + ".txt");
            try
            {
                var psi = new ProcessStartInfo(exe, "/stext \"" + tmp + "\"") { UseShellExecute = false, CreateNoWindow = true };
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
        public static BackupManifest ReadManifest(string zipPath)
        {
            using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                var e = zip.GetEntry("manifest.xml");
                if (e == null) throw new InvalidDataException("Bu dosya bu programla alınmış bir yedek değil (manifest.xml yok).");
                using (var s = e.Open())
                    return (BackupManifest)new XmlSerializer(typeof(BackupManifest)).Deserialize(s);
            }
        }

        public void Run(RestoreOptions o)
        {
            using (var fs = new FileStream(o.ZipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read, false, Encoding.UTF8))
            {
                var jobs = new List<Job>();
                var renameDirs = new List<string>();
                var all = zip.Entries.Where(e => !e.FullName.EndsWith("/")).ToList();

                foreach (var m in o.Users)
                {
                    string n = m.Src.Name;
                    if (m.Files) AddPrefix(jobs, all, Util.Entry("U", n, "Files") + "/", m.TargetProfile);
                    if (m.Chrome) AddBrowser(jobs, all, renameDirs, n, "Chrome", Path.Combine(m.TargetProfile, Paths.Chrome));
                    if (m.Edge) AddBrowser(jobs, all, renameDirs, n, "Edge", Path.Combine(m.TargetProfile, Paths.Edge));
                    if (m.Firefox) AddBrowser(jobs, all, renameDirs, n, "Firefox", Path.Combine(m.TargetProfile, Paths.Firefox));
                }

                var pstRename = new List<string>();
                foreach (var p in o.Psts)
                {
                    var e = zip.GetEntry(p.Pst.ZipName);
                    if (e == null) { L("  ! Yedekte yok: " + p.Pst.ZipName); continue; }
                    jobs.Add(new Job { ZipEntry = e, Dest = p.Target, Size = e.Length });
                    if (File.Exists(p.Target)) pstRename.Add(p.Target);
                }

                if (!string.IsNullOrEmpty(o.MailDesktop))
                {
                    var e = zip.GetEntry("Mail/MailHesaplari.txt");
                    if (e != null) jobs.Add(new Job { ZipEntry = e, Dest = Path.Combine(o.MailDesktop, "Mail Hesapları.txt"), Size = e.Length });
                }

                // Mevcut tarayıcı profillerini ve PST'leri ".eski" olarak kenara al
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

                total = jobs.Sum(j => j.Size);
                L("Toplam " + jobs.Count + " dosya, " + Util.FormatSize(total) + ". Geri yükleniyor...");
                int ok = 0, fail = 0;
                try
                {
                    foreach (var j in jobs)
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
                            using (var s = j.ZipEntry.Open())
                            using (var d = new FileStream(j.Dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                                CopyStream(s, d, j.Dest);
                            try { File.SetLastWriteTime(j.Dest, j.ZipEntry.LastWriteTime.DateTime); } catch { }
                            ok++;
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { fail++; L("  ! Yazılamadı: " + j.Dest + " → " + ex.Message); }
                        done = startDone + j.Size;
                    }
                }
                catch (OperationCanceledException) { L("İptal edildi. O ana kadar yazılan dosyalar yerinde kaldı."); return; }

                P("", true);
                L("BİTTİ. " + ok + " dosya geri yüklendi" + (fail > 0 ? ", " + fail + " dosya yazılamadı" : "") + ".");
            }
        }

        void AddPrefix(List<Job> jobs, List<ZipArchiveEntry> all, string prefix, string targetRoot)
        {
            string rootFull = Path.GetFullPath(targetRoot).TrimEnd('\\') + "\\";
            int c = 0;
            foreach (var e in all)
            {
                if (!e.FullName.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string rest = e.FullName.Substring(prefix.Length).Replace('/', '\\');
                string dest = Path.GetFullPath(Path.Combine(targetRoot, rest));
                if (!dest.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) continue; // güvenlik
                jobs.Add(new Job { ZipEntry = e, Dest = dest, Size = e.Length });
                c++;
            }
        }

        void AddBrowser(List<Job> jobs, List<ZipArchiveEntry> all, List<string> renameDirs, string user, string name, string targetDir)
        {
            string prefix = Util.Entry("U", user, name) + "/";
            if (!all.Any(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal))) return;
            renameDirs.Add(targetDir);
            AddPrefix(jobs, all, prefix, targetDir);
        }
    }
}

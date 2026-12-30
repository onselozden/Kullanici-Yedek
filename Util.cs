using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KullaniciYedek
{
    static class Util
    {
        static readonly string[] SkipUsers = { "Public", "Default", "Default User", "All Users", "defaultuser0", "WDAGUtilityAccount" };

        // Programın klasörü (NAS'tan çalışırken UNC yol)
        public static string AppDir = AppDomain.CurrentDomain.BaseDirectory;

        static bool? pe;
        public static bool IsPE
        {
            get
            {
                if (pe == null)
                {
                    try { using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\MiniNT")) pe = k != null; }
                    catch { pe = false; }
                }
                return pe.Value;
            }
        }

        // Yedeklenen / geri yüklenen Windows'un sürücüsü ("C:\")
        public static string WinDrive = IlkSurucu();

        static string IlkSurucu()
        {
            try
            {
                if (!IsPE) return Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                var l = FindWindowsDrives();
                if (l.Count > 0) return l[0];
            }
            catch { }
            return @"C:\";
        }

        // PE'de: içinde Windows ve Users olan sürücüler
        public static List<string> FindWindowsDrives()
        {
            var list = new List<string>();
            string own = Path.GetPathRoot(Environment.SystemDirectory);
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    string r = d.RootDirectory.FullName;
                    if (r.Equals(own, StringComparison.OrdinalIgnoreCase) && IsPE) continue;
                    if (Directory.Exists(Path.Combine(r, @"Windows\System32\config")) && Directory.Exists(Path.Combine(r, "Users"))) list.Add(r);
                }
                catch { }
            }
            return list;
        }

        public static string UsersRoot
        {
            get
            {
                if (IsPE) return Path.Combine(WinDrive, "Users");
                string p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string r = Path.GetDirectoryName(p);
                if (string.IsNullOrEmpty(r)) r = Path.Combine(WinDrive, "Users");
                return r;
            }
        }

        static readonly HashSet<string> SistemKlasorleri = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Windows","Program Files","Program Files (x86)","ProgramData","Users","Documents and Settings","$Recycle.Bin",
            "System Volume Information","Recovery","PerfLogs","Config.Msi","$WinREAgent","$Windows.~BT","$Windows.~WS",
            "$SysReset","$GetCurrent","OneDriveTemp","MSOCache","Boot","EFI","ESD","Intel","AMD","NVIDIA","DRIVERS","Windows.old","inetpub"
        };

        // Ana dizindeki (C:\) kullanıcı klasörleri
        public static List<string> GetRootFolders(string drive)
        {
            var list = new List<string>();
            try
            {
                foreach (var d in new DirectoryInfo(drive).GetDirectories())
                {
                    if (IsReparse(d)) continue;
                    if ((d.Attributes & FileAttributes.Hidden) != 0 && (d.Attributes & FileAttributes.System) != 0) continue;
                    if (SistemKlasorleri.Contains(d.Name) || d.Name.StartsWith("$")) continue;
                    list.Add(d.Name);
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

        // Z:\... → \\nas\paylasim\... (yönetici olarak açılınca ağ sürücüsü harfi görünmez)
        public static string ToUnc(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':') return path;
                var sb = new StringBuilder(512);
                int len = sb.Capacity;
                if (WNetGetConnection(path.Substring(0, 2), sb, ref len) == 0)
                    return sb.ToString().TrimEnd('\\') + path.Substring(2);
            }
            catch { }
            return path;
        }

        public static List<string> GetUsers()
        {
            var list = new List<string>();
            try
            {
                foreach (var d in new DirectoryInfo(UsersRoot).GetDirectories())
                {
                    if (IsReparse(d)) continue;
                    if (SkipUsers.Any(s => s.Equals(d.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    if ((d.Attributes & FileAttributes.Hidden) != 0 && (d.Attributes & FileAttributes.System) != 0) continue;
                    list.Add(d.Name);
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        public static string ProfileOf(string user)
        {
            return Path.Combine(UsersRoot, user);
        }

        public static bool IsReparse(FileSystemInfo i)
        {
            return (i.Attributes & FileAttributes.ReparsePoint) != 0;
        }

        // OneDrive "isteğe bağlı" (buluttaki) dosyalar
        public static bool IsCloudOnly(FileInfo f)
        {
            return ((int)f.Attributes & 0x440000) != 0 || (f.Attributes & FileAttributes.Offline) != 0;
        }

        public static string FormatSize(long b)
        {
            if (b >= 1L << 30) return (b / (double)(1L << 30)).ToString("0.00") + " GB";
            if (b >= 1L << 20) return (b / (double)(1L << 20)).ToString("0.0") + " MB";
            if (b >= 1L << 10) return (b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }

        // ---- Reparse noktaları: junction/sembolik bağlantı ile OneDrive bulut dosyalarını ayır ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME c, a, w;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternateFileName;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFile(string name, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr h);

        public static uint ReparseTag(string path)
        {
            try
            {
                WIN32_FIND_DATA d;
                var h = FindFirstFile(path.Length >= 248 && !path.StartsWith(@"\\") ? @"\\?\" + path : path, out d);
                if (h == new IntPtr(-1)) return 0;
                FindClose(h);
                return (d.dwFileAttributes & 0x400) != 0 ? d.dwReserved0 : 0;
            }
            catch { return 0; }
        }

        // IO_REPARSE_TAG_CLOUD_* (OneDrive vb.)
        public static bool IsCloudTag(uint t) { return (t & 0xFFFF0FFF) == 0x9000001A; }

        // Gezilmeyecek klasör: junction / sembolik bağlantı (bulut klasörleri gezilir)
        public static bool IsLinkDir(DirectoryInfo d)
        {
            return IsReparse(d) && !IsCloudTag(ReparseTag(d.FullName));
        }

        // Klasörü özyinelemeli gezer; junction/sembolik bağlantılara girmez, OneDrive klasörlerine girer.
        public static IEnumerable<FileInfo> EnumFiles(string root, Func<DirectoryInfo, bool> skipDir, Action<string> onError)
        {
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                FileSystemInfo[] items;
                try { items = d.GetFileSystemInfos(); }
                catch (Exception ex) { if (onError != null) onError(d.FullName + " → " + ex.Message); continue; }
                foreach (var i in items)
                {
                    var sub = i as DirectoryInfo;
                    if (sub != null)
                    {
                        if (IsLinkDir(sub)) continue;
                        if (skipDir != null && skipDir(sub)) continue;
                        stack.Push(sub);
                    }
                    else
                    {
                        var f = i as FileInfo;
                        if (f != null) yield return f;
                    }
                }
            }
        }

        public class Boyut { public long Toplam, BulutAdet, BulutBoyut; }

        // Klasör boyutu (PST/OST ve isteğe bağlı atlananlar hariç); buluttaki (indirilmemiş) dosyalar ayrıca sayılır
        public static Boyut DirSize(string dir, Func<DirectoryInfo, bool> skipDir, Func<FileInfo, bool> skipFile, Func<bool> cancel)
        {
            var b = new Boyut();
            if (!Directory.Exists(dir)) return b;
            foreach (var f in EnumFiles(dir, skipDir, null))
            {
                if (cancel != null && cancel()) return b;
                string ext = f.Extension;
                if (ext.Equals(".pst", StringComparison.OrdinalIgnoreCase) || ext.Equals(".ost", StringComparison.OrdinalIgnoreCase)) continue;
                if (skipFile != null && skipFile(f)) continue;
                long len = 0;
                try { len = f.Length; } catch { }
                if (IsCloudOnly(f)) { b.BulutAdet++; b.BulutBoyut += len; continue; }
                b.Toplam += len;
            }
            return b;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

        // Dosyayı okumak için aç; PE'de OneDrive dosyaları normal açılmazsa reparse noktasını atlayarak veriyi okur
        public static FileStream OkumaAc(string path)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); }
            catch (Exception)
            {
                FileAttributes a;
                try { a = File.GetAttributes(path); } catch { throw; }
                if ((a & FileAttributes.ReparsePoint) == 0) throw;
                // GENERIC_READ, paylaşım: okuma|yazma|silme, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT|SEQUENTIAL_SCAN
                var h = CreateFile(path.StartsWith(@"\\") ? path : @"\\?\" + path, 0x80000000, 7, IntPtr.Zero, 3, 0x00200000 | 0x08000000, IntPtr.Zero);
                if (h.IsInvalid) throw;
                return new FileStream(h, FileAccess.Read, 1 << 16);
            }
        }

        // OneDrive'a taşınmış bilinen klasörler: yedekte ve geri yüklemede normal adlarıyla
        public static readonly string[][] BilinenKlasorler =
        {
            new[] { "Desktop", "Desktop", "Masaüstü" },
            new[] { "Documents", "Documents", "Belgeler" },
            new[] { "Pictures", "Pictures", "Resimler" },
            new[] { "Music", "Music", "Müzik" },
            new[] { "Videos", "Videos", "Videolar" }
        };

        public static string BilinenKlasor(string ad)
        {
            foreach (var k in BilinenKlasorler)
                for (int i = 1; i < k.Length; i++)
                    if (k[i].Equals(ad, StringComparison.OrdinalIgnoreCase)) return k[0];
            return null;
        }

        public static bool OneDriveAdi(string ad)
        {
            return ad.Equals("OneDrive", StringComparison.OrdinalIgnoreCase) || ad.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase);
        }

        // "OneDrive\Belgeler\x" → "Documents\x" (eski yedeklerden geri yüklerken de)
        public static string OneDriveNormal(string rel)
        {
            var parts = rel.Split('\\');
            if (parts.Length >= 2 && OneDriveAdi(parts[0]))
            {
                string canon = BilinenKlasor(parts[1]);
                if (canon != null) return canon + (parts.Length > 2 ? "\\" + string.Join("\\", parts, 2, parts.Length - 2) : "");
            }
            return rel;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetDiskFreeSpaceEx(string dir, out ulong freeAvail, out ulong total, out ulong totalFree);

        // Hedefteki boş alan (NAS dahil); bilinmiyorsa -1
        public static long BosAlan(string path)
        {
            try
            {
                string p = path;
                while (!string.IsNullOrEmpty(p) && !Directory.Exists(p)) p = Path.GetDirectoryName(p);
                if (string.IsNullOrEmpty(p)) return -1;
                ulong a, b, c;
                if (GetDiskFreeSpaceEx(p.EndsWith("\\") ? p : p + "\\", out a, out b, out c)) return (long)a;
            }
            catch { }
            return -1;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr h, uint acc, out IntPtr tok);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string sys, string name, out long luid);
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct TokPriv { public int Count; public long Luid; public int Attr; }
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr tok, bool disAll, ref TokPriv st, int len, IntPtr prev, IntPtr relen);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool ExitWindowsEx(uint flags, uint reason);

        // Bilgisayarı kapat (komut satırı kullanmadan)
        public static void Kapat()
        {
            try
            {
                if (IsPE)
                {
                    Process.Start(new ProcessStartInfo("wpeutil", "shutdown") { UseShellExecute = false, CreateNoWindow = true });
                    return;
                }
                IntPtr tok;
                OpenProcessToken(Process.GetCurrentProcess().Handle, 0x28, out tok);
                var tp = new TokPriv { Count = 1, Attr = 2 };
                LookupPrivilegeValue(null, "SeShutdownPrivilege", out tp.Luid);
                AdjustTokenPrivileges(tok, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                ExitWindowsEx(0x8 | 0x4, 0x80000000);
            }
            catch { }
        }

        public static string DosyaAdi(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Trim().TrimEnd('.', ' ').Replace(' ', '_');
        }

        public static string SureYaz(double sn)
        {
            if (double.IsNaN(sn) || double.IsInfinity(sn) || sn < 0) return "—";
            var t = TimeSpan.FromSeconds(sn);
            if (t.TotalHours >= 1) return (int)t.TotalHours + " sa " + t.Minutes + " dk";
            if (t.TotalMinutes >= 1) return t.Minutes + " dk " + t.Seconds + " sn";
            return t.Seconds + " sn";
        }

        public static string Rel(string root, string full)
        {
            string r = root.TrimEnd('\\') + "\\";
            if (full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return full.Substring(r.Length);
            return Path.GetFileName(full);
        }

        public static string Entry(params string[] parts)
        {
            return string.Join("/", parts.Where(p => !string.IsNullOrEmpty(p))).Replace('\\', '/');
        }

        public static string Stamp()
        {
            return DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }

        static readonly Dictionary<string, string> AppNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "outlook", "Outlook" }, { "chrome", "Chrome" }, { "msedge", "Edge" }, { "firefox", "Firefox" }, { "Microsoft.Notes", "Yapışkan Notlar" }
        };

        // true: devam, false: iptal
        public static bool AskCloseApps(IWin32Window owner, IEnumerable<string> procNames)
        {
            var running = new List<Process>();
            foreach (var n in procNames.Distinct())
                running.AddRange(Process.GetProcessesByName(n));
            if (running.Count == 0) return true;

            var names = running.Select(p => AppNames.ContainsKey(p.ProcessName) ? AppNames[p.ProcessName] : p.ProcessName).Distinct();
            var r = MessageBox.Show(owner,
                "Şu programlar açık: " + string.Join(", ", names) + "\n\nKapatılsın mı?\n\nEvet: kapat ve devam et\nHayır: açık kalsın (kullanımdaki dosyalar atlanır)\nİptal: vazgeç",
                "Açık programlar", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes)
            {
                foreach (var p in running) { try { p.CloseMainWindow(); } catch { } }
                foreach (var p in running)
                {
                    try { if (!p.WaitForExit(4000)) p.Kill(); } catch { }
                }
                System.Threading.Thread.Sleep(1000);
            }
            return true;
        }

        public static readonly HashSet<string> StoreExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg",".jpeg",".png",".gif",".webp",".heic",".mp4",".mkv",".avi",".mov",".wmv",".m4v",".mp3",".m4a",".aac",".flac",".ogg",
            ".zip",".rar",".7z",".gz",".cab",".iso",".docx",".xlsx",".pptx",".pdf",".msi",".exe"
        };
    }
}

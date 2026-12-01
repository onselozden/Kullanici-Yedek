using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KullaniciYedek
{
    static class Util
    {
        static readonly string[] SkipUsers = { "Public", "Default", "Default User", "All Users", "defaultuser0", "WDAGUtilityAccount" };

        public static string UsersRoot
        {
            get
            {
                string p = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string r = Path.GetDirectoryName(p);
                return string.IsNullOrEmpty(r) ? @"C:\Users" : r;
            }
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

        // Klasörü özyinelemeli gezer; junction/sembolik bağlantılara girmez.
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
                        if (IsReparse(sub)) continue;
                        if (skipDir != null && skipDir(sub)) continue;
                        stack.Push(sub);
                    }
                    else
                    {
                        var f = i as FileInfo;
                        if (f != null && !IsReparse(f)) yield return f;
                    }
                }
            }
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
            { "outlook", "Outlook" }, { "chrome", "Chrome" }, { "msedge", "Edge" }, { "firefox", "Firefox" }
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

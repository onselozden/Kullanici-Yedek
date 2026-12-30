using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace KullaniciYedek
{
    // Bir sürücü harfinin bulunduğu fiziksel disk ve durumu
    class SurucuBilgi
    {
        public string Harf;                 // "C:\"
        public string Etiket = "";
        public bool Ag, Kilitli, BitLocker, BitLockerOkundu, Usb;
        public List<int> Diskler = new List<int>();
        public string Model = "";
        public string Stil = "";            // GPT / MBR
        public long Bos = -1, Toplam = -1;
    }

    static class Disk
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inLen, byte[] outBuf, int outLen, out int ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFilePointerEx(SafeFileHandle h, long uzaklik, out long yeni, int nereden);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle h, byte[] buf, int boy, out int okunan, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFirmwareType(out int tip);

        const uint OKU = 0x80000000;

        static SafeFileHandle Ac(string yol, uint erisim) { return CreateFile(yol, erisim, 7, IntPtr.Zero, 3, 0, IntPtr.Zero); }

        // Çalışan sistemin açılış türü: "EFI", "Legacy" ya da "" (bilinmiyor)
        public static string Acilis()
        {
            try { int t; if (GetFirmwareType(out t)) return t == 2 ? "EFI" : t == 1 ? "Legacy" : ""; } catch { }
            return "";
        }

        public static List<SurucuBilgi> Liste()
        {
            var l = new List<SurucuBilgi>();
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable && d.DriveType != DriveType.Network) continue;
                var s = new SurucuBilgi { Harf = d.Name, Ag = d.DriveType == DriveType.Network };
                try { if (d.IsReady) { s.Etiket = d.VolumeLabel; s.Toplam = d.TotalSize; s.Bos = d.AvailableFreeSpace; } } catch { }
                if (!s.Ag) try { Doldur(s); } catch { }
                if (s.Toplam < 0 && !s.BitLocker) continue; // boş kart okuyucu vb.
                s.Kilitli = s.Toplam < 0 && s.BitLocker;
                l.Add(s);
            }
            return l;
        }

        static void Doldur(SurucuBilgi s)
        {
            var b = new byte[1024]; int n;
            long bas = -1; int ilk = -1;
            using (var h = Ac(@"\\.\" + s.Harf.TrimEnd('\\'), 0))
            {
                // IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS
                if (h.IsInvalid || !DeviceIoControl(h, 0x560000, null, 0, b, b.Length, out n, IntPtr.Zero)) return;
                int adet = BitConverter.ToInt32(b, 0);
                for (int i = 0; i < adet && 8 + (i + 1) * 24 <= b.Length; i++)
                {
                    int no = BitConverter.ToInt32(b, 8 + i * 24);
                    if (!s.Diskler.Contains(no)) s.Diskler.Add(no);
                    if (i == 0) { ilk = no; bas = BitConverter.ToInt64(b, 16); }
                }
            }
            if (ilk < 0) return;
            using (var h = Ac(@"\\.\PhysicalDrive" + ilk, OKU))
            {
                if (h.IsInvalid) return;
                var y = new byte[65536];
                if (DeviceIoControl(h, 0x70050, null, 0, y, y.Length, out n, IntPtr.Zero)) // IOCTL_DISK_GET_DRIVE_LAYOUT_EX
                { int st = BitConverter.ToInt32(y, 0); s.Stil = st == 1 ? "GPT" : st == 0 ? "MBR" : ""; }
                var q = new byte[12]; // StorageDeviceProperty, standart sorgu
                if (DeviceIoControl(h, 0x2D1400, q, q.Length, y, y.Length, out n, IntPtr.Zero) && n >= 36)
                {
                    s.Usb = BitConverter.ToInt32(y, 28) == 7;
                    s.Model = (Metin(y, BitConverter.ToInt32(y, 12), n) + " " + Metin(y, BitConverter.ToInt32(y, 16), n)).Trim();
                }
                // Şifreli bölümün ham ilk sektörü "-FVE-FS-" imzası taşır (kilitli, açık ya da askıda olsa da)
                long yeni; var sek = new byte[4096];
                if (SetFilePointerEx(h, bas, out yeni, 0) && ReadFile(h, sek, sek.Length, out n, IntPtr.Zero) && n >= 512)
                { s.BitLocker = BitLockerImzasi(sek); s.BitLockerOkundu = true; }
            }
        }

        public static bool BitLockerImzasi(byte[] sektor) { return Encoding.ASCII.GetString(sektor, 3, 8) == "-FVE-FS-"; }

        static string Metin(byte[] b, int i, int son)
        {
            if (i <= 0 || i >= son) return "";
            int j = i; while (j < son && b[j] != 0) j++;
            return Encoding.ASCII.GetString(b, i, j - i).Trim();
        }

        public static SurucuBilgi Bul(List<SurucuBilgi> l, string yol)
        {
            if (l == null || string.IsNullOrEmpty(yol) || yol.StartsWith(@"\\") || yol.Length < 2 || yol[1] != ':') return null;
            return l.FirstOrDefault(s => s.Harf.StartsWith(yol.Substring(0, 2), StringComparison.OrdinalIgnoreCase));
        }

        public static bool AyniDisk(SurucuBilgi a, SurucuBilgi b)
        {
            if (a == null || b == null) return false;
            return a.Harf == b.Harf || a.Diskler.Any(x => b.Diskler.Contains(x));
        }

        // "EFI (UEFI), GPT" gibi. PE'de çalışan sistem PE olduğu için kurulu Windows'un türü disk düzeninden bulunur.
        public static string AcilisYazi(SurucuBilgi win)
        {
            string stil = win == null ? "" : win.Stil;
            string a = Util.IsPE ? (stil == "GPT" ? "EFI" : stil == "MBR" ? "Legacy" : "") : Acilis();
            string s = a == "EFI" ? "EFI (UEFI)" : a == "Legacy" ? "Legacy (BIOS)" : "bilinmiyor";
            return s + (stil != "" ? ", " + stil : "");
        }
    }

    public class AgSurucu
    {
        public string Kullanici, Harf, Yol, AgKullanici;
    }

    class DomainBilgi
    {
        public string Dns = "", Pc = "", Netbios = "", Dc = "", Son = "";
        public bool Uye;
        public Dictionary<string, string> Hesap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, DateTime> Giris = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    }

    // Yazıcılar, Wi-Fi, ağ sürücüleri ve lisans anahtarları
    static class Sistem
    {
        public static string PrintBrm { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\spool\tools\PrintBrm.exe"); } }
        public static bool YaziciYedeklenir { get { return !Util.IsPE && File.Exists(PrintBrm); } }

        public static int Calistir(string exe, string arg, int saniye, Func<bool> iptal, out string cikti)
        {
            var sb = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = new ProcessStartInfo(exe, arg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                DataReceivedEventHandler al = (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.OutputDataReceived += al; p.ErrorDataReceived += al;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                var sw = Stopwatch.StartNew();
                while (!p.WaitForExit(300))
                    if (sw.Elapsed.TotalSeconds > saniye || (iptal != null && iptal()))
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) cikti = sb.ToString() + "(zaman aşımı veya iptal)";
                        return -1;
                    }
                p.WaitForExit();
                lock (sb) cikti = sb.ToString().Trim();
                return p.ExitCode;
            }
        }

        static string Sys(string ad) { return Path.Combine(Environment.SystemDirectory, ad); }

        // ---------------- kayıt defteri dalı açma ----------------
        // Dosyadaki dalı geçici olarak HKEY_USERS altına yükler. kopya=true: aslına dokunmaz, kopyasını açar.
        static readonly object hiveKilit = new object();
        static bool Hive(string dosya, bool kopya, Action<RegistryKey> isi) { lock (hiveKilit) return HiveAc(dosya, kopya, isi); }

        static bool HiveAc(string dosya, bool kopya, Action<RegistryKey> isi)
        {
            string tmp = null, ad = "KY_" + Guid.NewGuid().ToString("N").Substring(0, 8), o;
            try
            {
                if (!File.Exists(dosya)) return false;
                if (kopya)
                {
                    tmp = Path.Combine(Path.GetTempPath(), ad); Directory.CreateDirectory(tmp);
                    string y = Path.Combine(tmp, "h.dat");
                    File.Copy(dosya, y);
                    foreach (var ek in new[] { ".LOG1", ".LOG2" }) if (File.Exists(dosya + ek)) File.Copy(dosya + ek, y + ek);
                    foreach (var f in Directory.GetFiles(tmp)) File.SetAttributes(f, FileAttributes.Normal);
                    dosya = y;
                }
                if (Calistir(Sys("reg.exe"), "load \"HKU\\" + ad + "\" \"" + dosya + "\"", 60, null, out o) != 0) return false;
                try { using (var k = Registry.Users.OpenSubKey(ad, !kopya)) { if (k == null) return false; isi(k); } }
                finally
                {
                    for (int i = 0; i < 8; i++)
                    {
                        GC.Collect(); GC.WaitForPendingFinalizers();
                        if (Calistir(Sys("reg.exe"), "unload \"HKU\\" + ad + "\"", 60, null, out o) == 0) break;
                        System.Threading.Thread.Sleep(300);
                    }
                }
                return true;
            }
            catch { return false; }
            finally { if (tmp != null) try { Directory.Delete(tmp, true); } catch { } }
        }

        static RegistryKey Lm64() { return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64); }

        // Kullanıcının kayıt defteri: oturumu açıksa canlı, değilse NTUSER.DAT
        static bool KullaniciDali(string profil, bool yaz, Action<RegistryKey> isi)
        {
            if (!Util.IsPE)
                using (var lm = Lm64())
                using (var pl = lm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    if (pl != null)
                        foreach (var sid in pl.GetSubKeyNames())
                            using (var k = pl.OpenSubKey(sid))
                            {
                                string y = Environment.ExpandEnvironmentVariables(k.GetValue("ProfileImagePath") as string ?? "");
                                if (!y.TrimEnd('\\').Equals(profil.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                                using (var u = Registry.Users.OpenSubKey(sid, yaz)) if (u != null) { isi(u); return true; }
                            }
            return Hive(Path.Combine(profil, "NTUSER.DAT"), !yaz && !Util.IsPE, isi);
        }

        // ---------------- ağ sürücüleri ----------------
        public static List<AgSurucu> AgSuruculeri(IEnumerable<UserSel> kullanicilar, Action<string> log)
        {
            var l = new List<AgSurucu>();
            foreach (var u in kullanicilar)
            {
                bool ok = KullaniciDali(u.Profile, false, k =>
                {
                    using (var n = k.OpenSubKey("Network"))
                        if (n != null)
                            foreach (var h in n.GetSubKeyNames())
                                using (var s = n.OpenSubKey(h))
                                {
                                    string yol = s.GetValue("RemotePath") as string;
                                    if (!string.IsNullOrEmpty(yol)) l.Add(new AgSurucu { Kullanici = u.Name, Harf = h.ToUpperInvariant() + ":", Yol = yol, AgKullanici = s.GetValue("UserName") as string ?? "" });
                                }
                });
                if (!ok) log("  ! " + u.Name + ": ağ sürücüleri okunamadı.");
            }
            return l;
        }

        public static void AgSurucuYaz(string profil, List<AgSurucu> l, Action<string> log)
        {
            bool ok = KullaniciDali(profil, true, k =>
            {
                foreach (var a in l)
                {
                    string h = a.Harf.TrimEnd(':');
                    using (var var_ = k.OpenSubKey("Network\\" + h))
                        if (var_ != null) { log("  " + a.Harf + " zaten tanımlı, dokunulmadı (" + var_.GetValue("RemotePath") + ")"); continue; }
                    using (var s = k.CreateSubKey("Network\\" + h))
                    {
                        s.SetValue("RemotePath", a.Yol);
                        if (string.IsNullOrEmpty(a.AgKullanici)) s.SetValue("UserName", 0, RegistryValueKind.DWord); else s.SetValue("UserName", a.AgKullanici);
                        s.SetValue("ProviderName", "Microsoft Windows Network");
                        s.SetValue("ProviderType", 0x20000, RegistryValueKind.DWord);
                        s.SetValue("ConnectionType", 1, RegistryValueKind.DWord);
                        s.SetValue("ConnectFlags", 0, RegistryValueKind.DWord);
                        s.SetValue("DeferFlags", 4, RegistryValueKind.DWord);
                    }
                    log("  Ağ sürücüsü eklendi: " + a.Harf + "  " + a.Yol);
                }
            });
            if (!ok) log("  ! Ağ sürücüleri yazılamadı: " + profil);
        }

        // ---------------- Wi-Fi ----------------
        public static int WifiAl(string klasor, Action<string> log)
        {
            if (Util.IsPE) return 0;
            string o;
            try { Calistir(Sys("netsh.exe"), "wlan export profile key=clear folder=\"" + klasor + "\"", 60, null, out o); }
            catch (Exception ex) { log("  ! Wi-Fi alınamadı: " + ex.Message); }
            return Directory.GetFiles(klasor, "*.xml").Length;
        }

        public static void WifiYukle(string xml, Action<string> log)
        {
            string o;
            int k = Calistir(Sys("netsh.exe"), "wlan add profile filename=\"" + xml + "\" user=all", 30, null, out o);
            string ad; string sifre; WifiOku(xml, out ad, out sifre);
            log(k == 0 ? "  Wi-Fi eklendi: " + ad : "  ! Wi-Fi eklenemedi: " + ad + " → " + o);
        }

        public static void WifiOku(string xml, out string ad, out string sifre)
        {
            ad = Path.GetFileNameWithoutExtension(xml); sifre = "";
            try
            {
                var d = new System.Xml.XmlDocument(); d.Load(xml);
                var n = d.GetElementsByTagName("name"); if (n.Count > 0) ad = n[0].InnerText;
                var s = d.GetElementsByTagName("keyMaterial"); if (s.Count > 0) sifre = s[0].InnerText;
            }
            catch { }
        }

        // ---------------- yazıcılar ----------------
        public static bool YaziciAl(string dosya, Func<bool> iptal, Action<string> log)
        {
            string o;
            int k = Calistir(PrintBrm, "-B -F \"" + dosya + "\"", 900, iptal, out o);
            if (File.Exists(dosya) && new FileInfo(dosya).Length > 0 && k == 0) { log("  Yazıcılar sürücüleriyle yedeklendi."); return true; }
            log("  ! Yazıcı yedeği alınamadı (kod " + k + "): " + PrintBrmHata(o));
            return false;
        }

        public static void YaziciYukle(string dosya, Func<bool> iptal, Action<string> log)
        {
            string o;
            int k = Calistir(PrintBrm, "-R -F \"" + dosya + "\" -O FORCE", 900, iptal, out o);
            log(k == 0 ? "  Yazıcılar geri yüklendi." : "  ! Yazıcılar tam geri yüklenemedi (kod " + k + "): " + PrintBrmHata(o));
        }

        // PrintBrm ekrana "olay günlüğüne bak" yazar; asıl nedeni olay günlüğünden alır
        static string PrintBrmHata(string o)
        {
            var l = o.Split('\n').Select(x => x.Trim()).Where(x => Regex.IsMatch(x, "0x[0-9a-f]{8}|error|hata", RegexOptions.IgnoreCase) && x.IndexOf("eventlog", StringComparison.OrdinalIgnoreCase) < 0).ToList();
            try
            {
                string g;
                if (Calistir(Sys("wevtutil.exe"), "qe Microsoft-Windows-PrintBRM/Admin /c:3 /rd:true /f:RenderedXml /q:\"*[System[(Level=1 or Level=2 or Level=3) and TimeCreated[timediff(@SystemTime) <= 900000]]]\"", 20, null, out g) == 0)
                    foreach (Match m in Regex.Matches(g, "<Message>(.*?)</Message>", RegexOptions.Singleline)) l.Add(System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Replace("\r", " ").Replace("\n", " ").Trim());
            }
            catch { }
            return l.Count == 0 ? SonSatir(o) : string.Join(" | ", l.Distinct());
        }

        static string SonSatir(string s) { return s.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.Length > 0) ?? "çıktı yok"; }

        static void YaziciListe(RegistryKey kontrol, StringBuilder sb)
        {
            using (var p = kontrol.OpenSubKey(@"Print\Printers"))
            {
                if (p == null) return;
                foreach (var ad in p.GetSubKeyNames())
                    using (var k = p.OpenSubKey(ad))
                    {
                        string port = k.GetValue("Port") as string ?? "", ip = "";
                        using (var t = kontrol.OpenSubKey(@"Print\Monitors\Standard TCP/IP Port\Ports\" + port))
                            if (t != null && port != "") { ip = t.GetValue("HostName") as string; if (string.IsNullOrEmpty(ip)) ip = t.GetValue("IPAddress") as string ?? ""; }
                        sb.AppendLine("  " + ad);
                        sb.AppendLine("      Sürücü: " + (k.GetValue("Printer Driver") as string) + "   Port: " + port + (ip != "" ? "   IP: " + ip : ""));
                    }
            }
        }

        // ---------------- domain ----------------
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetGetJoinInformation(string sunucu, out IntPtr ad, out int tip);
        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr p);

        public static DomainBilgi DomainOku()
        {
            string dns = "", pc = "", netbios = "", dc = "", son = ""; bool uye = false;
            var hesap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // profil klasörü -> hesap
            var giris = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            Action<RegistryKey> sis = k =>
            {
                using (var t = k.OpenSubKey(@"Services\Tcpip\Parameters")) if (t != null) { dns = Deger(t, "Domain"); if (dns == "") dns = Deger(t, "NV Domain"); pc = Deger(t, "NV Hostname"); }
                if (pc == "") using (var c = k.OpenSubKey(@"Control\ComputerName\ComputerName")) if (c != null) pc = Deger(c, "ComputerName");
            };
            Action<RegistryKey> yaz = k =>
            {
                using (var h = k.OpenSubKey(@"Microsoft\Windows\CurrentVersion\Group Policy\History")) if (h != null) dc = Deger(h, "DCName").TrimStart('\\');
                using (var h = k.OpenSubKey(@"Microsoft\Windows\CurrentVersion\Authentication\LogonUI")) if (h != null) son = Deger(h, "LastLoggedOnSAMUser");
                using (var pl = k.OpenSubKey(@"Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    if (pl != null)
                        foreach (var sid in pl.GetSubKeyNames().Where(x => x.StartsWith("S-1-5-21-") || x.StartsWith("S-1-12-1-")))
                            using (var p = pl.OpenSubKey(sid))
                            {
                                string yol = (p.GetValue("ProfileImagePath") as string ?? "").TrimEnd('\\'), ad = "";
                                if (yol == "" || sid.EndsWith(".bak")) continue;
                                if (!Util.IsPE) try { ad = ((System.Security.Principal.NTAccount)new System.Security.Principal.SecurityIdentifier(sid).Translate(typeof(System.Security.Principal.NTAccount))).Value; } catch { }
                                // DC'ye ulaşılamıyorsa ya da PE'deysek kayıtlı kimlik bilgisinden
                                if (ad == "") using (var c = k.OpenSubKey(@"Microsoft\IdentityStore\Cache\" + sid + @"\IdentityCache\" + sid)) if (c != null) ad = Deger(c, "SAMName") != "" ? Deger(c, "SAMName") : Deger(c, "UserName");
                                hesap[Path.GetFileName(yol)] = ad;
                                var z = new[] { Zaman(p, "LocalProfileLoadTime"), Zaman(p, "LocalProfileUnloadTime") }.Max();
                                if (z > DateTime.MinValue) giris[Path.GetFileName(yol)] = z;
                            }
            };
            if (Util.IsPE)
            {
                Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SYSTEM"), false, k =>
                {
                    int no = 1; using (var s = k.OpenSubKey("Select")) if (s != null && s.GetValue("Current") is int) no = (int)s.GetValue("Current");
                    using (var c = k.OpenSubKey("ControlSet" + no.ToString("000"))) if (c != null) sis(c);
                });
                Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SOFTWARE"), false, yaz);
                uye = dns != "";
            }
            else
            {
                using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet")) if (c != null) sis(c);
                using (var lm = Lm64()) using (var s = lm.OpenSubKey("SOFTWARE")) if (s != null) yaz(s);
                IntPtr p; int tip;
                if (NetGetJoinInformation(null, out p, out tip) == 0) { netbios = Marshal.PtrToStringUni(p) ?? ""; NetApiBufferFree(p); uye = tip == 3; }
            }
            return new DomainBilgi { Dns = dns, Pc = pc, Netbios = netbios, Dc = dc, Son = son, Uye = uye, Hesap = hesap, Giris = giris };
        }

        static DateTime Zaman(RegistryKey k, string ad)
        {
            object h = k.GetValue(ad + "High"), a = k.GetValue(ad + "Low");
            if (!(h is int) || !(a is int)) return DateTime.MinValue;
            long t = ((long)(uint)(int)h << 32) | (uint)(int)a;
            try { return t > 0 ? DateTime.FromFileTime(t) : DateTime.MinValue; } catch { return DateTime.MinValue; }
        }

        static void DomainYaz(List<UserSel> kullanicilar, StringBuilder sb)
        {
            var d = DomainOku();
            string dns = d.Dns, pc = d.Pc, netbios = d.Netbios, dc = d.Dc, son = d.Son; bool uye = d.Uye; var hesap = d.Hesap;
            sb.AppendLine("BİLGİSAYAR VE DOMAIN");
            sb.AppendLine("  Bilgisayar adı: " + pc);
            if (uye)
            {
                sb.AppendLine("  Domain        : " + (dns != "" ? dns : netbios) + (dns != "" && netbios != "" ? "   (kısa adı: " + netbios + ")" : ""));
                if (dc != "") sb.AppendLine("  DC            : " + dc);
            }
            else sb.AppendLine("  Domain        : yok" + (netbios != "" ? "   (çalışma grubu: " + netbios + ")" : ""));
            if (son != "") sb.AppendLine("  Son giriş     : " + son);
            sb.AppendLine("  Kullanıcılar (profil klasörü → hesap):");
            foreach (var u in kullanicilar)
            {
                string a; hesap.TryGetValue(Path.GetFileName(u.Profile.TrimEnd('\\')), out a);
                sb.AppendLine("      " + u.Name + "  →  " + (string.IsNullOrEmpty(a) ? "hesap adı okunamadı" : a + HesapTuru(a, pc)));
            }
        }

        public static string HesapTuru(string hesap, string pc)
        {
            int i = hesap.IndexOf('\\');
            if (i <= 0) return "";
            string d = hesap.Substring(0, i);
            if (d == "." || d.Equals(pc, StringComparison.OrdinalIgnoreCase) || d.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return "   (lokal)";
            if (d.Equals("AzureAD", StringComparison.OrdinalIgnoreCase)) return "   (iş/okul hesabı)";
            if (d.Equals("MicrosoftAccount", StringComparison.OrdinalIgnoreCase)) return "   (Microsoft hesabı)";
            return "   (domain)";
        }

        // ---------------- masaüstü simge düzeni ----------------
        const string DUZEN = @"Software\Microsoft\Windows\Shell\Bags\1\Desktop";

        // Değerleri "ad|tür|base64" satırları olarak verir; düzen yoksa null
        public static string DuzenOku(string profil)
        {
            var sb = new StringBuilder(); bool var_ = false;
            KullaniciDali(profil, false, k =>
            {
                using (var d = k.OpenSubKey(DUZEN))
                {
                    if (d == null) return;
                    foreach (var ad in d.GetValueNames())
                    {
                        object v = d.GetValue(ad); byte[] b = v as byte[]; string t = "B";
                        if (v is int) { t = "D"; b = BitConverter.GetBytes((int)v); }
                        else if (v is long) { t = "Q"; b = BitConverter.GetBytes((long)v); }
                        if (b == null || ad.IndexOf('|') >= 0) continue;
                        if (ad.Equals("IconLayouts", StringComparison.OrdinalIgnoreCase)) var_ = true;
                        sb.Append(ad + "|" + t + "|" + Convert.ToBase64String(b) + "\r\n");
                    }
                }
            });
            return var_ ? sb.ToString() : null;
        }

        public static void DuzenYaz(string profil, string metin, Action<string> log)
        {
            bool ok = KullaniciDali(profil, true, k =>
            {
                using (var d = k.CreateSubKey(DUZEN))
                    foreach (var s in metin.Split('\n'))
                    {
                        var a = s.Trim().Split('|'); if (a.Length != 3) continue;
                        var b = Convert.FromBase64String(a[2]);
                        if (a[1] == "D") d.SetValue(a[0], BitConverter.ToInt32(b, 0), RegistryValueKind.DWord);
                        else if (a[1] == "Q") d.SetValue(a[0], BitConverter.ToInt64(b, 0), RegistryValueKind.QWord);
                        else d.SetValue(a[0], b, RegistryValueKind.Binary);
                    }
            });
            if (!ok) { log("  ! Masaüstü düzeni yazılamadı: " + profil); return; }
            log("  Masaüstü simge düzeni yazıldı: " + profil);
            // Gezgin normal kapanırsa eski düzeni geri yazar; sonlandırılınca Windows yeni düzenle kendisi açar
            if (!Util.IsPE && profil.TrimEnd('\\').Equals((Environment.GetEnvironmentVariable("USERPROFILE") ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                int oturum = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer")) try { if (p.SessionId == oturum) p.Kill(); } catch { }
                System.Threading.Thread.Sleep(4000);
                if (!Process.GetProcessesByName("explorer").Any(p => p.SessionId == oturum))
                    try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false }); } catch { }
            }
        }

        // ---------------- IP / DNS ----------------
        static string Deger(RegistryKey k, string ad)
        {
            object v = k.GetValue(ad); var d = v as string[];
            return (d != null ? string.Join(", ", d.Where(x => !string.IsNullOrEmpty(x))) : v as string ?? "").Trim();
        }

        static void IpListe(RegistryKey ccs, StringBuilder sb)
        {
            using (var i = ccs.OpenSubKey(@"Services\Tcpip\Parameters\Interfaces"))
            {
                if (i == null) return;
                foreach (var g in i.GetSubKeyNames())
                    using (var k = i.OpenSubKey(g))
                    {
                        bool sabit = k.GetValue("EnableDHCP") is int && (int)k.GetValue("EnableDHCP") == 0;
                        string ip = Deger(k, "IPAddress"), dns = Deger(k, "NameServer");
                        if (ip == "0.0.0.0") ip = "";
                        if (!(sabit && ip != "") && dns == "") continue;
                        string ad = null;
                        using (var n = ccs.OpenSubKey(@"Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\" + g + @"\Connection")) if (n != null) ad = n.GetValue("Name") as string;
                        if (ad == null) continue; // artık olmayan kart
                        sb.AppendLine("  " + ad);
                        if (sabit && ip != "") sb.AppendLine("      IP: " + ip + "   Maske: " + Deger(k, "SubnetMask") + "   Ağ geçidi: " + Deger(k, "DefaultGateway"));
                        else sb.AppendLine("      IP: otomatik");
                        sb.AppendLine("      DNS: " + (dns == "" ? "yok" : dns));
                    }
            }
        }

        // ---------------- kurulu programlar ----------------
        static void ProgramOku(RegistryKey kok, string yol, SortedDictionary<string, string> l)
        {
            using (var u = kok.OpenSubKey(yol))
            {
                if (u == null) return;
                foreach (var a in u.GetSubKeyNames())
                    using (var k = u.OpenSubKey(a))
                    {
                        string ad = (k.GetValue("DisplayName") as string ?? "").Trim();
                        if (ad == "" || (k.GetValue("SystemComponent") is int && (int)k.GetValue("SystemComponent") == 1) || k.GetValue("ParentKeyName") != null) continue;
                        l[ad] = (k.GetValue("DisplayVersion") as string ?? "").Trim() + "|" + (k.GetValue("Publisher") as string ?? "").Trim();
                    }
            }
        }

        public static SortedDictionary<string, string> ProgramListe(IEnumerable<UserSel> kullanicilar)
        {
            const string U = @"Microsoft\Windows\CurrentVersion\Uninstall";
            var l = new SortedDictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
            Action<RegistryKey> oku = k => { ProgramOku(k, U, l); ProgramOku(k, @"WOW6432Node\" + U, l); };
            if (Util.IsPE) Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SOFTWARE"), false, oku);
            else using (var lm = Lm64()) using (var s = lm.OpenSubKey("SOFTWARE")) oku(s);
            foreach (var u in kullanicilar) KullaniciDali(u.Profile, false, k => ProgramOku(k, @"Software\" + U, l));
            return l;
        }

        public static string Programlar(IEnumerable<UserSel> kullanicilar)
        {
            var l = ProgramListe(kullanicilar);
            var sb = new StringBuilder("KURULU PROGRAMLAR (" + l.Count + ")\r\n\r\n");
            foreach (var p in l) { var d = p.Value.Split(new[] { '|' }, 2); sb.AppendLine(p.Key + (d[0] != "" ? "   " + d[0] : "") + (d[1] != "" ? "   [" + d[1] + "]" : "")); }
            return sb.ToString();
        }

        // ---------------- anahtarlar ----------------
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern int GetSystemFirmwareTable(uint saglayici, uint tablo, byte[] buf, int boy);

        // Anakarttaki (BIOS) Windows anahtarı
        public static string BiosAnahtar()
        {
            try
            {
                var b = new byte[4096];
                int n = GetSystemFirmwareTable(0x41435049, 0x4D44534D, b, b.Length); // 'ACPI', "MSDM"
                return n > 0 && n <= b.Length ? AnahtarBul(Encoding.ASCII.GetString(b, 0, n)) : "";
            }
            catch { return ""; }
        }

        public static string AnahtarBul(string s) { return Regex.Match(s, "[A-Z0-9]{5}(-[A-Z0-9]{5}){4}").Value; }

        // Kayıt defterindeki DigitalProductId'den kurulu anahtar
        public static string AnahtarCoz(byte[] id)
        {
            if (id == null || id.Length < 67) return "";
            const string H = "BCDFGHJKMPQRTVWXY2346789";
            var b = (byte[])id.Clone();
            if (b.Skip(52).Take(15).All(x => x == 0)) return "";
            int yeni = (b[66] / 6) & 1, son = 0;
            b[66] = (byte)((b[66] & 0xF7) | ((yeni & 2) * 4));
            string s = "";
            for (int i = 24; i >= 0; i--)
            {
                int c = 0;
                for (int j = 14; j >= 0; j--) { c = c * 256 + b[j + 52]; b[j + 52] = (byte)(c / 24); c %= 24; }
                s = H[c] + s; son = c;
            }
            if (yeni == 1) s = s.Substring(1, son) + "N" + s.Substring(son + 1);
            return string.Join("-", Enumerable.Range(0, 5).Select(i => s.Substring(i * 5, 5)));
        }

        static string AnahtarNotu(string a)
        {
            if (a.EndsWith("3V66T") || a.EndsWith("8HVX7")) return "   (genel anahtar: lisans dijital, donanıma ya da Microsoft hesabına bağlı)";
            return "";
        }

        // Windows 11'de kayıt defteri hâlâ "Windows 10" yazar; yapı numarasından düzeltilir
        public static string WindowsAd(string urun, string yapi)
        {
            int n; int.TryParse(yapi, out n);
            return n >= 22000 && urun.StartsWith("Windows 10") ? "Windows 11" + urun.Substring(10) : urun;
        }

        static void WindowsDali(Action<RegistryKey> isi)
        {
            const string Y = @"Microsoft\Windows NT\CurrentVersion";
            if (Util.IsPE) Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SOFTWARE"), false, k => { using (var cv = k.OpenSubKey(Y)) if (cv != null) isi(cv); });
            else using (var lm = Lm64()) using (var cv = lm.OpenSubKey(@"SOFTWARE\" + Y)) if (cv != null) isi(cv);
        }

        public static string WindowsSurum()
        {
            string s = "okunamadı";
            WindowsDali(k =>
            {
                string yapi = Deger(k, "CurrentBuild"), surum = Deger(k, "DisplayVersion");
                s = WindowsAd(Deger(k, "ProductName"), yapi).Replace("Windows ", "") + (surum != "" ? "  " + surum : "") + (yapi != "" ? "  (" + yapi + ")" : "");
                object t = k.GetValue("InstallDate");
                if (t is int && (int)t > 0) s += "  kurulum " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds((int)t).ToLocalTime().ToString("dd.MM.yyyy");
            });
            return s;
        }

        // "O365ProPlusRetail,ProjectProRetail" gibi ürün kodlarını okunur ada çevirir
        public static string OfficeKod(string kodlar)
        {
            var l = new List<string>();
            foreach (var k0 in kodlar.Split(','))
            {
                string k = k0.Trim(); if (k == "") continue;
                if (Regex.IsMatch(k, "^(OneNote|Teams|SkypeforBusiness.*Entry|AccessRuntime)", RegexOptions.IgnoreCase)) continue;
                var y = Regex.Match(k, "(2019|2021|2024)");
                string ad = k.StartsWith("O365ProPlus", StringComparison.OrdinalIgnoreCase) ? "Microsoft 365 (kurumsal)"
                    : k.StartsWith("O365Business", StringComparison.OrdinalIgnoreCase) ? "Microsoft 365 (iş)"
                    : k.StartsWith("O365", StringComparison.OrdinalIgnoreCase) ? "Microsoft 365 (ev)"
                    : k.StartsWith("Project", StringComparison.OrdinalIgnoreCase) ? "Project" : k.StartsWith("Visio", StringComparison.OrdinalIgnoreCase) ? "Visio"
                    : "Office " + (y.Success ? y.Value : "2016") + " " + Regex.Replace(k, "(2019|2021|2024)|Retail|Volume", "");
                if ((ad == "Project" || ad == "Visio") && y.Success) ad += " " + y.Value;
                if (!l.Contains(ad)) l.Add(ad);
            }
            return string.Join(", ", l);
        }

        // Adı dile göre değişir ("Kurumlar için Microsoft 365 Uygulamaları"), o yüzden önce Office'in kurulum kaydına bakılır
        public static string OfficeAdi(IEnumerable<UserSel> kullanicilar)
        {
            string s = "";
            Action<RegistryKey> oku = k =>
            {
                foreach (var y in new[] { @"Microsoft\Office\ClickToRun\Configuration", @"WOW6432Node\Microsoft\Office\ClickToRun\Configuration" })
                    using (var c = k.OpenSubKey(y))
                    {
                        if (c == null || s != "") continue;
                        s = OfficeKod(Deger(c, "ProductReleaseIds"));
                        if (s != "" && Deger(c, "Platform") != "") s += Deger(c, "Platform") == "x64" ? "  64 bit" : "  32 bit";
                    }
            };
            if (Util.IsPE) Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SOFTWARE"), false, oku);
            else using (var lm = Lm64()) using (var k = lm.OpenSubKey("SOFTWARE")) if (k != null) oku(k);
            if (s != "") return s;
            var p = ProgramListe(kullanicilar).Keys.Where(OfficeMi).ToList();
            return p.Count == 0 ? "yok" : p[0] + (p.Count > 1 ? "  (+" + (p.Count - 1) + ")" : "");
        }

        public static bool OfficeMi(string ad)
        {
            return Regex.IsMatch(ad, @"Microsoft (365|Office)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                && !Regex.IsMatch(ad, @"MUI|Proof|Click-to-Run|Runtime|Interop|Primary|Compatib|Uyumluluk|Viewer|Web Components|Teams|Add-?in", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Kullanıcının paylaşımdan bağladığı yazıcılar: \\\\sunucu\\yazıcı
        public static List<string> AgYazicilari(IEnumerable<UserSel> kullanicilar)
        {
            var l = new List<string>();
            foreach (var u in kullanicilar)
                KullaniciDali(u.Profile, false, k =>
                {
                    using (var c = k.OpenSubKey(@"Printers\Connections"))
                        if (c != null) foreach (var a in c.GetSubKeyNames()) { string y = a.Replace(',', '\\'); if (!l.Contains(y, StringComparer.OrdinalIgnoreCase)) l.Add(y); }
                });
            return l;
        }

        // Sanal yazıcılar (PDF, XPS, faks, OneNote) hariç
        public static List<string> YaziciAdlari()
        {
            var l = new List<string>();
            Action<RegistryKey> oku = k => { using (var p = k.OpenSubKey(@"Control\Print\Printers")) if (p != null) l.AddRange(p.GetSubKeyNames().Where(x => !Regex.IsMatch(x, "PDF|XPS|^Fax$|^Faks$|OneNote", RegexOptions.IgnoreCase))); };
            if (Util.IsPE)
                Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SYSTEM"), false, k =>
                {
                    int no = 1; using (var s = k.OpenSubKey("Select")) if (s != null && s.GetValue("Current") is int) no = (int)s.GetValue("Current");
                    using (var c = k.OpenSubKey("ControlSet" + no.ToString("000"))) if (c != null) oku(c);
                });
            else using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet")) if (c != null) oku(c);
            return l;
        }

        static void WindowsAnahtar(RegistryKey cv, StringBuilder sb)
        {
            if (cv == null) return;
            sb.AppendLine("  Windows       : " + WindowsAd(cv.GetValue("ProductName") as string ?? "", cv.GetValue("CurrentBuild") as string) + "  " + cv.GetValue("DisplayVersion") + "  (" + cv.GetValue("EditionID") + ")");
            string a = AnahtarCoz(cv.GetValue("DigitalProductId") as byte[]);
            sb.AppendLine("  Kurulu anahtar: " + (a == "" ? "okunamadı" : a + AnahtarNotu(a)));
        }

        // Yedeğe konan "PC Bilgileri.txt"
        public static string PcBilgi(List<UserSel> kullanicilar, List<AgSurucu> ag, string wifiKlasor, List<SurucuBilgi> diskler)
        {
            var sb = new StringBuilder();
            var win = Disk.Bul(diskler, Util.WinDrive);
            sb.AppendLine("PC BİLGİLERİ — " + (Util.IsPE ? "PE'den alındı" : Environment.MachineName) + " — " + DateTime.Now.ToString("dd.MM.yyyy HH:mm"));
            sb.AppendLine("Bu dosyada şifre ve lisans anahtarı var, başkasıyla paylaşma.");
            sb.AppendLine();
            DomainYaz(kullanicilar, sb);
            sb.AppendLine();
            sb.AppendLine("AĞ SÜRÜCÜLERİ");
            if (ag.Count == 0) sb.AppendLine("  yok");
            foreach (var a in ag) sb.AppendLine("  " + a.Harf + "  " + a.Yol + "   [" + a.Kullanici + (a.AgKullanici != "" ? ", bağlanan: " + a.AgKullanici : "") + "]");
            sb.AppendLine();
            sb.AppendLine("ANAHTARLAR");
            string bios = BiosAnahtar();
            sb.AppendLine("  BIOS anahtarı : " + (bios == "" ? "yok" : bios));
            if (Util.IsPE) { if (!Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SOFTWARE"), false, k => { using (var cv = k.OpenSubKey(@"Microsoft\Windows NT\CurrentVersion")) WindowsAnahtar(cv, sb); })) sb.AppendLine("  Windows anahtarı okunamadı"); }
            else
            {
                using (var lm = Lm64()) using (var cv = lm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) WindowsAnahtar(cv, sb);
                string o;
                try
                {
                    string ps = "[Console]::OutputEncoding=[Text.Encoding]::ASCII;Get-CimInstance SoftwareLicensingProduct -Filter 'PartialProductKey is not null'|%{$_.Name+' | son 5: '+$_.PartialProductKey+' | '+$(if($_.LicenseStatus -eq 1){'etkin'}else{'etkin degil'})}";
                    if (Calistir(Sys(@"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps)), 90, null, out o) == 0)
                        foreach (var s in o.Split('\n').Select(x => x.Trim()).Where(x => x.Contains("son 5:"))) sb.AppendLine("  " + s);
                }
                catch { }
            }
            var bl = diskler.Where(d => d.BitLocker).ToList();
            if (bl.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("BITLOCKER KURTARMA ANAHTARLARI");
                foreach (var d in bl)
                {
                    string o = ""; try { Calistir(Sys("manage-bde.exe"), "-protectors -get " + d.Harf.TrimEnd('\\'), 60, null, out o); } catch { }
                    var m = Regex.Matches(o, @"\d{6}(-\d{6}){7}");
                    sb.AppendLine("  " + d.Harf.TrimEnd('\\') + "  " + (m.Count == 0 ? "kurtarma anahtarı bulunamadı" : string.Join("  ", m.Cast<Match>().Select(x => x.Value))));
                }
            }
            if (!Util.IsPE)
            {
                sb.AppendLine();
                sb.AppendLine("WI-FI ŞİFRELERİ");
                var x = wifiKlasor == null ? new string[0] : Directory.GetFiles(wifiKlasor, "*.xml");
                if (x.Length == 0) sb.AppendLine("  yok");
                foreach (var f in x) { string ad, sifre; WifiOku(f, out ad, out sifre); sb.AppendLine("  " + ad + "   →   " + (sifre == "" ? "(şifresiz ya da kurumsal ağ)" : sifre)); }
            }
            sb.AppendLine();
            sb.AppendLine("YAZICILAR");
            foreach (var y in AgYazicilari(kullanicilar)) sb.AppendLine("  " + y + "   (paylaşımdan bağlı)");
            var ip = new StringBuilder();
            Action<RegistryKey> oku = k => { using (var c = k.OpenSubKey("Control")) if (c != null) YaziciListe(c, sb); IpListe(k, ip); };
            if (Util.IsPE)
            {
                if (!Hive(Path.Combine(Util.WinDrive, @"Windows\System32\config\SYSTEM"), false, k =>
                {
                    int no = 1; using (var s = k.OpenSubKey("Select")) if (s != null && s.GetValue("Current") is int) no = (int)s.GetValue("Current");
                    using (var c = k.OpenSubKey("ControlSet" + no.ToString("000"))) if (c != null) oku(c);
                })) sb.AppendLine("  okunamadı");
            }
            else using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet")) if (c != null) oku(c);
            sb.AppendLine();
            sb.AppendLine("ELLE VERİLMİŞ IP / DNS AYARLARI");
            sb.Append(ip.Length == 0 ? "  yok (hepsi otomatik)\r\n" : ip.ToString());
            sb.AppendLine();
            sb.AppendLine("DİSKLER");
            sb.AppendLine("  Açılış: " + Disk.AcilisYazi(win));
            foreach (var d in diskler.Where(d => !d.Ag))
                sb.AppendLine("  " + d.Harf.TrimEnd('\\') + "  Disk " + string.Join("+", d.Diskler) + "  " + d.Model + "  " + d.Stil + "  " + (d.Toplam > 0 ? Util.FormatSize(d.Toplam) : "") + (d.BitLocker ? "  BitLocker" : ""));
            return sb.ToString();
        }
    }
}

#if NETFRAMEWORK // PE sürümünde (.NET 8) yok
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KullaniciYedek
{
    // Kendini güncelleme (kurulmadan çalışan programlar): açılışta yeni sürüme bakar, varsa menünün sağında mavi Güncelle düğmesi çıkar.
    // Basınca indirir, doğrular, exe'yi bulunduğu yerde yeniler ve yeniden açar.
    static class Guncelleme
    {
        const string Kok = "https://github.com/onselozden/Kullanici-Yedek/releases/latest/download/", Zip = "KullaniciYedek.zip", Exe = "KullaniciYedek.exe"; // surum.txt: 1. satır sürüm, 2. satır zip'in SHA-256'sı
        const string PidAd = "ONSEL_GUNCELLE_PID";
        static readonly Version Ben = Uclu(Assembly.GetExecutingAssembly().GetName().Version);
        static string Yol { get { return Application.ExecutablePath; } }
        static Form form; static Func<bool> mesgul; static ToolStripButton dugme; static Version yeni; static string ozet; static bool suruyor;
        public static bool Guncellendi, Kapaniyor; // bu açılış güncellemenin ardından mı

        static Version Uclu(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        static Version Coz(string s) { Version v; return Version.TryParse((s ?? "").Trim(), out v) ? Uclu(v) : null; }
        static string Yazi(Version v) { return v.Build > 0 ? v.ToString(3) : v.ToString(2); }

        // Main'in ilk satırı: eski sürümün kapanmasını bekler, artığını siler
        public static void Basla()
        {
            int pid; var p = Environment.GetEnvironmentVariable(PidAd); Environment.SetEnvironmentVariable(PidAd, null);
            if (int.TryParse(p, out pid)) { Guncellendi = true; try { using (var e = Process.GetProcessById(pid)) e.WaitForExit(15000); } catch (Exception) { } }
            var eski = Yol + ".eski"; for (int i = 0; i < 8 && File.Exists(eski); i++) try { File.Delete(eski); } catch (Exception) { if (!Guncellendi) break; Thread.Sleep(250); }
        }

        public static void Bagla(Form f, MenuStrip menu, Func<bool> mesgulMu)
        {
            form = f; mesgul = mesgulMu;
            menu.Items.Add(new ToolStripMenuItem("Güncelleme ara", null, delegate { ElleBak(); }));
            dugme = new ToolStripButton("Güncelle") { Alignment = ToolStripItemAlignment.Right, DisplayStyle = ToolStripItemDisplayStyle.Text, AutoToolTip = false, Visible = false, Margin = new Padding(0, 0, 6, 0), Padding = new Padding(10, 0, 10, 0) };
            dugme.Paint += delegate(object s, PaintEventArgs e)
            {   // menü çizicisi zemin rengini kullanmaz: düğmeyi kendimiz boyarız
                var r = new Rectangle(0, 0, dugme.Width, dugme.Height); using (var z = new SolidBrush(!dugme.Enabled ? Color.FromArgb(110, 118, 130) : dugme.Selected ? Color.FromArgb(50, 120, 255) : Color.FromArgb(10, 92, 255))) e.Graphics.FillRectangle(z, r);
                TextRenderer.DrawText(e.Graphics, dugme.Text, dugme.Font, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            };
            dugme.Click += delegate { Uygula(); }; menu.Items.Add(dugme);
            f.Shown += delegate { Is(delegate { Thread.Sleep(1200); try { if (Bak()) Arayuzde(Goster); } catch (Exception) { } }); }; // internet yoksa sessiz kalır
        }
        static void Is(ThreadStart a) { new Thread(a) { IsBackground = true }.Start(); }
        static void Arayuzde(Action a) { try { form.BeginInvoke(a); } catch (InvalidOperationException) { } }
        static void Goster() { if (suruyor) return; dugme.Text = "Güncelle: " + Yazi(yeni); dugme.Enabled = true; dugme.Visible = true; }

        static WebClient Istemci()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288; } catch (Exception) { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
            var w = new WebClient(); w.Headers[HttpRequestHeader.UserAgent] = "Kullanici-Yedek/" + Ben; w.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            try { if (w.Proxy != null) w.Proxy.Credentials = CredentialCache.DefaultCredentials; } catch (Exception) { } return w;
        }
        static byte[] Indir(string ad)
        {
            for (int i = 0; ; i++) try { using (var w = Istemci()) return w.DownloadData(Kok + ad + "?t=" + DateTime.UtcNow.Ticks); } catch (WebException) { if (i >= 2) throw; Thread.Sleep(1500); }
        }
        static bool Bak()
        {
            var s = Encoding.ASCII.GetString(Indir("surum.txt")).Split('\n'); var v = Coz(s[0]); var o = s.Length > 1 ? s[1].Trim().ToLowerInvariant() : "";
            if (v == null || o.Length != 64) throw new IOException("Sürüm bilgisi okunamadı."); if (v.CompareTo(Ben) <= 0) return false; ozet = o; yeni = v; return true;
        }
        static string Neden(Exception e)
        {
            var w = e as WebException; if (w == null) return e.Message; var h = w.Response as HttpWebResponse; if (h != null) return "GitHub yanıtı: " + (int)h.StatusCode;
            switch (w.Status) { case WebExceptionStatus.NameResolutionFailure: return "İnternet yok ya da DNS adresi bulamıyor."; case WebExceptionStatus.TrustFailure: case WebExceptionStatus.SecureChannelFailure: return "Güvenli bağlantı kurulamadı. Bilgisayarın saatini ve antivirüsün HTTPS taramasını kontrol et."; case WebExceptionStatus.Timeout: return "Bağlantı zaman aşımına uğradı."; }
            return "Bağlantı kurulamadı: " + (w.InnerException ?? w).Message;
        }
        static void Mesaj(string s, MessageBoxIcon i) { MessageBox.Show(form, s, form.Text, MessageBoxButtons.OK, i); }
        static void ElleBak()
        {
            if (suruyor) return; Is(delegate
            {
                try { bool v = Bak(); Arayuzde(delegate { if (v) Goster(); Mesaj(v ? "Yeni sürüm var: " + Yazi(yeni) + "\n\nSağ üstteki Güncelle düğmesine bas." : "Güncelleme yok. En yeni sürümü kullanıyorsun: " + Yazi(Ben), MessageBoxIcon.Information); }); }
                catch (Exception e) { var n = Neden(e); Arayuzde(delegate { Mesaj("Güncellemeye bakılamadı.\n\n" + n, MessageBoxIcon.Warning); }); }
            });
        }
        static void Uygula()
        {
            if (suruyor || yeni == null) return; if (mesgul()) { Mesaj("İşlem sürüyor. Bitince güncelle.", MessageBoxIcon.Information); return; }
            suruyor = true; dugme.Enabled = false; dugme.Text = "İndiriliyor..."; Is(delegate
            {
                string hata = null; byte[] b = null; try { b = Ac(Indir(Zip)); } catch (Exception e) { hata = Neden(e); try { Bak(); } catch (Exception) { } }
                Arayuzde(delegate
                {
                    if (hata == null && mesgul()) hata = "Bu arada bir işlem başladı. Bitince yeniden dene.";
                    if (hata == null) try { Degistir(b); return; } catch (Exception e) { hata = e is UnauthorizedAccessException || e is IOException ? "Programın bulunduğu klasöre yazılamadı:\n" + Path.GetDirectoryName(Yol) + "\n\n" + e.Message : e.Message; }
                    suruyor = false; Goster(); Mesaj("Güncellenemedi.\n\n" + hata, MessageBoxIcon.Warning);
                });
            });
        }
        // Özeti tutmayan ya da beklenen sürüm olmayan dosya kullanılmaz
        static byte[] Ac(byte[] z)
        {
            string o; using (var h = SHA256.Create()) o = BitConverter.ToString(h.ComputeHash(z)).Replace("-", "").ToLowerInvariant(); if (o != ozet) throw new InvalidDataException("İnen dosya doğrulanamadı, biraz sonra yeniden dene.");
            using (var a = new ZipArchive(new MemoryStream(z), ZipArchiveMode.Read)) foreach (var x in a.Entries) if (string.Equals(x.Name, Exe, StringComparison.OrdinalIgnoreCase)) using (var i = x.Open()) using (var c = new MemoryStream()) { i.CopyTo(c); return c.ToArray(); }
            throw new InvalidDataException("Zip içinde " + Exe + " yok.");
        }
        static void Degistir(byte[] b)
        {
            string yol = Yol, gec = yol + ".yeni", eski = yol + ".eski"; File.WriteAllBytes(gec, b); // çalışan exe silinemez ama adı değiştirilebilir
            try { if (Uclu(AssemblyName.GetAssemblyName(gec).Version).CompareTo(yeni) != 0) throw new InvalidDataException("İnen dosya beklenen sürüm değil."); if (File.Exists(eski)) File.Delete(eski); File.Move(yol, eski); } catch (Exception) { try { File.Delete(gec); } catch (Exception) { } throw; }
            try { File.Move(gec, yol); Baslat(yol); } catch (Exception) { try { if (File.Exists(yol)) File.Delete(yol); File.Move(eski, yol); } catch (Exception) { } throw; }
            Kapaniyor = true; form.Close(); if (!form.IsDisposed) Application.Exit();
        }
        static void Baslat(string yol)
        {
            var p = new ProcessStartInfo(yol) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(yol) }; var a = Environment.GetCommandLineArgs(); for (int i = 1; i < a.Length; i++) p.Arguments += (i > 1 ? " " : "") + "\"" + a[i].TrimEnd('\\') + "\""; p.EnvironmentVariables[PidAd] = Process.GetCurrentProcess().Id.ToString(); Process.Start(p);
        }
    }
}
#endif

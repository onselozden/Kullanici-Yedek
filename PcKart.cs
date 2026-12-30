using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KullaniciYedek
{
    class OzetSatir
    {
        public string Ad, Deger;
        public bool Uyari;
        public OzetSatir(string ad, string deger, bool uyari = false) { Ad = ad; Deger = deger; Uyari = uyari; }
    }

    // İlk sayfadaki "Bu bilgisayar" kartının bilgileri
    static class PcOzet
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern int GetSystemFirmwareTable(uint saglayici, uint tablo, byte[] buf, int boy);

        static readonly string[] BosSeri = { "to be filled by o.e.m.", "default string", "system serial number", "none", "not specified", "n/a", "0", "invalid" };

        // SMBIOS "System Information" (tür 1) kaydındaki seri numarası
        public static string SeriBul(byte[] b, int bas, int son)
        {
            int i = bas;
            while (i + 4 <= son)
            {
                int tip = b[i], boy = b[i + 1];
                if (boy < 4 || i + boy > son) return "";
                int j = i + boy; var m = new List<string>();
                while (j < son && b[j] != 0) { int k = j; while (k < son && b[k] != 0) k++; m.Add(Encoding.ASCII.GetString(b, j, k - j).Trim()); j = k + 1; }
                j += m.Count == 0 ? 2 : 1;
                if (tip == 1 && boy > 7)
                {
                    int no = b[i + 7];
                    string s = no > 0 && no <= m.Count ? m[no - 1] : "";
                    return BosSeri.Contains(s.ToLowerInvariant()) ? "" : s;
                }
                if (tip == 127) return "";
                i = j;
            }
            return "";
        }

        static string Seri()
        {
            try
            {
                var b = new byte[262144];
                int n = GetSystemFirmwareTable(0x52534D42, 0, b, b.Length); // 'RSMB'
                return n > 8 && n <= b.Length ? SeriBul(b, 8, n) : "";
            }
            catch { return ""; }
        }

        static string Model()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
            {
                if (k == null) return "—";
                string u = (k.GetValue("SystemManufacturer") as string ?? "").Trim(), m = (k.GetValue("SystemProductName") as string ?? "").Trim(), a = (k.GetValue("SystemVersion") as string ?? "").Trim();
                if (u.StartsWith("LENOVO", StringComparison.OrdinalIgnoreCase) && a.Length > 3) m = a + " (" + m + ")"; // Lenovo'da okunur ad burada
                if (m == "" || m.StartsWith("To be filled", StringComparison.OrdinalIgnoreCase) || m.StartsWith("System Product", StringComparison.OrdinalIgnoreCase))
                { u = (k.GetValue("BaseBoardManufacturer") as string ?? "").Trim(); m = (k.GetValue("BaseBoardProduct") as string ?? "").Trim(); }
                string s = m.StartsWith(u, StringComparison.OrdinalIgnoreCase) ? m : (u + " " + m).Trim();
                return s == "" ? "—" : s;
            }
        }

        public static List<OzetSatir> Al(List<UserSel> kullanicilar, List<SurucuBilgi> diskler, DomainBilgi d)
        {
            var l = new List<OzetSatir>();
            var win = Disk.Bul(diskler, Util.WinDrive);
            l.Add(new OzetSatir("Ad", d.Pc != "" ? d.Pc : Environment.MachineName));
            l.Add(new OzetSatir("Model", Dene(Model)));
            string seri = Seri(); if (seri != "") l.Add(new OzetSatir("Seri no", seri));
            l.Add(new OzetSatir("Windows", Dene(Sistem.WindowsSurum)));
            l.Add(new OzetSatir("Domain", d.Uye ? (d.Dns != "" ? d.Dns : d.Netbios) : "yok"));
            l.Add(new OzetSatir("Açılış", Disk.AcilisYazi(win)));
            var bl = diskler.Where(x => x.BitLocker).Select(x => x.Harf.TrimEnd('\\')).ToList();
            l.Add(new OzetSatir("BitLocker", bl.Count > 0 ? "AKTİF (" + string.Join(", ", bl) + ")" : win == null || !win.BitLockerOkundu ? "okunamadı" : "kapalı", bl.Count > 0));
            string ad = "Diskler";
            foreach (var x in diskler.Where(x => !x.Ag))
            {
                bool dolu = x.Toplam > 0 && x.Bos * 10 < x.Toplam;
                l.Add(new OzetSatir(ad, x.Harf.TrimEnd('\\') + "  " + (x.Kilitli ? "kilitli (BitLocker)" : Util.FormatSize(x.Bos) + " boş / " + Util.FormatSize(x.Toplam) + (dolu ? "  — dolmak üzere" : "")), dolu || x.Kilitli));
                ad = "";
            }
            string of = Dene(() => Sistem.OfficeAdi(kullanicilar));
            l.Add(new OzetSatir("Office", of));
            if (!Util.IsPE)
            {
                var sq = Sql.Ornekler();
                l.Add(new OzetSatir("SQL Server", sq.Count == 0 ? "yok" : "VAR (" + string.Join(", ", sq.Select(x => x.Ad)) + ")", sq.Count > 0));
            }
            List<string> yz = null; try { yz = Sistem.YaziciAdlari().Union(Sistem.AgYazicilari(kullanicilar), StringComparer.OrdinalIgnoreCase).ToList(); } catch { }
            l.Add(new OzetSatir("Yazıcı", yz == null ? "okunamadı" : yz.Count == 0 ? "yok" : yz.Count + " adet: " + string.Join(", ", yz)));
            ad = "Ağ sürücüsü";
            var ag = Sistem.AgSuruculeri(kullanicilar, s => { });
            if (ag.Count == 0) l.Add(new OzetSatir(ad, "yok"));
            foreach (var a in ag) { l.Add(new OzetSatir(ad, a.Harf + "  " + a.Yol + (kullanicilar.Count > 1 ? "  [" + a.Kullanici + "]" : ""))); ad = ""; }
            return l;
        }

        static string Dene(Func<string> f) { try { return f(); } catch { return "okunamadı"; } }

        public static string Metin(List<OzetSatir> l)
        {
            var sb = new StringBuilder();
            foreach (var s in l) sb.AppendLine((s.Ad == "" ? "" : s.Ad + ":").PadRight(14) + s.Deger);
            return sb.ToString();
        }
    }

    // Yuvarlak köşeli bilgi kartı
    class BilgiKarti : Panel
    {
        public Tema T = Tema.Acik;
        public readonly Button Kopyala;
        List<OzetSatir> satirlar = new List<OzetSatir>();
        readonly Font baslikF = new Font("Segoe UI", 10.5f, FontStyle.Bold), kalin = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        readonly ToolTip ipucu = new ToolTip();
        int ipSatir = -1;
        const int UST = 44, SATIR = 21;

        public BilgiKarti()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            Kopyala = new Button { Text = "Kopyala", Size = new Size(84, 26), Top = 9, Enabled = false };
            Kopyala.Click += (s, e) =>
            {
                try { Clipboard.SetText(PcOzet.Metin(satirlar)); Kopyala.Text = "Kopyalandı"; } catch { return; }
                var t = new System.Windows.Forms.Timer { Interval = 1500 }; t.Tick += (a, b) => { t.Dispose(); if (!Kopyala.IsDisposed) Kopyala.Text = "Kopyala"; }; t.Start();
            };
            Controls.Add(Kopyala);
            Resize += (s, e) => Kopyala.Left = Width - Kopyala.Width - 12;
            // sığmayan satırın tamamı ipucunda görünür
            MouseMove += (s, e) =>
            {
                int i = e.Y < UST ? -1 : (e.Y - UST) / SATIR;
                if (i == ipSatir) return;
                ipSatir = i;
                bool uzun = i >= 0 && i < satirlar.Count && TextRenderer.MeasureText(satirlar[i].Deger, satirlar[i].Uyari ? kalin : Font).Width > Width - 130;
                ipucu.SetToolTip(this, uzun ? satirlar[i].Deger : null);
            };
        }

        public int Gereken { get { return UST + Math.Max(11, satirlar.Count) * SATIR + 10; } }

        public void Doldur(List<OzetSatir> l) { satirlar = l; Kopyala.Enabled = l.Count > 0; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Ciz.Yuvarlak(new Rectangle(0, 0, Width - 1, Height - 1), 10))
            {
                using (var b = new SolidBrush(T.Kart)) e.Graphics.FillPath(b, p);
                using (var pen = new Pen(T.Kenar)) e.Graphics.DrawPath(pen, p);
            }
            TextRenderer.DrawText(e.Graphics, "Bu bilgisayar", baslikF, new Point(12, 12), T.Yazi);
            if (satirlar.Count == 0) { TextRenderer.DrawText(e.Graphics, "Okunuyor…", Font, new Point(12, UST), T.Soluk); return; }
            int y = UST;
            foreach (var s in satirlar)
            {
                TextRenderer.DrawText(e.Graphics, s.Ad, Font, new Rectangle(12, y, 98, SATIR), T.Soluk, TextFormatFlags.Left | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(e.Graphics, s.Deger, s.Uyari ? kalin : Font, new Rectangle(110, y, Width - 122, SATIR), s.Uyari ? T.Hata : T.Yazi, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += SATIR;
            }
        }
    }
}

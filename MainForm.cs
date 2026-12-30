using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KullaniciYedek
{
    class FolderItem
    {
        public string User, Rel, Canon, Etiket;
        public bool OneDrive;
        public List<string> Haric = new List<string>();
        public Func<string, string> Boyut;
        public override string ToString()
        {
            string b = Boyut != null ? Boyut("F|" + User + "|" + Rel) : "";
            return User + "  ›  " + Etiket + (b.Length > 0 ? "     " + b : "");
        }
    }

    class RootItem
    {
        public string Name;
        public Func<string, string> Boyut;
        public override string ToString()
        {
            string b = Boyut != null ? Boyut("R|" + Name) : "";
            return Util.WinDrive + Name + (b.Length > 0 ? "     " + b : "");
        }
    }

    class PstItem
    {
        public string Path;
        public bool IsOst;
        public bool Manual;
        public long Size;
    }

    public class MainForm : Form
    {
        public static readonly Dictionary<string, string> TrNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Desktop", "Masaüstü" }, { "Documents", "Belgeler" }, { "Downloads", "İndirilenler" }, { "Pictures", "Resimler" },
            { "Videos", "Videolar" }, { "Music", "Müzik" }, { "Favorites", "Sık Kullanılanlar" }, { "Contacts", "Kişiler" },
            { "Links", "Bağlantılar" }, { "Saved Games", "Kayıtlı Oyunlar" }, { "Searches", "Aramalar" }, { "3D Objects", "3B Nesneler" }
        };
        static readonly string[] DefaultFolders = { "Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music", "Favorites" };
        static readonly string[] AdimYedek = { "Kullanıcı", "Ne yedeklensin", "Nereye", "Özet", "Yedekleme" };
        static readonly string[] AdimGeri = { "Yedek dosyası", "Kullanıcılar", "Ne geri yüklensin", "Özet", "Geri yükleme" };

        Tema tema;
        MenuStrip menu;
        ToolStripMenuItem miAcik, miKoyu;
        Panel pnlUst, pnlIcerik, pnlAlt;
        AdimCubugu adimCubugu;
        Label lblAltBaslik, lblToplam;
        Button btnGeri, btnIleri, btnAna;

        enum Mod { Ana, Yedek, Geri }
        Mod mod = Mod.Ana;
        int adim;
        Panel sAna, sIlerleme;
        Panel[] sYedek, sGeri;
        bool busy;
        EngineBase engine;
        string mailpvPath = Path.Combine(Util.AppDir, "mailpv.exe");
        string YedekKlasoru { get { return Path.Combine(Util.AppDir, "Yedekler"); } }

        // Zip içinden (WinRAR, 7-Zip, Gezgin) ya da geçici klasörden çalışınca oraya yazılan dosyalar silinir
        public static bool GeciciMi(string yol)
        {
            if (string.IsNullOrEmpty(yol)) return false;
            string y = yol.TrimEnd('\\') + "\\", g = "";
            try { g = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\"; } catch { }
            return (g.Length > 3 && y.StartsWith(g, StringComparison.OrdinalIgnoreCase)) || y.IndexOf(@"\AppData\Local\Temp\", StringComparison.OrdinalIgnoreCase) >= 0 || y.IndexOf(@"\Rar$", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Varsayılan yedek yeri: programın yanı; orası geçici klasör ya da Windows'un diskiyse uygun başka bir disk
        string VarsayilanKlasor()
        {
            bool gecici = GeciciMi(Util.AppDir);
            if (!gecici && !Disk.AyniDisk(Disk.Bul(diskler, Util.AppDir), WinDisk)) return YedekKlasoru;
            var d = diskler.Where(x => !x.Ag && !x.Kilitli && x.Bos > 0 && x.Diskler.Count > 0 && WinDisk != null && WinDisk.Diskler.Count > 0 && !Disk.AyniDisk(x, WinDisk))
                .OrderByDescending(x => x.Usb).ThenByDescending(x => x.Bos).FirstOrDefault();
            if (d != null) return Path.Combine(d.Harf, "Yedekler");
            return gecici ? "" : YedekKlasoru;
        }

        public MainForm()
        {
            Text = "Kullanıcı Yedek - Önsel" + (Util.IsPE ? "  [PE]" : "");
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(940, 640);
            var ik = Logo.Ikon(); if (ik != null) Icon = ik;

            menu = new MenuStrip();
            var mTema = new ToolStripMenuItem("Tema");
            miAcik = new ToolStripMenuItem("Beyaz (açık)", null, delegate { TemaUygula(Tema.Acik, true); });
            miKoyu = new ToolStripMenuItem("Siyah (koyu)", null, delegate { TemaUygula(Tema.KoyuT, true); });
            mTema.DropDownItems.Add(miAcik); mTema.DropDownItems.Add(miKoyu);
            var mHak = new ToolStripMenuItem("Hakkında", null, delegate { using (var h = new HakkindaForm(tema)) h.ShowDialog(this); });
            menu.Items.Add(mTema); menu.Items.Add(mHak);
#if NETFRAMEWORK
            Guncelleme.Bagla(this, menu, () => busy);
#endif
            MainMenuStrip = menu;

            // Üst başlık
            pnlUst = new Panel { Dock = DockStyle.Top, Height = 64 };
            pnlUst.Controls.Add(new PictureBox { Image = Logo.Al(), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(20, 10), Size = new Size(44, 44) });
            pnlUst.Controls.Add(new Label { Text = "Kullanıcı Yedek", Font = new Font("Segoe UI", 15f, FontStyle.Bold), Location = new Point(72, 8), AutoSize = true });
            lblAltBaslik = new Label { Text = "", Font = new Font("Segoe UI", 9f), Location = new Point(74, 38), AutoSize = true, Tag = "soluk" };
            pnlUst.Controls.Add(lblAltBaslik);
            var lblOnsel = new Label { Text = "Önsel", Font = new Font("Segoe UI", 9f, FontStyle.Bold), Size = new Size(110, 20), TextAlign = ContentAlignment.MiddleRight, Tag = "soluk" };
            pnlUst.Controls.Add(lblOnsel);
            pnlUst.Resize += (s, e) => lblOnsel.Location = new Point(pnlUst.Width - 130, 12);

            lblUyari = new Label { Dock = DockStyle.Top, Height = 32, Visible = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 10f, FontStyle.Bold), BackColor = Color.FromArgb(200, 30, 45), ForeColor = Color.White };

            adimCubugu = new AdimCubugu { Dock = DockStyle.Top, Height = 40, Visible = false };

            // Alt düğmeler
            pnlAlt = new Panel { Dock = DockStyle.Bottom, Height = 58 };
            btnAna = new Button { Text = "‹ Ana ekran", Size = new Size(120, 36), Location = new Point(20, 11) };
            lblToplam = new Label { Text = "", AutoSize = true, Location = new Point(156, 20), Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            btnGeri = new Button { Text = "‹ Geri", Size = new Size(110, 36) };
            btnIleri = new Button { Text = "İleri ›", Size = new Size(140, 36), Tag = "ana", Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            pnlAlt.Resize += (s, e) =>
            {
                btnIleri.Location = new Point(pnlAlt.Width - 160, 11);
                btnGeri.Location = new Point(pnlAlt.Width - 278, 11);
            };
            btnAna.Click += (s, e) => AnaEkran();
            btnGeri.Click += (s, e) => Git(adim - 1);
            btnIleri.Click += (s, e) => Ileri();
            pnlAlt.Controls.AddRange(new Control[] { btnAna, lblToplam, btnGeri, btnIleri });
            pnlAlt.Paint += (s, e) => { using (var p = new Pen(tema.Kenar)) e.Graphics.DrawLine(p, 0, 0, pnlAlt.Width, 0); };

            pnlIcerik = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 8) };

            Controls.Add(pnlIcerik);
            Controls.Add(pnlAlt);
            Controls.Add(adimCubugu);
            Controls.Add(lblUyari);
            Controls.Add(pnlUst);
            Controls.Add(menu);

            sAna = AnaSayfa();
            sYedek = new[] { YB1(), YB2(), YB3(), YB4() };
            sGeri = new[] { GB1(), GB2(), GB3(), GB4() };
            sIlerleme = IlerlemeSayfasi();
            foreach (var p in new[] { sAna, sIlerleme }.Concat(sYedek).Concat(sGeri)) { p.Dock = DockStyle.Fill; p.Visible = false; pnlIcerik.Controls.Add(p); }

            TemaUygula(Ayar.Oku("Tema", "acik") == "koyu" ? Tema.KoyuT : Tema.Acik, false);
            AnaEkran();

            Load += (s, e) => EkranaSigdir();
            Shown += (s, e) => { DiskleriOku(); BeginInvoke((Action)(() => { TestSayfasi(); CheckResume(); })); };
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show(this, "İşlem sürüyor. Çıkılsın mı?\n(Sonra kaldığı yerden devam edebilirsin.)", "Uyarı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    e.Cancel = true;
                else if (engine != null) { engine.DeleteOnCancel = false; engine.Cancel = true; }
                boyutIptal = true;
            };
        }

        void EkranaSigdir()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(Width, 760), Math.Min(Height, 520));
            if (Width > wa.Width) { Left = wa.Left; Width = wa.Width; }
            if (Height > wa.Height) { Top = wa.Top; Height = wa.Height; }
            if (Left < wa.Left) Left = wa.Left;
            if (Top < wa.Top) Top = wa.Top;
        }

        static Label Lbl(Control p, string t, int x, int y, bool bold = false, string tag = null)
        {
            var l = new Label { Text = t, Left = x, Top = y, AutoSize = true, Tag = tag };
            if (bold) l.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            p.Controls.Add(l);
            return l;
        }

        static Panel YeniSayfa(string baslik, string aciklama)
        {
            var p = new Panel { AutoScroll = true };
            p.Controls.Add(new Label { Text = baslik, Left = 0, Top = 0, AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold) });
            if (aciklama != null) p.Controls.Add(new Label { Text = aciklama, Left = 1, Top = 30, AutoSize = true, Tag = "soluk" });
            return p;
        }

        // ================= GEZİNME =================
        void AnaEkran()
        {
            if (busy) return;
            mod = Mod.Ana;
            Goster(sAna);
            adimCubugu.Visible = false;
            pnlAlt.Visible = false;
            UyariGoster();
            lblAltBaslik.Text = "Kullanıcı dosyaları, tarayıcılar, C:\\ klasörleri, Outlook PST ve mail hesapları tek ZIP dosyasına.";
        }

        void Goster(Panel p)
        {
            foreach (Control c in pnlIcerik.Controls) c.Visible = c == p;
            p.AutoScrollPosition = new Point(0, 0);
        }

        void Basla(Mod m)
        {
            mod = m;
            adimCubugu.Adimlar = m == Mod.Yedek ? AdimYedek : AdimGeri;
            adimCubugu.Visible = true;
            pnlAlt.Visible = true;
            UyariGoster();
            lblAltBaslik.Text = m == Mod.Yedek ? "Yedek alma sihirbazı" : "Geri yükleme sihirbazı";
            if (m == Mod.Yedek) { if (lvUsers.Items.Count == 0) KullanicilariYukle(); }
            else GeriHazirla();
            Git(0);
        }

        void Git(int i)
        {
            var sayfalar = mod == Mod.Yedek ? sYedek : sGeri;
            if (i < 0) { AnaEkran(); return; }
            if (i >= sayfalar.Length) return;
            adim = i;
            Goster(sayfalar[i]);
            adimCubugu.Aktif = i;
            adimCubugu.Invalidate();
            btnGeri.Visible = true;
            btnGeri.Text = i == 0 ? "‹ Ana ekran" : "‹ Geri";
            btnAna.Visible = i > 0;
            btnIleri.Visible = true;
            btnIleri.Enabled = true;
            btnIleri.Text = i == sayfalar.Length - 1 ? "Başlat ▶" : "İleri ›";
            lblToplam.Visible = mod == Mod.Yedek && i >= 1;
            if (mod == Mod.Yedek)
            {
                if (i == 1) B2Hazirla();
                if (i == 2) B3Hazirla();
                if (i == 3) B4Hazirla();
                ToplamGuncelle();
            }
            else
            {
                if (i == 3) G4Hazirla();
            }
        }

        void Ileri()
        {
            if (mod == Mod.Yedek)
            {
                if (adim == 0 && !B1Dogrula()) return;
                if (adim == 1 && !B2Dogrula()) return;
                if (adim == 2 && !B3Dogrula()) return;
                if (adim == 3) { YedekBaslat(); return; }
            }
            else
            {
                if (adim == 0 && restoreManifest == null) { MessageBox.Show(this, "Önce yedek dosyasını seç.", "Geri Yükle"); return; }
                if (adim == 1 && !G2Dogrula()) return;
                if (adim == 2 && !G3Dogrula()) return;
                if (adim == 3) { GeriBaslat(); return; }
            }
            Git(adim + 1);
        }

        // ================= ANA SAYFA =================
        KartButon kartYedek, kartGeri;

        Panel AnaSayfa()
        {
            var p = new Panel { AutoScroll = true };
            kartYedek = new KartButon { Baslik = "Yedekle", Alt = "Kullanıcı dosyaları, PST, tarayıcılar ve C:\\ klasörlerini tek ZIP'e al", Yukari = true, Size = new Size(300, 240) };
            kartGeri = new KartButon { Baslik = "Geri Yükle", Alt = "Alınmış yedeği bu bilgisayara geri koy", Yukari = false, Size = new Size(300, 240) };
            kartYedek.Click += (s, e) => Basla(Mod.Yedek);
            kartGeri.Click += (s, e) => Basla(Mod.Geri);
            p.Controls.Add(kartYedek); p.Controls.Add(kartGeri);
            Action yerlestir = () =>
            {
                int w = 300, gap = 30;
                int x = Math.Max(0, (p.ClientSize.Width - (w * 2 + gap)) / 2);
                int y = Math.Max(10, (p.ClientSize.Height - 240) / 2 - 10);
                kartYedek.Location = new Point(x, y);
                kartGeri.Location = new Point(x + w + gap, y);
            };
            p.Resize += (s, e) => yerlestir();
            p.VisibleChanged += (s, e) => yerlestir();
            return p;
        }

        // ================= YEDEK: 1 KULLANICI =================
        ComboBox cmbDrive;
        TextBox txtMusteri;

        Panel YB1()
        {
            var p = YeniSayfa("Kimin yedeği alınacak?", "Yedeklenecek Windows kullanıcılarını seç.");
            int y = 64;
            if (Util.IsPE)
            {
                Lbl(p, "Windows sürücüsü", 0, y + 4, true);
                cmbDrive = new ComboBox { Left = 160, Top = y, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
                foreach (var d in Util.FindWindowsDrives()) cmbDrive.Items.Add(d);
                if (cmbDrive.Items.Count == 0) cmbDrive.Items.Add(Util.WinDrive);
                cmbDrive.SelectedItem = Util.WinDrive;
                if (cmbDrive.SelectedIndex < 0) cmbDrive.SelectedIndex = 0;
                cmbDrive.SelectedIndexChanged += (s, e) =>
                {
                    Util.WinDrive = (string)cmbDrive.SelectedItem;
                    sqlOkundu = false; folderChecks.Clear(); manualPsts.Clear(); pstSecim.Clear(); rootChecks.Clear(); hazirKullanicilar = null;
                    KullanicilariYukle();
                    LoadRestoreTargets();
                };
                p.Controls.Add(cmbDrive);
                Lbl(p, "PE'de Windows'un kurulu olduğu sürücü farklı harf alabilir.", 330, y + 4, false, "soluk");
                y += 44;
            }
            int ust = y;
            Lbl(p, "Kullanıcılar", 0, y, true);
            lvUsers = new ListView { Left = 0, Top = y + 24, Width = 430, Height = 122, View = View.Details, CheckBoxes = true, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            foreach (var k in new[] { "Kullanıcı", "Hesap", "Boyut", "Son giriş" }) lvUsers.Columns.Add(k);
            // kutunun dışına, satıra tıklayınca da işaretlensin
            lvUsers.MouseUp += (s, e) =>
            {
                var h = lvUsers.HitTest(e.Location);
                if (e.Button == MouseButtons.Left && h.Item != null && h.Location != ListViewHitTestLocations.StateImage) h.Item.Checked = !h.Item.Checked;
            };
            p.Controls.Add(lvUsers);
            y += 156;
            Lbl(p, "Firma adı", 0, y, true);
            var lKisi = Lbl(p, "Kullanan kişi", 220, y, true);
            txtMusteri = new TextBox { Left = 0, Top = y + 24, Width = 210, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
            txtKisi = new TextBox { Left = 220, Top = y + 24, Width = 210, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
            p.Controls.Add(txtMusteri); p.Controls.Add(txtKisi);
            Lbl(p, "İsteğe bağlı. Yazarsan klasör ve dosya adına eklenir.", 0, y + 54, false, "soluk");
            int solAlt = y + 78;
            kart = new BilgiKarti { Left = 450, Top = ust };
            p.Controls.Add(kart);
            lblSon = Lbl(p, "Bu bilgisayarın son yedekleri", 0, solAlt, true);
            lvSon = new ListView { Left = 0, View = View.Details, FullRowSelect = true, MultiSelect = false, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            foreach (var k in new[] { "Tarih", "Firma / kişi", "Boyut", "Yer" }) lvSon.Columns.Add(k);
            lvSon.DoubleClick += (s, e) =>
            {
                var f = lvSon.SelectedItems.Count == 0 ? null : lvSon.SelectedItems[0].Tag as string;
                if (f != null) try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + f + "\""); } catch { }
            };
            p.Controls.Add(lvSon);
            b1Yerlestir = () =>
            {
                int k0 = p.AutoScrollPosition.Y, w = p.ClientSize.Width - (p.VerticalScroll.Visible ? 4 : 22);
                bool yan = w >= 800;
                int sol = yan ? Math.Max(430, Math.Min(760, (int)(w * 0.48))) : Math.Max(430, w);
                lvUsers.Width = sol;
                int ic = sol - 6;
                lvUsers.Columns[0].Width = ic * 28 / 100; lvUsers.Columns[1].Width = ic * 34 / 100; lvUsers.Columns[2].Width = ic * 18 / 100; lvUsers.Columns[3].Width = ic * 20 / 100;
                int yari = (sol - 10) / 2;
                txtMusteri.Width = txtKisi.Width = yari; txtKisi.Left = lKisi.Left = yari + 10;
                kart.SetBounds(yan ? sol + 20 : 0, (yan ? ust : solAlt) + k0, yan ? w - sol - 20 : sol, kart.Gereken);
                int alt = Math.Max(solAlt, (yan ? ust : solAlt) + kart.Gereken + 14);
                lblSon.Top = alt + k0;
                int g = yan ? w : sol;
                lvSon.SetBounds(0, alt + 24 + k0, g, Math.Max(86, Math.Min(180, p.ClientSize.Height - alt - 34)));
                lvSon.Columns[0].Width = 125; lvSon.Columns[1].Width = 190; lvSon.Columns[2].Width = 85; lvSon.Columns[3].Width = Math.Max(150, g - 406);
            };
            p.Resize += (s, e) => b1Yerlestir();
            return p;
        }

        ListView lvUsers, lvSon;
        TextBox txtKisi;
        BilgiKarti kart;
        Label lblSon;
        Action b1Yerlestir;
        int pcTur;

        void KullanicilariYukle()
        {
            lvUsers.Items.Clear();
            string me = Environment.UserName;
            var users = Util.GetUsers();
            foreach (var u in users)
            {
                var it = new ListViewItem(new[] { u, "", "…", "" }) { ForeColor = tema.Yazi };
                it.Checked = u.Equals(me, StringComparison.OrdinalIgnoreCase) || (Util.IsPE && users.Count == 1);
                lvUsers.Items.Add(it);
            }
            progOkundu = false;
            PcOku(users);
        }

        // Kart, kullanıcı ayrıntıları ve son yedekler arka planda okunur
        void PcOku(List<string> users)
        {
            int tur = ++pcTur;
            kart.Doldur(new List<OzetSatir>()); lvSon.Items.Clear();
            var sel = users.Select(u => new UserSel { Name = u, Profile = Util.ProfileOf(u) }).ToList();
            Action<Action> ui = a => { try { BeginInvoke((Action)(() => { if (tur == pcTur) a(); })); } catch { } };
            Func<bool> dur = () => tur != pcTur || IsDisposed || boyutIptal;
            new Thread(() =>
            {
                List<SurucuBilgi> ds; try { ds = Disk.Liste(); } catch { ds = new List<SurucuBilgi>(); }
                DomainBilgi d; try { d = Sistem.DomainOku(); } catch { d = new DomainBilgi(); }
                ui(() =>
                {
                    foreach (ListViewItem it in lvUsers.Items)
                    {
                        string h; DateTime z;
                        it.SubItems[1].Text = d.Hesap.TryGetValue(it.Text, out h) && h != "" ? h : "—";
                        it.SubItems[3].Text = d.Giris.TryGetValue(it.Text, out z) ? z.ToString("dd.MM.yyyy") : "—";
                    }
                });
                List<OzetSatir> oz; try { oz = PcOzet.Al(sel, ds, d); } catch (Exception ex) { oz = new List<OzetSatir> { new OzetSatir("Hata", ex.Message, true) }; }
                ui(() => { kart.Doldur(oz); b1Yerlestir(); });
                if (dur()) return;
                string pc = d.Pc != "" ? d.Pc : Environment.MachineName;
                var son = SonYedekler(ds, pc, users, dur);
                ui(() =>
                {
                    lvSon.Items.Clear();
                    foreach (var y in son) lvSon.Items.Add(new ListViewItem(y.Item1) { Tag = y.Item2, ForeColor = y.Item2 == null ? tema.Soluk : tema.Yazi });
                    if (son.Count == 0) lvSon.Items.Add(new ListViewItem(new[] { "—", "Yedek bulunamadı", "", "" }) { ForeColor = tema.Soluk });
                });
                foreach (var u in sel)
                {
                    long t = 0; int n = 0;
                    try { foreach (var f in Util.EnumFiles(u.Profile, null, null)) { if ((++n & 255) == 0 && dur()) return; t += f.Length; } } catch { }
                    string ad = u.Name;
                    ui(() => { foreach (ListViewItem it in lvUsers.Items) if (it.Text == ad) it.SubItems[2].Text = Util.FormatSize(t); });
                }
            }) { IsBackground = true }.Start();
        }

        // Programın yanındaki ve sürücülerdeki "Yedekler" klasörlerinde bu bilgisayara ait en yeni 5 yedek
        List<Tuple<string[], string>> SonYedekler(List<SurucuBilgi> ds, string pc, List<string> users, Func<bool> dur)
        {
            var l = new List<Tuple<string[], string>>(); var dosya = new List<FileInfo>();
            var yer = ds.Where(x => !x.Ag && !x.Kilitli).Select(x => Path.Combine(x.Harf, "Yedekler")).ToList();
            yer.Add(YedekKlasoru);
            foreach (var y in yer.Distinct(StringComparer.OrdinalIgnoreCase))
                try { if (Directory.Exists(y)) foreach (var f in Util.EnumFiles(y, null, null)) { if (dur()) return l; if (f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)) dosya.Add(f); } } catch { }
            foreach (var f in dosya.GroupBy(x => x.FullName, StringComparer.OrdinalIgnoreCase).Select(x => x.First()).OrderByDescending(x => x.LastWriteTime).Take(40))
            {
                if (l.Count >= 5 || dur()) break;
                try
                {
                    var plan = BackupEngine.ReadPlanIfIncomplete(f.FullName);
                    var m = plan != null ? null : RestoreEngine.ReadManifest(f.FullName);
                    string ad = plan != null ? plan.Computer : m.Computer;
                    if (!pc.Equals(ad, StringComparison.OrdinalIgnoreCase)) continue;
                    string kim = string.Join(" / ", new[] { plan != null ? plan.Customer : m.Customer, plan != null ? plan.Kisi : m.Kisi }.Where(x => !string.IsNullOrEmpty(x)));
                    l.Add(Tuple.Create(new[] { f.LastWriteTime.ToString("dd.MM.yyyy HH:mm"), (plan != null ? "YARIM KALMIŞ  " : "") + (kim == "" ? "—" : kim), Util.FormatSize(f.Length), f.FullName }, f.FullName));
                }
                catch { }
            }
            return l;
        }

        List<string> CheckedUsers() { return lvUsers.CheckedItems.Cast<ListViewItem>().Select(x => x.Text).ToList(); }

        bool B1Dogrula()
        {
            if (CheckedUsers().Count == 0 &&
                MessageBox.Show(this, "Hiç kullanıcı seçilmedi. Sadece C:\\ klasörleri / PST yedeklemek için devam edilsin mi?", "Kullanıcı", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return false;
            return true;
        }

        // ================= YEDEK: 2 NE YEDEKLENSİN =================
        FlowLayoutPanel flowNe;
        BolumKutusu bKlasor, bPst, bTarayici, bKok, bMail, bYazici, bPc, bSql, bKisisel, bProg;
        ListView lvProg;
        bool progOkundu;
        CheckedListBox clbSql;
        CheckBox chkImza, chkNot, chkDuzen, chkSqlDosya;
        TextBox txtSa, txtSaSifre;
        Button btnSql;
        bool sqlOkundu, sqlMesgul;
        int sqlTur;
        CheckedListBox clbFolders, clbRoot;
        ListView lvPst;
        CheckBox chkChrome, chkEdge, chkFirefox;
        readonly Dictionary<string, HashSet<string>> folderChecks = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> rootChecks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> manualPsts = new List<string>();
        readonly Dictionary<string, bool> pstSecim = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool loading;
        string hazirKullanicilar = null;

        Panel YB2()
        {
            var p = YeniSayfa("Ne yedeklensin?", "Bölümleri seç. Ayrıntı ile içini düzenleyebilirsin. Boyutlar arka planda hesaplanır.");
            flowNe = new FlowLayoutPanel { Left = 0, Top = 60, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            p.Controls.Add(flowNe);

            clbFolders = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            clbFolders.ItemCheck += (s, e) =>
            {
                if (loading) return;
                var fi = (FolderItem)clbFolders.Items[e.Index];
                if (e.NewValue == CheckState.Checked) folderChecks[fi.User].Add(fi.Rel); else folderChecks[fi.User].Remove(fi.Rel);
                BeginInvoke((Action)ToplamGuncelle);
            };
            bKlasor = new BolumKutusu("Kullanıcı klasörleri", "Masaüstü, Belgeler, İndirilenler, Resimler… (AppData hariç)", clbFolders, 200);

            var pstPanel = new Panel();
            lvPst = new ListView { View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill };
            lvPst.Columns.Add("Tür", 50); lvPst.Columns.Add("Dosya", 180); lvPst.Columns.Add("Konum", 330);
            lvPst.Columns.Add("Boyut", 80, HorizontalAlignment.Right); lvPst.Columns.Add("Durum", 120);
            lvPst.ItemCheck += (s, e) =>
            {
                var pi = lvPst.Items[e.Index].Tag as PstItem;
                if (pi != null && pi.IsOst) e.NewValue = CheckState.Unchecked;
            };
            lvPst.ItemChecked += (s, e) =>
            {
                var pi = e.Item.Tag as PstItem;
                if (pi == null || pi.IsOst) return;
                if (e.Item.SubItems.Count > 4) e.Item.SubItems[4].Text = e.Item.Checked ? "Yedeklenecek" : "Yedeklenmeyecek";
                if (!loading) { pstSecim[pi.Path] = e.Item.Checked; BeginInvoke((Action)ToplamGuncelle); }
            };
            var pstAlt = new Panel { Dock = DockStyle.Bottom, Height = 36 };
            var btnAdd = new Button { Text = "PST ekle...", Left = 0, Top = 6, Width = 110, Height = 28 };
            btnAdd.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Outlook veri dosyası (*.pst)|*.pst", Multiselect = true, Title = "PST seç" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    foreach (var f in d.FileNames) if (!manualPsts.Contains(f, StringComparer.OrdinalIgnoreCase)) manualPsts.Add(f);
                    ScanPst();
                }
            };
            pstAlt.Controls.Add(btnAdd);
            pstAlt.Controls.Add(new Label { Text = "Taranan: Belgeler, Masaüstü, OneDrive, AppData\\Local ve Roaming\\Microsoft\\Outlook. OST yedeklenmez.", Left = 120, Top = 12, AutoSize = true, Tag = "soluk" });
            pstPanel.Controls.Add(lvPst); pstPanel.Controls.Add(pstAlt);
            bPst = new BolumKutusu("Outlook PST dosyaları", "Bulunan PST'ler konumlarıyla; yedeklenmeyecek olanın işaretini kaldır", pstPanel, 200);

            var brPanel = new Panel();
            chkChrome = new CheckBox { Text = "Chrome", Left = 0, Top = 6, Width = 220, Checked = true };
            chkEdge = new CheckBox { Text = "Edge", Left = 230, Top = 6, Width = 220, Checked = true };
            chkFirefox = new CheckBox { Text = "Firefox", Left = 460, Top = 6, Width = 220, Checked = true };
            foreach (var c in new[] { chkChrome, chkEdge, chkFirefox }) c.CheckedChanged += (s, e) => ToplamGuncelle();
            brPanel.Controls.AddRange(new Control[] { chkChrome, chkEdge, chkFirefox,
                new Label { Text = "Yer imleri, eklentiler, ayarlar alınır; geçmiş ve önbellek alınmaz. Chrome/Edge şifreleri format sonrası açılmaz, Firefox şifreleri gelir.", Left = 0, Top = 36, AutoSize = true, Tag = "soluk" } });
            bTarayici = new BolumKutusu("Tarayıcılar", "Chrome, Edge, Firefox profilleri", brPanel, 62);

            clbRoot = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            clbRoot.ItemCheck += (s, e) =>
            {
                if (loading) return;
                var ri = (RootItem)clbRoot.Items[e.Index];
                if (e.NewValue == CheckState.Checked) rootChecks.Add(ri.Name); else rootChecks.Remove(ri.Name);
                BeginInvoke((Action)ToplamGuncelle);
            };
            bKok = new BolumKutusu("C:\\ ana dizin klasörleri", "Sistem dışı klasörler; yedekte ayrı bölümde tutulur", clbRoot, 150);

            bool mpv = File.Exists(mailpvPath) && !Util.IsPE;
            bMail = new BolumKutusu("Mail hesapları (Mail PassView)",
                Util.IsPE ? "PE'de alınamaz" : mpv ? "Hesaplar ve şifreler metin dosyası olarak alınır (oturum açmış kullanıcının)" : "mailpv.exe programın yanında yok",
                null, 0);
            bMail.Chk.Checked = mpv; bMail.Chk.Enabled = mpv;

            bool yaz = Sistem.YaziciYedeklenir;
            bYazici = new BolumKutusu("Yazıcılar", yaz ? "Kurulu yazıcılar, sürücüleri ve portlarıyla alınır" : Util.IsPE ? "PE'de alınamaz; listesi aşağıdaki PC bilgilerine yazılır" : "Bu Windows sürümünde yazıcı yedekleme yok; listesi PC bilgilerine yazılır", null, 0);
            bYazici.Chk.Checked = yaz; bYazici.Chk.Enabled = yaz;
            bPc = new BolumKutusu("Ağ sürücüleri, Wi-Fi ve anahtarlar", Util.IsPE ? "Ağ sürücüsü adresleri, Windows anahtarı, yazıcı listesi (Wi-Fi PE'de alınamaz)" : "Ağ sürücüsü adresleri, Wi-Fi şifreleri, Windows / Office / BitLocker anahtarları", null, 0);

            var ks = new Panel();
            chkImza = new CheckBox { Text = "Outlook imzaları ve otomatik tamamlama", Left = 0, Top = 6, Width = 310, Checked = true };
            chkNot = new CheckBox { Text = "Yapışkan Notlar", Left = 320, Top = 6, Width = 150, Checked = true };
            chkDuzen = new CheckBox { Text = "Masaüstü simge konumları", Left = 480, Top = 6, Width = 250, Checked = true };
            ks.Controls.Add(chkDuzen); ks.Controls.Add(chkImza); ks.Controls.Add(chkNot);
            bKisisel = new BolumKutusu("Outlook imzaları, notlar ve masaüstü düzeni", "İmzalar, otomatik tamamlama listesi, Yapışkan Notlar ve simgelerin konumu", ks, 36);

            var sq = new Panel();
            clbSql = new CheckedListBox { CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill };
            clbSql.ItemCheck += (s, e) =>
            {
                if (((SqlSec)clbSql.Items[e.Index]).Kapali) e.NewValue = CheckState.Unchecked;
                if (!loading) BeginInvoke((Action)ToplamGuncelle);
            };
            var sqAlt = new Panel { Dock = DockStyle.Bottom, Height = 66 };
            sqAlt.Controls.Add(new Label { Text = "SQL kullanıcısı", Left = 0, Top = 11, AutoSize = true });
            txtSa = new TextBox { Text = "sa", Left = 104, Top = 8, Width = 110, BorderStyle = BorderStyle.FixedSingle };
            sqAlt.Controls.Add(new Label { Text = "Şifre", Left = 228, Top = 11, AutoSize = true });
            txtSaSifre = new TextBox { Left = 268, Top = 8, Width = 150, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = true };
            btnSql = new Button { Text = "Bağlan", Left = 430, Top = 5, Width = 100, Height = 28 };
            btnSql.Click += (s, e) => { Sql.Kullanici = txtSaSifre.Text == "" ? "" : txtSa.Text.Trim(); Sql.Sifre = txtSaSifre.Text; SqlOku(); };
            chkSqlDosya = new CheckBox { Text = "Şifre yoksa: SQL servisini kısa süre durdur, dosyaları (MDF/LDF) kopyala", Left = 0, Top = 40, Width = 620 };
            chkSqlDosya.CheckedChanged += (s, e) => SqlOku();
            sqAlt.Controls.AddRange(new Control[] { txtSa, txtSaSifre, btnSql, chkSqlDosya });
            sqAlt.Visible = !Util.IsPE;
            sq.Controls.Add(clbSql); sq.Controls.Add(sqAlt);
            bSql = new BolumKutusu("SQL Server veritabanları (Logo, Netsis, Mikro…)", "Aranıyor…", sq, 200);
            bSql.Chk.Checked = false; bSql.Chk.Enabled = false;

            lvProg = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lvProg.Columns.Add("Program", 380); lvProg.Columns.Add("Sürüm", 130); lvProg.Columns.Add("Yayıncı", 200);
            bProg = new BolumKutusu("Kurulu program listesi", "Okunuyor…", lvProg, 220);

            foreach (var b in new[] { bKlasor, bPst, bKisisel, bTarayici, bKok, bSql, bPc, bProg, bYazici, bMail })
            {
                flowNe.Controls.Add(b);
                b.Chk.CheckedChanged += (s, e) => ToplamGuncelle();
                b.Ac.LinkClicked += (s, e) => NeGenislik();
            }
            p.Resize += (s, e) => NeGenislik();
            return p;
        }

        void ProgOku()
        {
            progOkundu = true;
            int tur = pcTur;
            bProg.Aciklama.Text = "Okunuyor…"; lvProg.Items.Clear();
            var sel = Util.GetUsers().Select(u => new UserSel { Name = u, Profile = Util.ProfileOf(u) }).ToList();
            new Thread(() =>
            {
                SortedDictionary<string, string> l = null; string hata = null;
                try { l = Sistem.ProgramListe(sel); } catch (Exception ex) { hata = ex.Message; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (tur != pcTur) return;
                        if (l == null) { bProg.Aciklama.Text = "Okunamadı: " + hata; return; }
                        lvProg.BeginUpdate();
                        foreach (var x in l) { var d = x.Value.Split(new[] { '|' }, 2); lvProg.Items.Add(new ListViewItem(new[] { x.Key, d[0], d[1] }) { ForeColor = tema.Yazi }); }
                        lvProg.EndUpdate();
                        bProg.Aciklama.Text = l.Count + " program. Yalnızca listesi alınır, programların kendisi yedeklenmez";
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        }

        // SQL Server veritabanlarını arka planda listeler
        void SqlOku()
        {
            sqlOkundu = true;
            int tur = ++sqlTur;
            bool dosya = Util.IsPE || chkSqlDosya.Checked;
            sqlMesgul = true; btnSql.Enabled = false;
            bSql.Aciklama.Text = dosya ? "Veritabanı dosyaları aranıyor…" : "SQL Server aranıyor…";
            new Thread(() =>
            {
                var l = new List<SqlSec>(); var ornek = new List<SqlOrnek>(); string hata = null;
                try
                {
                    ornek = Sql.Ornekler();
                    foreach (var o in ornek) l.AddRange(Sql.Listele(o));
                    if (dosya && (Util.IsPE || ornek.Any(o => o.Hata != null))) l.AddRange(Sql.Dosyalar(ornek, () => tur != sqlTur || IsDisposed));
                }
                catch (Exception ex) { hata = ex.Message; }
                try { BeginInvoke((Action)(() => { if (tur == sqlTur) SqlDoldur(l, ornek, hata, dosya); })); } catch { }
            }) { IsBackground = true }.Start();
        }

        void SqlDoldur(List<SqlSec> l, List<SqlOrnek> ornek, string hata, bool dosya)
        {
            sqlMesgul = false; btnSql.Enabled = true;
            loading = true;
            clbSql.Items.Clear();
            foreach (var s in l) { int i = clbSql.Items.Add(s); clbSql.SetItemChecked(i, !s.Kapali); }
            loading = false;
            var giremedi = ornek.Where(o => o.Hata != null).ToList();
            bool var_ = l.Count > 0 || giremedi.Count > 0;
            bSql.Chk.Enabled = var_; bSql.Chk.Checked = l.Any(s => !s.Kapali);
            if (hata != null) bSql.Aciklama.Text = "Okunamadı: " + hata;
            else if (!var_) bSql.Aciklama.Text = Util.IsPE ? "Veritabanı dosyası (MDF) bulunamadı" : "Bu bilgisayarda SQL Server yok";
            else if (giremedi.Count > 0 && !dosya) bSql.Aciklama.Text = "⚠ " + string.Join(", ", giremedi.Select(o => o.Ad)) + ": giriş yapılamadı, Ayrıntı'dan sa şifresini yaz" + (l.Count > 0 ? "  (" + l.Count + " veritabanı bulundu)" : "");
            else bSql.Aciklama.Text = l.Count + (dosya ? " veritabanı dosyası, dosya kopyası olarak alınır" : " veritabanı, SQL yedeği (.bak) olarak alınır ve doğrulanır");
            if (giremedi.Count > 0 && !dosya) { bSql.Ayarla(true); NeGenislik(); }
            ToplamGuncelle();
        }

        List<SqlSec> SeciliSql() { return bSql.Chk.Checked && bSql.Chk.Enabled ? clbSql.CheckedItems.Cast<SqlSec>().ToList() : new List<SqlSec>(); }

        void NeGenislik()
        {
            var p = sYedek != null ? sYedek[1] : null;
            if (p == null) return;
            int w = Math.Max(600, p.ClientSize.Width - 24);
            foreach (BolumKutusu b in flowNe.Controls) b.Width = w;
        }

        void B2Hazirla()
        {
            NeGenislik();
            if (!sqlOkundu) SqlOku();
            if (!progOkundu) ProgOku();
            string anahtar = Util.WinDrive + "|" + string.Join("|", CheckedUsers());
            if (anahtar == hazirKullanicilar) { clbFolders.Refresh(); clbRoot.Refresh(); return; }
            hazirKullanicilar = anahtar;

            loading = true;
            clbFolders.Items.Clear();
            var odKullanici = new List<string>();
            foreach (var u in CheckedUsers())
            {
                EnsureFolders(u);
                var kl = KlasorListesi(u);
                var od = kl.Where(f => f.OneDrive && f.Canon != f.Rel).Select(f => f.Canon).ToList();
                if (od.Count > 0) odKullanici.Add(u + ": " + string.Join(", ", od.Select(c => { string tr; return TrNames.TryGetValue(c, out tr) ? tr : c; })));
                foreach (var f in kl)
                {
                    f.Boyut = BoyutYazi;
                    int i = clbFolders.Items.Add(f);
                    if (folderChecks[u].Contains(f.Rel)) clbFolders.SetItemChecked(i, true);
                }
            }
            oneDriveBilgi = odKullanici.Count == 0 ? null : "OneDrive açık (" + string.Join("; ", odKullanici) + " OneDrive'da) — geri yüklerken normal klasörlere konur";
            clbRoot.Items.Clear();
            foreach (var r in Util.GetRootFolders(Util.WinDrive))
            {
                int i = clbRoot.Items.Add(new RootItem { Name = r, Boyut = BoyutYazi });
                if (rootChecks.Contains(r)) clbRoot.SetItemChecked(i, true);
            }
            loading = false;
            bKok.Chk.Text = Util.WinDrive + " ana dizin klasörleri";
            KlasorAciklama();
            ScanPst();
            BoyutlariHesapla();
        }

        void EnsureFolders(string user)
        {
            if (folderChecks.ContainsKey(user)) return;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in KlasorListesi(user))
                if (DefaultFolders.Contains(f.Canon, StringComparer.OrdinalIgnoreCase) || f.OneDrive) set.Add(f.Rel);
            folderChecks[user] = set;
        }

        // Kullanıcının klasörleri; OneDrive'a taşınmış Masaüstü/Belgeler/Resimler normal adlarıyla gösterilir
        static List<FolderItem> KlasorListesi(string user)
        {
            var list = new List<FolderItem>();
            string prof = Util.ProfileOf(user);
            DirectoryInfo[] dirs;
            try { dirs = new DirectoryInfo(prof).GetDirectories(); } catch { return list; }
            foreach (var d in dirs.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (Util.IsLinkDir(d)) continue;
                if ((d.Attributes & FileAttributes.Hidden) != 0) continue;
                if (d.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                if (Util.OneDriveAdi(d.Name))
                {
                    var haric = new List<string>();
                    DirectoryInfo[] subs;
                    try { subs = d.GetDirectories(); } catch { subs = new DirectoryInfo[0]; }
                    foreach (var sd in subs.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        string canon = Util.BilinenKlasor(sd.Name);
                        if (canon == null) continue;
                        haric.Add(sd.Name);
                        string tr;
                        list.Add(new FolderItem { User = user, Rel = d.Name + "\\" + sd.Name, Canon = canon, OneDrive = true,
                            Etiket = (TrNames.TryGetValue(canon, out tr) ? tr : canon) + "  (OneDrive'da: " + d.Name + "\\" + sd.Name + ")" });
                    }
                    list.Add(new FolderItem { User = user, Rel = d.Name, Canon = d.Name, OneDrive = true, Haric = haric,
                        Etiket = d.Name + "  (OneDrive'daki diğer dosyalar)" });
                    continue;
                }
                string t;
                list.Add(new FolderItem { User = user, Rel = d.Name, Canon = d.Name, Etiket = TrNames.TryGetValue(d.Name, out t) ? d.Name + " (" + t + ")" : d.Name });
            }
            return list;
        }

        void ScanPst()
        {
            var found = new List<PstItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (var u in CheckedUsers())
                {
                    string prof = Util.ProfileOf(u);
                    var roots = new List<string>
                    {
                        Path.Combine(prof, "Documents"), Path.Combine(prof, "Desktop"),
                        Path.Combine(prof, @"AppData\Local\Microsoft\Outlook"), Path.Combine(prof, @"AppData\Roaming\Microsoft\Outlook")
                    };
                    try { roots.AddRange(Directory.GetDirectories(prof, "OneDrive*")); } catch { }
                    foreach (var r in roots)
                    {
                        if (!Directory.Exists(r)) continue;
                        foreach (var f in Util.EnumFiles(r, null, null))
                        {
                            string ext = f.Extension.ToLowerInvariant();
                            if (ext != ".pst" && ext != ".ost") continue;
                            if (!seen.Add(f.FullName)) continue;
                            found.Add(new PstItem { Path = f.FullName, IsOst = ext == ".ost", Size = f.Length });
                        }
                    }
                }
                foreach (var m in manualPsts)
                    if (File.Exists(m) && seen.Add(m)) found.Add(new PstItem { Path = m, Manual = true, Size = new FileInfo(m).Length });
            }
            finally { Cursor = Cursors.Default; }

            loading = true;
            lvPst.BeginUpdate();
            lvPst.Items.Clear();
            foreach (var pi in found.OrderBy(x => x.IsOst).ThenBy(x => x.Path))
            {
                var it = new ListViewItem(new[] { pi.IsOst ? "OST" : "PST", Path.GetFileName(pi.Path), Path.GetDirectoryName(pi.Path), Util.FormatSize(pi.Size), pi.IsOst ? "OST – yedeklenmez" : "Yedeklenecek" }) { Tag = pi };
                it.ForeColor = pi.IsOst ? tema.Soluk : tema.Yazi;
                lvPst.Items.Add(it);
                bool sec;
                if (!pi.IsOst) it.Checked = !pstSecim.TryGetValue(pi.Path, out sec) || sec;
            }
            lvPst.EndUpdate();
            loading = false;
            int pstSay = found.Count(x => !x.IsOst), ostSay = found.Count(x => x.IsOst);
            bPst.Aciklama.Text = found.Count == 0 ? "PST bulunamadı (Ayrıntı'dan elle eklenebilir)" : pstSay + " PST" + (ostSay > 0 ? ", " + ostSay + " OST (yedeklenmez)" : "") + " bulundu";
            ToplamGuncelle();
        }

        // ---- Boyut hesabı (arka planda) ----
        readonly ConcurrentDictionary<string, Util.Boyut> boyutlar = new ConcurrentDictionary<string, Util.Boyut>();
        string oneDriveBilgi;
        volatile bool boyutIptal;
        Thread boyutThread;

        string BoyutYazi(string key)
        {
            Util.Boyut v;
            if (!boyutlar.TryGetValue(key, out v)) return "…";
            return Util.FormatSize(v.Toplam) + (v.BulutAdet > 0 ? "   (+ bulutta " + v.BulutAdet + " dosya, " + Util.FormatSize(v.BulutBoyut) + " — alınmaz)" : "");
        }

        void KlasorAciklama()
        {
            if (CheckedUsers().Count == 0) { bKlasor.Aciklama.Text = "Kullanıcı seçilmedi"; return; }
            bool eksik; long ba, bb;
            SeciliBulut(out ba, out bb, out eksik);
            string t = oneDriveBilgi ?? "Masaüstü, Belgeler, İndirilenler, Resimler… (AppData hariç)";
            if (ba > 0) t += "   ·   Bulutta, indirilmemiş " + ba + " dosya (" + Util.FormatSize(bb) + ") alınmayacak";
            bKlasor.Aciklama.Text = t;
            bKlasor.Aciklama.ForeColor = ba > 0 ? tema.Hata : tema.Soluk;
        }

        void SeciliBulut(out long adet, out long boyut, out bool eksik)
        {
            adet = boyut = 0; eksik = false;
            if (!bKlasor.Chk.Checked) return;
            foreach (var u in CheckedUsers())
            {
                HashSet<string> set;
                if (!folderChecks.TryGetValue(u, out set)) continue;
                foreach (var f in set)
                {
                    Util.Boyut v;
                    if (boyutlar.TryGetValue("F|" + u + "|" + f, out v)) { adet += v.BulutAdet; boyut += v.BulutBoyut; } else eksik = true;
                }
            }
        }

        void BoyutlariHesapla()
        {
            boyutIptal = true;
            if (boyutThread != null) boyutThread.Join(2000);
            boyutIptal = false;
            var isler = new List<KeyValuePair<string, Func<Util.Boyut>>>();
            foreach (var u in CheckedUsers())
            {
                string prof = Util.ProfileOf(u);
                foreach (var f in KlasorListesi(u))
                {
                    string dir = Path.Combine(prof, f.Rel);
                    var haric = new HashSet<string>(f.Haric.Select(h => Path.Combine(dir, h)), StringComparer.OrdinalIgnoreCase);
                    Func<DirectoryInfo, bool> skip = haric.Count > 0 ? (Func<DirectoryInfo, bool>)(d => haric.Contains(d.FullName)) : null;
                    isler.Add(new KeyValuePair<string, Func<Util.Boyut>>("F|" + u + "|" + f.Rel, () => Util.DirSize(dir, skip, null, () => boyutIptal)));
                }
                foreach (var br in new[] { "Chrome", "Edge", "Firefox" })
                {
                    string rel = br == "Chrome" ? Paths.Chrome : br == "Edge" ? Paths.Edge : Paths.Firefox;
                    string dir = Path.Combine(prof, rel);
                    isler.Add(new KeyValuePair<string, Func<Util.Boyut>>("B|" + u + "|" + br, () => Util.DirSize(dir, BrowserSkip.Skip, BrowserSkip.SkipFile, () => boyutIptal)));
                }
            }
            foreach (var r in Util.GetRootFolders(Util.WinDrive))
            {
                string dir = Path.Combine(Util.WinDrive, r);
                isler.Add(new KeyValuePair<string, Func<Util.Boyut>>("R|" + r, () => Util.DirSize(dir, null, null, () => boyutIptal)));
            }
            isler = isler.OrderBy(k => BoyutSecili(k.Key) ? 0 : 1).ToList();
            boyutThread = new Thread(() =>
            {
                var sw = Stopwatch.StartNew();
                foreach (var k in isler)
                {
                    if (boyutIptal) return;
                    if (boyutlar.ContainsKey(k.Key)) continue;
                    Util.Boyut v = new Util.Boyut();
                    try { v = k.Value(); } catch { }
                    if (boyutIptal) return;
                    boyutlar[k.Key] = v;
                    if (sw.ElapsedMilliseconds > 400) { sw.Restart(); try { BeginInvoke((Action)BoyutYenile); } catch { } }
                }
                try { BeginInvoke((Action)BoyutYenile); } catch { }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            boyutThread.Start();
        }

        bool BoyutSecili(string key)
        {
            var a = key.Split('|');
            if (a[0] == "F") { HashSet<string> s; return folderChecks.TryGetValue(a[1], out s) && s.Contains(a[2]); }
            if (a[0] == "R") return rootChecks.Contains(a[1]);
            return a[0] == "B";
        }

        void BoyutYenile()
        {
            clbFolders.Refresh();
            clbRoot.Refresh();
            ToplamGuncelle();
            KlasorAciklama();
        }

        long SecimBoyutu(out bool eksik, out long klasor, out long pst, out long tarayici, out long kok)
        {
            eksik = false; klasor = pst = tarayici = kok = 0;
            Util.Boyut v;
            if (bKlasor.Chk.Checked)
                foreach (var u in CheckedUsers())
                {
                    HashSet<string> set;
                    if (!folderChecks.TryGetValue(u, out set)) continue;
                    foreach (var f in set) { if (boyutlar.TryGetValue("F|" + u + "|" + f, out v)) klasor += v.Toplam; else eksik = true; }
                }
            if (bPst.Chk.Checked)
                foreach (ListViewItem it in lvPst.Items) { var pi = (PstItem)it.Tag; if (!pi.IsOst && it.Checked) pst += pi.Size; }
            if (bTarayici.Chk.Checked)
                foreach (var u in CheckedUsers())
                    foreach (var br in new[] { "Chrome", "Edge", "Firefox" })
                    {
                        bool on = br == "Chrome" ? chkChrome.Checked : br == "Edge" ? chkEdge.Checked : chkFirefox.Checked;
                        if (!on) continue;
                        if (boyutlar.TryGetValue("B|" + u + "|" + br, out v)) tarayici += v.Toplam; else eksik = true;
                    }
            if (bKok.Chk.Checked)
                foreach (var r in rootChecks) { if (boyutlar.TryGetValue("R|" + r, out v)) kok += v.Toplam; else eksik = true; }
            return klasor + pst + tarayici + kok + SeciliSql().Sum(s => s.Boyut);
        }

        void ToplamGuncelle()
        {
            if (bKlasor == null) return;
            bool eksik; long k, p, t, r;
            long top = SecimBoyutu(out eksik, out k, out p, out t, out r);
            bKlasor.Boyut.Text = bKlasor.Chk.Checked ? Util.FormatSize(k) : "—";
            bPst.Boyut.Text = bPst.Chk.Checked ? Util.FormatSize(p) : "—";
            bTarayici.Boyut.Text = bTarayici.Chk.Checked ? Util.FormatSize(t) : "—";
            bKok.Boyut.Text = bKok.Chk.Checked ? (rootChecks.Count == 0 ? "seçilmedi" : Util.FormatSize(r)) : "—";
            bMail.Boyut.Text = bMail.Chk.Checked ? "✓" : "—";
            bYazici.Boyut.Text = bYazici.Chk.Checked ? "✓" : "—";
            bSql.Boyut.Text = bSql.Chk.Checked ? Util.FormatSize(SeciliSql().Sum(s => s.Boyut)) : "—";
            bKisisel.Boyut.Text = bKisisel.Chk.Checked ? "✓" : "—";
            bProg.Boyut.Text = bProg.Chk.Checked ? "✓" : "—";
            bPc.Boyut.Text = bPc.Chk.Checked ? "✓" : "—";
            long dummy;
            chkChrome.Text = "Chrome  " + BrToplam("Chrome", out dummy);
            chkEdge.Text = "Edge  " + BrToplam("Edge", out dummy);
            chkFirefox.Text = "Firefox  " + BrToplam("Firefox", out dummy);
            lblToplam.Text = "Seçilen: " + Util.FormatSize(top) + (eksik ? "  (hesaplanıyor…)" : "");
            lblToplam.ForeColor = tema.Yazi;
            if (mod == Mod.Yedek && adim == 2) BosAlanGuncelle();
        }

        string BrToplam(string br, out long top)
        {
            top = 0; bool eksik = false;
            var users = CheckedUsers();
            if (users.Count == 0) return "";
            foreach (var u in users) { Util.Boyut v; if (boyutlar.TryGetValue("B|" + u + "|" + br, out v)) top += v.Toplam; else eksik = true; }
            return eksik ? "…" : Util.FormatSize(top);
        }

        bool B2Dogrula()
        {
            if (sqlMesgul && MessageBox.Show(this, "Veritabanları hâlâ aranıyor. Beklemeden devam edersen yedeğe girmezler.\n\nYine de devam edilsin mi?", "Veritabanları", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            if (!sqlMesgul && bSql.Aciklama.Text.StartsWith("⚠") && MessageBox.Show(this, "SQL Server'a giriş yapılamadı, veritabanları YEDEKLENMEYECEK.\n\nMuhasebe programı varsa verileri burada olabilir.\n\nYine de devam edilsin mi?", "Veritabanları", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            var users = CheckedUsers();
            bool herhangi = (bKlasor.Chk.Checked && folderChecks.Where(kv => users.Contains(kv.Key)).Any(kv => kv.Value.Count > 0))
                || (bPst.Chk.Checked && lvPst.Items.Cast<ListViewItem>().Any(i => i.Checked))
                || (bTarayici.Chk.Checked && users.Count > 0 && (chkChrome.Checked || chkEdge.Checked || chkFirefox.Checked))
                || (bKok.Chk.Checked && rootChecks.Count > 0)
                || (bMail.Chk.Checked && bMail.Chk.Enabled) || bYazici.Chk.Checked || bPc.Chk.Checked || bProg.Chk.Checked || SeciliSql().Count > 0 || (bKisisel.Chk.Checked && users.Count > 0 && (chkImza.Checked || chkNot.Checked || chkDuzen.Checked));
            if (!herhangi) { MessageBox.Show(this, "Yedeklenecek bir şey seçilmedi.", "Ne yedeklensin"); return false; }
            return true;
        }

        // ================= YEDEK: 3 NEREYE =================
        TextBox txtHedefKlasor, txtDosyaAdi;
        Label lblBos;
        CheckBox chkKapat;
        bool hedefElle, adElle, hedefYaziliyor;

        Panel YB3()
        {
            var p = YeniSayfa("Nereye kaydedilsin?", "Yedek tek bir ZIP dosyası olur. Çift tıklayınca Windows'ta açılır.");
            Lbl(p, "Yedek klasörü", 0, 66, true);
            txtHedefKlasor = new TextBox { Left = 0, Top = 90, Width = 600, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
            var btnGoz = new Button { Text = "Gözat...", Left = 610, Top = 88, Width = 110, Height = 30 };
            btnGoz.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { Description = "Yedeğin kaydedileceği klasör", ShowNewFolderButton = true })
                {
                    try { if (Directory.Exists(txtHedefKlasor.Text)) d.SelectedPath = txtHedefKlasor.Text; } catch { }
                    if (d.ShowDialog(this) == DialogResult.OK) { txtHedefKlasor.Text = d.SelectedPath; hedefElle = true; }
                }
            };
            Lbl(p, "Dosya adı", 0, 132, true);
            txtDosyaAdi = new TextBox { Left = 0, Top = 156, Width = 600, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
            txtHedefKlasor.TextChanged += (s, e) => { if (!hedefYaziliyor) hedefElle = true; BosAlanGuncelle(); };
            txtDosyaAdi.TextChanged += (s, e) => { if (!hedefYaziliyor) adElle = true; };
            lblPcDisk = new Label { Text = "Diskler okunuyor…", Left = 0, Top = 194, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            lvDisk = new ListView { Left = 0, Top = 218, Width = 860, Height = 112, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.FixedSingle, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lvDisk.Columns.Add("Sürücü", 150); lvDisk.Columns.Add("Fiziksel disk", 270); lvDisk.Columns.Add("Tür", 60); lvDisk.Columns.Add("Boş / Toplam", 160); lvDisk.Columns.Add("Durum", 215);
            lvDisk.Click += (s, e) =>
            {
                if (lvDisk.SelectedItems.Count == 0) return;
                var d = (SurucuBilgi)lvDisk.SelectedItems[0].Tag;
                if (d.Kilitli) { MessageBox.Show(this, d.Harf + " BitLocker ile kilitli, önce kilidini aç.", "Nereye"); return; }
                txtHedefKlasor.Text = AltKlasor(Path.Combine(d.Harf, "Yedekler"));
            };
            p.Controls.Add(lblPcDisk); p.Controls.Add(lvDisk);
            p.Resize += (s, e) => lvDisk.Width = Math.Max(600, p.ClientSize.Width - 24);
            lblBos = new Label { Left = 0, Top = 338, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            chkKapat = new CheckBox { Text = "Yedek bitince bilgisayarı kapat (1 dakika geri sayımla, iptal edilebilir)", Left = 0, Top = 386, AutoSize = true };
            p.Controls.AddRange(new Control[] { txtHedefKlasor, btnGoz, txtDosyaAdi, lblBos, chkKapat });
            Lbl(p, "Yarım kalmış bir yedeği seçersen kaldığı yerden devam edilir.", 0, 412, false, "soluk");
            return p;
        }

        // ----- fiziksel diskler ve BitLocker uyarısı -----
        ListView lvDisk;
        Label lblPcDisk, lblUyari;
        List<SurucuBilgi> diskler = new List<SurucuBilgi>();
        SurucuBilgi WinDisk { get { return Disk.Bul(diskler, Util.WinDrive); } }

        static string DiskYazi(SurucuBilgi d)
        {
            if (d.Ag) return "Ağ sürücüsü";
            return (d.Diskler.Count == 0 ? "?" : "Disk " + string.Join("+", d.Diskler)) + (d.Model != "" ? " · " + d.Model : "") + (d.Usb ? " (USB)" : "") + (d.Stil != "" ? " · " + d.Stil : "");
        }

        void DiskleriOku()
        {
            new Thread(() =>
            {
                List<SurucuBilgi> l;
                try { l = Disk.Liste(); } catch { l = new List<SurucuBilgi>(); }
                try { BeginInvoke((Action)(() => { diskler = l; DiskDoldur(); })); } catch { }
            }) { IsBackground = true }.Start();
        }

        void DiskDoldur()
        {
            var w = WinDisk;
            lblPcDisk.Text = "Bu bilgisayar:  " + Disk.AcilisYazi(w) + (w != null && w.Diskler.Count > 0 ? "   —   Windows " + DiskYazi(w) + " üzerinde" : "") + (w == null || !w.BitLockerOkundu ? "   (BitLocker durumu okunamadı)" : "");
            lvDisk.Items.Clear();
            foreach (var d in diskler)
            {
                bool ayni = Disk.AyniDisk(d, w);
                string durum = d.Kilitli ? "BitLocker, kilitli" : d == w ? "Windows diski, seçme" : ayni ? "Windows ile aynı disk, seçme" : !d.Ag && (d.Diskler.Count == 0 || w == null || w.Diskler.Count == 0) ? "Diski okunamadı, kontrol et" : "Uygun";
                if (d.BitLocker && !d.Kilitli) durum += " (BitLocker)";
                var it = new ListViewItem(new[] { d.Harf.TrimEnd('\\') + (d.Etiket != "" ? "  " + d.Etiket : ""), d.Ag ? "Ağ sürücüsü" : DiskYazi(new SurucuBilgi { Diskler = d.Diskler, Model = d.Model, Usb = d.Usb }), d.Stil,
                    d.Toplam < 0 ? "—" : Util.FormatSize(d.Bos) + " / " + Util.FormatSize(d.Toplam), durum }) { Tag = d };
                lvDisk.Items.Add(it);
            }
            DiskRenk();
            var bl = diskler.Where(d => d.BitLocker && (d == w || Disk.AyniDisk(d, w))).Select(d => d.Harf.TrimEnd('\\')).ToList();
            lblUyari.Text = "⚠  DİKKAT: Bu PC'de BitLocker aktif (" + string.Join(", ", bl) + "). Aynı fiziksel diske yedekleme! Harici disk ya da NAS seç.";
            bitlockerVar = bl.Count > 0;
            UyariGoster();
            if (!hedefElle) { hedefYaziliyor = true; txtHedefKlasor.Text = AltKlasor(VarsayilanKlasor()); hedefYaziliyor = false; }
            BosAlanGuncelle();
        }

        bool bitlockerVar;
        void UyariGoster() { if (lblUyari != null) lblUyari.Visible = bitlockerVar && mod != Mod.Geri; }

        void DiskRenk()
        {
            if (lvDisk == null) return;
            foreach (ListViewItem it in lvDisk.Items)
            {
                var d = (SurucuBilgi)it.Tag;
                it.ForeColor = d.Kilitli || Disk.AyniDisk(d, WinDisk) ? tema.Hata : tema.Yazi;
            }
        }

        string[] FirmaKisi { get { return new[] { Util.DosyaAdi(txtMusteri.Text), Util.DosyaAdi(txtKisi.Text) }.Where(x => x.Length > 0).ToArray(); } }
        string AltKlasor(string kok) { return kok == "" ? "" : Path.Combine(new[] { kok }.Concat(FirmaKisi).ToArray()); }

        void B3Hazirla()
        {
            hedefYaziliyor = true;
            if (!hedefElle || string.IsNullOrWhiteSpace(txtHedefKlasor.Text))
                txtHedefKlasor.Text = AltKlasor(VarsayilanKlasor());
            if (!adElle || string.IsNullOrWhiteSpace(txtDosyaAdi.Text))
            {
                string pc = Util.IsPE ? (CheckedUsers().FirstOrDefault() ?? "PE") : Environment.MachineName;
                txtDosyaAdi.Text = (FirmaKisi.Length > 0 ? string.Join("_", FirmaKisi) : pc) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".zip";
            }
            hedefYaziliyor = false;
            BosAlanGuncelle();
            DiskleriOku();
        }

        void BosAlanGuncelle()
        {
            if (lblBos == null || bKlasor == null) return;
            bool eksik; long k, p, t, r;
            long gerek = SecimBoyutu(out eksik, out k, out p, out t, out r);
            if (txtHedefKlasor.Text.Trim() == "") { lblBos.ForeColor = tema.Hata; lblBos.Text = "⚠ Yedek yeri seç: harici disk tak ya da Gözat ile NAS seç."; return; }
            long bos = Util.BosAlan(txtHedefKlasor.Text);
            string s = "Hedefte boş alan: " + (bos < 0 ? "bilinmiyor" : Util.FormatSize(bos)) + "     Seçilen: " + Util.FormatSize(gerek) + (eksik ? " (hesaplanıyor…)" : "");
            if (bos >= 0 && bos < gerek) { s += "  — yer yetmeyebilir!"; lblBos.ForeColor = tema.Hata; }
            else lblBos.ForeColor = bos >= 0 ? tema.Basari : tema.Soluk;
            if (GeciciMi(txtHedefKlasor.Text.Trim())) { s += "\n⚠ Burası geçici klasör, içindekiler silinir. Başka yer seç."; lblBos.ForeColor = tema.Hata; }
            else if (Disk.AyniDisk(Disk.Bul(diskler, txtHedefKlasor.Text.Trim()), WinDisk)) { s += "\n⚠ Seçilen yer Windows ile aynı fiziksel diskte. Disk silinirse yedek de gider."; lblBos.ForeColor = tema.Hata; }
            lblBos.Text = s;
        }

        string HedefYol()
        {
            string ad = txtDosyaAdi.Text.Trim();
            if (!ad.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ad += ".zip";
            return Path.Combine(txtHedefKlasor.Text.Trim(), ad);
        }

        bool B3Dogrula()
        {
            if (string.IsNullOrWhiteSpace(txtHedefKlasor.Text) || string.IsNullOrWhiteSpace(txtDosyaAdi.Text)) { MessageBox.Show(this, "Klasör ve dosya adını yaz.", "Nereye"); return false; }
            string target;
            try { target = Path.GetFullPath(HedefYol()); } catch { MessageBox.Show(this, "Geçersiz yol.", "Nereye"); return false; }
            if (GeciciMi(target)) { MessageBox.Show(this, "Burası geçici klasör, yedek silinir. Başka bir yer seç.", "Nereye", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
            if (File.Exists(target))
            {
                var plan = BackupEngine.ReadPlanIfIncomplete(target);
                if (plan != null)
                {
                    var r = MessageBox.Show(this, "Bu dosya yarım kalmış bir yedek.\n\nEvet: kaldığı yerden devam et (önceki seçimlerle)\nHayır: sil, baştan al", "Yarım yedek", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return false;
                    if (r == DialogResult.Yes) { YedekCalistir(plan, true, chkKapat.Checked); return false; }
                }
                else if (MessageBox.Show(this, "Bu isimde dosya var, üzerine yazılsın mı?\n" + target, "Nereye", MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
            }
            if ((target.StartsWith(Util.WinDrive, StringComparison.OrdinalIgnoreCase) || Disk.AyniDisk(Disk.Bul(diskler, target), WinDisk)) &&
                MessageBox.Show(this, "Yedek, Windows ile AYNI FİZİKSEL DİSKE kaydediliyor." + (bitlockerVar ? "\nBu diskte BitLocker aktif." : "") + "\n\nDisk silinir ya da bölümleri kaldırılırsa yedek de gider. Harici disk veya NAS seç.\n\nYine de devam edilsin mi?", "Aynı fiziksel disk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            bool eksik; long k, p, t, rr;
            long gerek = SecimBoyutu(out eksik, out k, out p, out t, out rr);
            long bos = Util.BosAlan(txtHedefKlasor.Text);
            if (bos >= 0 && bos < gerek &&
                MessageBox.Show(this, "Hedefte boş alan (" + Util.FormatSize(bos) + ") seçilenden (" + Util.FormatSize(gerek) + ") az. Sıkıştırma ile sığabilir ama garanti değil.\n\nYine de devam edilsin mi?", "Boş alan", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            return true;
        }

        // ================= YEDEK: 4 ÖZET =================
        TextBox txtOzet;

        Panel YB4()
        {
            var p = YeniSayfa("Özet", "Kontrol et ve Başlat'a bas.");
            txtOzet = new TextBox { Left = 0, Top = 60, Width = 860, Height = 360, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f) };
            p.Controls.Add(txtOzet);
            p.Resize += (s, e) => { txtOzet.Width = Math.Max(500, p.ClientSize.Width - 4); txtOzet.Height = Math.Max(200, p.ClientSize.Height - 66); };
            return p;
        }

        BackupOptions SecenekleriTopla()
        {
            var users = CheckedUsers();
            var o = new BackupOptions
            {
                Chrome = bTarayici.Chk.Checked && chkChrome.Checked,
                Edge = bTarayici.Chk.Checked && chkEdge.Checked,
                Firefox = bTarayici.Chk.Checked && chkFirefox.Checked,
                Mail = bMail.Chk.Checked && bMail.Chk.Enabled, MailUser = Environment.UserName,
                Yazicilar = bYazici.Chk.Checked && bYazici.Chk.Enabled, PcBilgi = bPc.Chk.Checked, Programlar = bProg.Chk.Checked,
                Imzalar = bKisisel.Chk.Checked && chkImza.Checked, Notlar = bKisisel.Chk.Checked && chkNot.Checked, Duzen = bKisisel.Chk.Checked && chkDuzen.Checked,
                Veritabanlari = SeciliSql(), SqlServisDurdur = chkSqlDosya.Checked,
                Target = Path.GetFullPath(HedefYol()),
                Psts = bPst.Chk.Checked ? lvPst.Items.Cast<ListViewItem>().Where(i => i.Checked && !((PstItem)i.Tag).IsOst).Select(i => ((PstItem)i.Tag).Path).ToList() : new List<string>(),
                RootDrive = Util.WinDrive,
                RootFolders = bKok.Chk.Checked ? rootChecks.ToList() : new List<string>(),
                Computer = Util.IsPE ? "(PE) " + string.Join(",", users) : Environment.MachineName,
                Customer = txtMusteri.Text.Trim(), Kisi = txtKisi.Text.Trim()
            };
            foreach (var u in users)
            {
                EnsureFolders(u);
                var us = new UserSel { Name = u, Profile = Util.ProfileOf(u) };
                if (bKlasor.Chk.Checked)
                    foreach (var f in KlasorListesi(u).Where(f => folderChecks[u].Contains(f.Rel)))
                        us.Klasorler.Add(new KlasorSec { Rel = f.Rel, Canon = f.Canon, Haric = f.Haric });
                o.Users.Add(us);
            }
            return o;
        }

        void B4Hazirla()
        {
            var o = SecenekleriTopla();
            bool eksik; long k, p, t, r;
            long top = SecimBoyutu(out eksik, out k, out p, out t, out r);
            var sb = new StringBuilder();
            if (o.Customer.Length > 0) sb.AppendLine("Firma:  " + o.Customer);
            if (o.Kisi.Length > 0) sb.AppendLine("Kullanan kişi:  " + o.Kisi);
            sb.AppendLine("Kullanıcılar:  " + (o.Users.Count == 0 ? "—" : string.Join(", ", o.Users.Select(u => u.Name))));
            sb.AppendLine();
            if (o.Users.Any(u => u.Klasorler.Count > 0))
            {
                sb.AppendLine("Kullanıcı klasörleri  (" + Util.FormatSize(k) + ")");
                foreach (var u in o.Users.Where(u => u.Klasorler.Count > 0))
                    sb.AppendLine("   " + u.Name + ":  " + string.Join(", ", u.Klasorler.Select(f => { string tr; string ad = TrNames.TryGetValue(f.Canon, out tr) ? tr : f.Canon; return f.Rel != f.Canon ? ad + " (OneDrive)" : ad; })));
                long ba, bb; bool be;
                SeciliBulut(out ba, out bb, out be);
                if (ba > 0) sb.AppendLine("   Bulutta, indirilmemiş " + ba + " dosya (" + Util.FormatSize(bb) + ") alınmayacak — raporda listelenecek.");
            }
            if (o.Psts.Count > 0)
            {
                sb.AppendLine("Outlook PST  (" + Util.FormatSize(p) + ")");
                foreach (var x in o.Psts) sb.AppendLine("   " + x);
            }
            var br = new List<string>();
            if (o.Chrome) br.Add("Chrome");
            if (o.Edge) br.Add("Edge");
            if (o.Firefox) br.Add("Firefox");
            if (br.Count > 0 && o.Users.Count > 0) sb.AppendLine("Tarayıcılar  (" + Util.FormatSize(t) + "):  " + string.Join(", ", br));
            if (o.RootFolders.Count > 0) sb.AppendLine(o.RootDrive + " ana dizin klasörleri  (" + Util.FormatSize(r) + "):  " + string.Join(", ", o.RootFolders));
            sb.AppendLine("Mail hesapları:  " + (o.Mail ? "alınacak" : "alınmayacak"));
            if (o.Veritabanlari.Count > 0)
            {
                sb.AppendLine("SQL veritabanları  (" + Util.FormatSize(o.Veritabanlari.Sum(v => v.Boyut)) + "):");
                foreach (var v in o.Veritabanlari) sb.AppendLine("   " + v);
                if (o.Veritabanlari.Any(v => v.Dosya != null) && !Util.IsPE) sb.AppendLine("   ⚠ Kopyalama sırasında SQL servisi durur, sonra yeniden başlatılır.");
            }
            else if (bSql.Aciklama.Text.StartsWith("⚠")) sb.AppendLine("SQL veritabanları:  ⚠ ALINMAYACAK — SQL Server'a giriş yapılamadı");
            if (o.Imzalar || o.Notlar) sb.AppendLine("Outlook imzaları / Yapışkan Notlar:  alınacak");
            if (o.Duzen) sb.AppendLine("Masaüstü simge konumları:  alınacak");
            sb.AppendLine("Yazıcılar:  " + (o.Yazicilar ? "alınacak" : "alınmayacak"));
            sb.AppendLine("Kurulu program listesi:  " + (o.Programlar ? "alınacak" : "alınmayacak"));
            sb.AppendLine("Ağ sürücüleri, Wi-Fi, anahtarlar:  " + (o.PcBilgi ? "alınacak" : "alınmayacak"));
            sb.AppendLine();
            sb.AppendLine("Toplam (sıkıştırma öncesi):  " + Util.FormatSize(top) + (eksik ? "  (bazı boyutlar hâlâ hesaplanıyor)" : ""));
            sb.AppendLine("Yedek dosyası:  " + o.Target);
            var hd = Disk.Bul(diskler, o.Target);
            if (hd != null) sb.AppendLine("Hedef disk:  " + DiskYazi(hd) + (Disk.AyniDisk(hd, WinDisk) ? "   ⚠ WINDOWS İLE AYNI FİZİKSEL DİSK" : ""));
            sb.AppendLine("Rapor:  yedeğin yanına _rapor.txt olarak yazılır");
            sb.AppendLine("Bitince kapat:  " + (chkKapat.Checked ? "evet" : "hayır"));
            txtOzet.Text = sb.ToString();
            txtOzet.SelectionStart = 0;
        }

        bool AskClose(BackupOptions o)
        {
            if (Util.IsPE) return true;
            var procs = new List<string>();
            if (o.Psts.Count > 0 || o.Imzalar) procs.Add("outlook");
            if (o.Notlar) procs.Add("Microsoft.Notes");
            if (o.Chrome) procs.Add("chrome");
            if (o.Edge) procs.Add("msedge");
            if (o.Firefox) procs.Add("firefox");
            return Util.AskCloseApps(this, procs);
        }

        void YedekBaslat()
        {
            YedekCalistir(SecenekleriTopla(), false, chkKapat.Checked);
        }

        void YedekCalistir(BackupOptions o, bool resume, bool kapat)
        {
            if (!AskClose(o)) return;
            boyutIptal = true;
            var eng = new BackupEngine();
            IlerlemeBaslat("Yedek alınıyor", o.Target, kapat);
            RunEngine(eng, () => eng.Run(o, resume));
        }

        // ================= GERİ YÜKLE =================
        TextBox txtRFile;
        Label lblRInfo;
        DataGridView dgvUsers, dgvSecim, dgvPst, dgvRoot;
        CheckBox chkRMail, chkRKapat, chkRYazici, chkRWifi, chkRAg, chkRImza, chkRNot, chkRSql, chkRDuzen;
        ComboBox cmbRDrive;
        TextBox txtROzet;
        BackupManifest restoreManifest;
        List<string> restoreTargets = new List<string>();
        RestoreOptions geriSecenek;

        void GeriHazirla() { LoadRestoreTargets(); }

        Panel GB1()
        {
            var p = YeniSayfa("Hangi yedek geri yüklenecek?", "Yedek ZIP dosyasını seç.");
            txtRFile = new TextBox { Left = 0, Top = 66, Width = 600, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10.5f) };
            var btnOpen = new Button { Text = "Seç...", Left = 610, Top = 64, Width = 110, Height = 30 };
            btnOpen.Click += (s, e) => OpenBackup();
            lblRInfo = new Label { Left = 0, Top = 110, AutoSize = true, Font = new Font("Segoe UI", 10f) };
            p.Controls.AddRange(new Control[] { txtRFile, btnOpen, lblRInfo });
            return p;
        }

        Panel GB2()
        {
            var p = YeniSayfa("Kimin bilgisayarına?", "Yedekteki her kullanıcıyı bu bilgisayardaki bir kullanıcıyla eşle. Hedef kullanıcı en az bir kez oturum açmış olmalı.");
            int y = 64;
            if (Util.IsPE)
            {
                Lbl(p, "Windows sürücüsü", 0, y + 4, true);
                cmbRDrive = new ComboBox { Left = 160, Top = y, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
                foreach (var d in Util.FindWindowsDrives()) cmbRDrive.Items.Add(d);
                if (cmbRDrive.Items.Count == 0) cmbRDrive.Items.Add(Util.WinDrive);
                cmbRDrive.SelectedItem = Util.WinDrive;
                if (cmbRDrive.SelectedIndex < 0) cmbRDrive.SelectedIndex = 0;
                cmbRDrive.SelectedIndexChanged += (s, e) =>
                {
                    Util.WinDrive = (string)cmbRDrive.SelectedItem;
                    LoadRestoreTargets();
                    if (restoreManifest != null) KullaniciEsle();
                    hazirKullanicilar = null;
                    folderChecks.Clear(); rootChecks.Clear();
                    KullanicilariYukle();
                };
                p.Controls.Add(cmbRDrive);
                y += 44;
            }
            dgvUsers = MakeGrid(0, y, 700, 200);
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "src", HeaderText = "Yedekteki kullanıcı", ReadOnly = true, Width = 240 });
            dgvUsers.Columns.Add(new DataGridViewComboBoxColumn { Name = "dst", HeaderText = "Bu bilgisayardaki kullanıcı", Width = 260, FlatStyle = FlatStyle.Flat });
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "bilgi", HeaderText = "", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            dgvUsers.CurrentCellDirtyStateChanged += (s, e) => { if (dgvUsers.IsCurrentCellDirty) dgvUsers.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            dgvUsers.DataError += (s, e) => { e.ThrowException = false; };
            p.Controls.Add(dgvUsers);
            return p;
        }

        Panel GB3()
        {
            var p = YeniSayfa("Ne geri yüklensin?", "İstemediklerinin işaretini kaldır. Konacağı yerleri değiştirebilirsin.");
            Lbl(p, "Kullanıcılar", 0, 62, true);
            dgvSecim = MakeGrid(0, 86, 860, 110);
            dgvSecim.Columns.Add(new DataGridViewTextBoxColumn { Name = "u", HeaderText = "Kullanıcı (yedek → bu PC)", ReadOnly = true, Width = 260 });
            foreach (var c in new[] { "Dosyalar", "Chrome", "Edge", "Firefox" })
                dgvSecim.Columns.Add(new DataGridViewCheckBoxColumn { Name = c, HeaderText = c, Width = 80 });
            dgvSecim.Columns.Add(new DataGridViewTextBoxColumn { Name = "info", HeaderText = "Klasörler", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            Lbl(p, "Outlook PST — eski yerine konur (aynı isim varsa eskisi .eski olarak kenara alınır)", 0, 206, true);
            dgvPst = MakeGrid(0, 230, 860, 96);
            dgvPst.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "Koy", Width = 45 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "Boyut", ReadOnly = true, Width = 75 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "Konacağı yer", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            Lbl(p, "Ana dizin klasörleri", 0, 336, true);
            dgvRoot = MakeGrid(0, 360, 860, 80);
            dgvRoot.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "Koy", Width = 45 });
            dgvRoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "Konacağı yer", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            chkRMail = new CheckBox { Text = "Mail hesap listesini masaüstüne \"Mail Hesapları.txt\" olarak koy", Left = 0, Top = 452, AutoSize = true };
            chkRImza = new CheckBox { Text = "Outlook imzaları ve otomatik tamamlama", Left = 0, Top = 556, AutoSize = true };
            chkRNot = new CheckBox { Text = "Yapışkan Notlar", Left = 0, Top = 582, AutoSize = true };
            chkRDuzen = new CheckBox { Text = "Masaüstü simge konumları (masaüstü birkaç saniye kapanıp açılır)", Left = 0, Top = 634, AutoSize = true };
            chkRSql = new CheckBox { Text = "SQL yedeklerini klasöre çıkar", Left = 0, Top = 608, AutoSize = true };
            chkRYazici = new CheckBox { Text = "Yazıcıları geri yükle", Left = 0, Top = 478, AutoSize = true };
            chkRWifi = new CheckBox { Text = "Wi-Fi ağlarını şifreleriyle ekle", Left = 0, Top = 504, AutoSize = true };
            chkRAg = new CheckBox { Text = "Ağ sürücülerini bağla", Left = 0, Top = 530, AutoSize = true };
            p.Controls.AddRange(new Control[] { dgvSecim, dgvPst, dgvRoot, chkRMail, chkRYazici, chkRWifi, chkRAg, chkRImza, chkRNot, chkRSql, chkRDuzen });
            p.Resize += (s, e) => { int w = Math.Max(600, p.ClientSize.Width - 24); dgvSecim.Width = dgvPst.Width = dgvRoot.Width = w; };
            return p;
        }

        Panel GB4()
        {
            var p = YeniSayfa("Özet", "Kontrol et ve Başlat'a bas.");
            txtROzet = new TextBox { Left = 0, Top = 60, Width = 860, Height = 320, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f) };
            chkRKapat = new CheckBox { Text = "Geri yükleme bitince bilgisayarı kapat (1 dakika geri sayımla, iptal edilebilir)", Left = 0, Top = 390, AutoSize = true };
            p.Controls.AddRange(new Control[] { txtROzet, chkRKapat });
            p.Resize += (s, e) => { txtROzet.Width = Math.Max(500, p.ClientSize.Width - 4); txtROzet.Height = Math.Max(160, p.ClientSize.Height - 110); chkRKapat.Top = txtROzet.Bottom + 10; };
            return p;
        }

        static DataGridView MakeGrid(int x, int y, int w, int h)
        {
            return new DataGridView
            {
                Left = x, Top = y, Width = w, Height = h, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect,
                BorderStyle = BorderStyle.FixedSingle, EnableHeadersVisualStyles = false, EditMode = DataGridViewEditMode.EditOnEnter
            };
        }

        void LoadRestoreTargets()
        {
            restoreTargets = Util.GetUsers();
            var col = (DataGridViewComboBoxColumn)dgvUsers.Columns["dst"];
            col.Items.Clear();
            col.Items.Add("(atla)");
            foreach (var u in restoreTargets) col.Items.Add(u);
        }

        void OpenBackup()
        {
            using (var d = new OpenFileDialog { Filter = "Kullanıcı yedeği (*.zip)|*.zip", Title = "Yedek dosyasını seç" })
            {
                try { if (Directory.Exists(YedekKlasoru)) d.InitialDirectory = YedekKlasoru; } catch { }
                if (d.ShowDialog(this) != DialogResult.OK) return;
                LoadBackup(d.FileName);
            }
        }

        bool LoadBackup(string path)
        {
            BackupManifest m;
            try { m = RestoreEngine.ReadManifest(path); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Açılamadı", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
            restoreManifest = m;
            txtRFile.Text = path;
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(m.Customer)) sb.AppendLine("Firma:  " + m.Customer);
            if (!string.IsNullOrEmpty(m.Kisi)) sb.AppendLine("Kullanan kişi:  " + m.Kisi);
            sb.AppendLine("Bilgisayar:  " + m.Computer);
            sb.AppendLine("Tarih:  " + m.Date.ToString("dd.MM.yyyy HH:mm"));
            try { sb.AppendLine("Dosya boyutu:  " + Util.FormatSize(new FileInfo(path).Length)); } catch { }
            sb.AppendLine();
            sb.AppendLine("Kullanıcılar:  " + (m.Users.Count == 0 ? "—" : string.Join(", ", m.Users.Select(u => u.Name))));
            sb.AppendLine("Outlook PST:  " + m.Psts.Count);
            sb.AppendLine("Ana dizin klasörleri:  " + (m.RootFolders.Count == 0 ? "—" : string.Join(", ", m.RootFolders)));
            sb.AppendLine("Mail listesi:  " + (m.HasMailList ? "var (" + m.MailUser + ")" : "yok"));
            sb.AppendLine("SQL veritabanları:  " + (m.Veritabanlari.Count == 0 ? "—" : string.Join(", ", m.Veritabanlari)));
            sb.AppendLine("Yazıcılar:  " + (m.HasPrinters ? "var" : "yok"));
            sb.AppendLine("Wi-Fi ağı:  " + m.WifiCount);
            sb.AppendLine("Ağ sürücüleri:  " + (m.AgSuruculeri.Count == 0 ? "—" : string.Join(", ", m.AgSuruculeri.Select(a => a.Harf + " " + a.Yol))));
            lblRInfo.Text = sb.ToString();

            LoadRestoreTargets();
            KullaniciEsle();
            dgvPst.Rows.Clear();
            foreach (var pe in m.Psts) { int r = dgvPst.Rows.Add(true, Util.FormatSize(pe.Size), pe.OriginalPath); dgvPst.Rows[r].Tag = pe; }
            dgvRoot.Rows.Clear();
            foreach (var rf in m.RootFolders) { int r = dgvRoot.Rows.Add(true, Path.Combine(Util.WinDrive, rf)); dgvRoot.Rows[r].Tag = rf; }
            chkRImza.Checked = chkRImza.Enabled = m.Users.Any(u => u.Imzalar);
            chkRNot.Checked = chkRNot.Enabled = m.Users.Any(u => u.Notlar);
            chkRDuzen.Checked = chkRDuzen.Enabled = m.Users.Any(u => u.Duzen);
            chkRSql.Checked = chkRSql.Enabled = m.Veritabanlari.Count > 0;
            chkRSql.Text = "SQL yedeklerini (" + m.Veritabanlari.Count + ") " + SqlCikar + " klasörüne çıkar — SQL'e elle geri yüklenir";
            chkRYazici.Checked = chkRYazici.Enabled = m.HasPrinters && Sistem.YaziciYedeklenir;
            chkRYazici.Text = "Yazıcıları geri yükle" + (m.HasPrinters && !Sistem.YaziciYedeklenir ? "  (bu Windows'ta / PE'de desteklenmiyor)" : "");
            chkRWifi.Checked = chkRWifi.Enabled = m.WifiCount > 0 && !Util.IsPE;
            chkRWifi.Text = "Wi-Fi ağlarını şifreleriyle ekle (" + m.WifiCount + ")";
            chkRAg.Checked = chkRAg.Enabled = m.AgSuruculeri.Count > 0;
            chkRAg.Text = "Ağ sürücülerini bağla" + (m.AgSuruculeri.Count > 0 ? ":  " + string.Join(", ", m.AgSuruculeri.Select(a => a.Harf + " " + a.Yol)) : "");
            chkRMail.Enabled = m.HasMailList; chkRMail.Checked = m.HasMailList;
            Boya(this);
            return true;
        }

        void KullaniciEsle()
        {
            dgvUsers.Rows.Clear();
            string me = Environment.UserName;
            foreach (var u in restoreManifest.Users)
            {
                string dst = restoreTargets.FirstOrDefault(t => t.Equals(u.Name, StringComparison.OrdinalIgnoreCase));
                if (dst == null && restoreManifest.Users.Count == 1)
                    dst = restoreTargets.FirstOrDefault(t => t.Equals(me, StringComparison.OrdinalIgnoreCase)) ?? (restoreTargets.Count == 1 ? restoreTargets[0] : null);
                int r = dgvUsers.Rows.Add(u.Name, dst ?? "(atla)", dst != null && dst.Equals(u.Name, StringComparison.OrdinalIgnoreCase) ? "aynı isim, otomatik eşlendi" : "");
                dgvUsers.Rows[r].Tag = u;
            }
        }

        string TargetFor(string srcUser)
        {
            foreach (DataGridViewRow r in dgvUsers.Rows)
            {
                var u = (UserEntry)r.Tag;
                if (u.Name.Equals(srcUser, StringComparison.OrdinalIgnoreCase))
                {
                    var v = r.Cells["dst"].Value as string;
                    return (v == null || v == "(atla)") ? null : v;
                }
            }
            return null;
        }

        bool G2Dogrula()
        {
            dgvUsers.EndEdit();
            dgvSecim.Rows.Clear();
            foreach (DataGridViewRow r in dgvUsers.Rows)
            {
                var u = (UserEntry)r.Tag;
                string dst = TargetFor(u.Name);
                if (dst == null) continue;
                int i = dgvSecim.Rows.Add(u.Name + "  →  " + dst, u.Files, u.Chrome, u.Edge, u.Firefox, string.Join(", ", u.Folders));
                var row = dgvSecim.Rows[i];
                row.Tag = u;
                SetCellEnabled(row.Cells["Dosyalar"], u.Files);
                SetCellEnabled(row.Cells["Chrome"], u.Chrome);
                SetCellEnabled(row.Cells["Edge"], u.Edge);
                SetCellEnabled(row.Cells["Firefox"], u.Firefox);
            }
            RemapPsts();
            foreach (DataGridViewRow r in dgvRoot.Rows) r.Cells["target"].Value = Path.Combine(Util.WinDrive, (string)r.Tag);
            Boya(this);
            return true;
        }

        void SetCellEnabled(DataGridViewCell c, bool on)
        {
            if (on) return;
            c.Value = false; c.ReadOnly = true; c.Tag = "kapali"; c.Style.BackColor = tema.Kenar;
        }

        void RemapPsts()
        {
            if (restoreManifest == null) return;
            foreach (DataGridViewRow r in dgvPst.Rows)
            {
                var pe = (PstEntry)r.Tag;
                string target = pe.OriginalPath;
                var ue = restoreManifest.Users.FirstOrDefault(u => u.Name.Equals(pe.User, StringComparison.OrdinalIgnoreCase));
                string dst = string.IsNullOrEmpty(pe.User) ? null : TargetFor(pe.User);
                if (ue != null && dst != null)
                {
                    string oldRoot = ue.ProfilePath.TrimEnd('\\') + "\\";
                    if (pe.OriginalPath.StartsWith(oldRoot, StringComparison.OrdinalIgnoreCase))
                        target = Path.Combine(Util.ProfileOf(dst), Util.OneDriveNormal(pe.OriginalPath.Substring(oldRoot.Length)));
                }
                else
                {
                    string od = restoreManifest.RootDrive;
                    if (!string.IsNullOrEmpty(od) && target.StartsWith(od, StringComparison.OrdinalIgnoreCase))
                        target = Path.Combine(Util.WinDrive, target.Substring(od.Length));
                }
                r.Cells["target"].Value = target;
            }
        }

        static bool Cb(DataGridViewCell c) { return c.Value is bool && (bool)c.Value; }

        static string SqlCikar { get { return Path.Combine(Util.WinDrive, "SQL Yedekleri"); } }

        bool G3Dogrula()
        {
            dgvSecim.EndEdit(); dgvPst.EndEdit(); dgvRoot.EndEdit();
            var o = new RestoreOptions { ZipPath = txtRFile.Text, Manifest = restoreManifest };
            foreach (DataGridViewRow r in dgvSecim.Rows)
            {
                var u = (UserEntry)r.Tag;
                string dst = TargetFor(u.Name);
                if (dst == null) continue;
                var m = new RestoreUserMap
                {
                    Src = u, TargetProfile = Util.ProfileOf(dst),
                    Files = Cb(r.Cells["Dosyalar"]), Chrome = Cb(r.Cells["Chrome"]), Edge = Cb(r.Cells["Edge"]), Firefox = Cb(r.Cells["Firefox"]),
                    Imzalar = u.Imzalar && chkRImza.Checked, Notlar = u.Notlar && chkRNot.Checked, Duzen = u.Duzen && chkRDuzen.Checked
                };
                if (m.Files || m.Chrome || m.Edge || m.Firefox || m.Imzalar || m.Notlar || m.Duzen) o.Users.Add(m);
            }
            foreach (DataGridViewRow r in dgvPst.Rows)
            {
                if (!Cb(r.Cells["on"])) continue;
                string t = (r.Cells["target"].Value as string ?? "").Trim();
                if (t.Length > 0) o.Psts.Add(new RestorePst { Pst = (PstEntry)r.Tag, Target = t });
            }
            foreach (DataGridViewRow r in dgvRoot.Rows)
            {
                if (!Cb(r.Cells["on"])) continue;
                string t = (r.Cells["target"].Value as string ?? "").Trim();
                if (t.Length > 0) o.Roots.Add(new RootMap { Folder = (string)r.Tag, Target = t });
            }
            if (chkRMail.Enabled && chkRMail.Checked)
            {
                string mu = TargetFor(restoreManifest.MailUser ?? "") ?? o.Users.Select(x => Path.GetFileName(x.TargetProfile)).FirstOrDefault() ?? Environment.UserName;
                o.MailDesktop = Path.Combine(Util.ProfileOf(mu), "Desktop");
            }
            if (chkRSql.Enabled && chkRSql.Checked) o.SqlKlasor = SqlCikar;
            o.Yazicilar = chkRYazici.Enabled && chkRYazici.Checked;
            o.Wifi = chkRWifi.Enabled && chkRWifi.Checked;
            if (chkRAg.Enabled && chkRAg.Checked)
                foreach (var g in restoreManifest.AgSuruculeri.GroupBy(a => a.Kullanici))
                {
                    string dst = TargetFor(g.Key);
                    if (dst != null) o.AgSuruculeri.Add(new AgHedef { Profil = Util.ProfileOf(dst), Suruculer = g.ToList() });
                }
            if (o.Users.Count == 0 && o.Psts.Count == 0 && o.Roots.Count == 0 && o.MailDesktop == null && o.SqlKlasor == null && !o.Yazicilar && !o.Wifi && o.AgSuruculeri.Count == 0)
            {
                MessageBox.Show(this, "Geri yüklenecek bir şey seçilmedi.", "Geri Yükle");
                return false;
            }
            geriSecenek = o;
            return true;
        }

        void G4Hazirla()
        {
            var o = geriSecenek;
            if (o == null) return;
            var sb = new StringBuilder();
            sb.AppendLine("Yedek:  " + o.ZipPath);
            sb.AppendLine();
            foreach (var u in o.Users)
            {
                var l = new List<string>();
                if (u.Files) l.Add("dosyalar");
                if (u.Chrome) l.Add("Chrome");
                if (u.Edge) l.Add("Edge");
                if (u.Firefox) l.Add("Firefox");
                if (u.Imzalar) l.Add("Outlook imzaları");
                if (u.Notlar) l.Add("Yapışkan Notlar");
                if (u.Duzen) l.Add("masaüstü düzeni");
                sb.AppendLine(u.Src.Name + "  →  " + u.TargetProfile + ":  " + string.Join(", ", l));
            }
            if (o.Psts.Count > 0) { sb.AppendLine("Outlook PST:"); foreach (var p in o.Psts) sb.AppendLine("   " + p.Target); }
            if (o.Roots.Count > 0) { sb.AppendLine("Ana dizin klasörleri:"); foreach (var r in o.Roots) sb.AppendLine("   " + r.Target); }
            if (o.MailDesktop != null) sb.AppendLine("Mail listesi:  " + Path.Combine(o.MailDesktop, "Mail Hesapları.txt"));
            if (o.SqlKlasor != null) sb.AppendLine("SQL yedekleri:  " + o.SqlKlasor + " klasörüne çıkarılacak");
            if (o.Yazicilar) sb.AppendLine("Yazıcılar:  geri yüklenecek");
            if (o.Wifi) sb.AppendLine("Wi-Fi ağları:  eklenecek");
            foreach (var a in o.AgSuruculeri) sb.AppendLine("Ağ sürücüleri  →  " + a.Profil + ":  " + string.Join(", ", a.Suruculer.Select(x => x.Harf + " " + x.Yol)) + "  (oturum kapatıp açınca görünür)");
            sb.AppendLine();
            sb.AppendLine("Var olan tarayıcı profilleri ve aynı isimli PST'ler silinmez, .eski_<tarih> olarak kenara alınır.");
            txtROzet.Text = sb.ToString();
            txtROzet.SelectionStart = 0;
        }

        bool AskCloseR(RestoreOptions o)
        {
            if (Util.IsPE) return true;
            var procs = new List<string>();
            if (o.Psts.Count > 0 || o.Users.Any(u => u.Imzalar)) procs.Add("outlook");
            if (o.Users.Any(u => u.Notlar)) procs.Add("Microsoft.Notes");
            if (o.Users.Any(u => u.Chrome)) procs.Add("chrome");
            if (o.Users.Any(u => u.Edge)) procs.Add("msedge");
            if (o.Users.Any(u => u.Firefox)) procs.Add("firefox");
            return Util.AskCloseApps(this, procs);
        }

        void GeriBaslat()
        {
            var o = geriSecenek;
            var st = RestoreEngine.ReadState(RestoreEngine.StateFile(o.ZipPath));
            bool resume = false;
            if (st != null)
            {
                var a = MessageBox.Show(this, "Bu yedeğin yarım kalmış bir geri yüklemesi var.\n\nEvet: kaldığı yerden devam et\nHayır: yeni seçimlerle baştan başla", "Geri Yükle", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.Yes) { o = st; resume = true; }
            }
            GeriCalistir(o, resume, chkRKapat.Checked);
        }

        void GeriCalistir(RestoreOptions o, bool resume, bool kapat)
        {
            if (!AskCloseR(o)) return;
            var eng = new RestoreEngine();
            IlerlemeBaslat("Geri yükleniyor", o.ZipPath, kapat);
            RunEngine(eng, () => eng.Run(o, resume));
        }

        // ================= İLERLEME =================
        Label lblIBaslik, lblYuzde, lblMiktar, lblHiz, lblKalan, lblSimdi, lblISonuc;
        ProgressBar prg;
        Button btnDurdur, btnKlasorAc, btnRapor, btnKapatIptal;
        LinkLabel lnkKayit;
        TextBox txtLog;
        string ilerlemeDosya;
        bool kapatSonra;
        readonly Queue<KeyValuePair<double, long>> hizOrnek = new Queue<KeyValuePair<double, long>>();
        Stopwatch ilerlemeSaat = new Stopwatch();
        System.Windows.Forms.Timer kapatSayac;
        int kapatKalan;

        Panel IlerlemeSayfasi()
        {
            var p = new Panel { AutoScroll = true };
            lblIBaslik = new Label { Text = "", Left = 0, Top = 0, AutoSize = true, Font = new Font("Segoe UI", 13f, FontStyle.Bold) };
            lblYuzde = new Label { Text = "%0", Left = 0, Top = 34, AutoSize = true, Font = new Font("Segoe UI", 30f, FontStyle.Bold) };
            lblMiktar = new Label { Text = "", Left = 180, Top = 58, AutoSize = true, Font = new Font("Segoe UI", 11f), Tag = "soluk" };
            prg = new ProgressBar { Left = 0, Top = 104, Width = 860, Height = 14, Maximum = 1000 };
            var kHiz = new Panel { Left = 0, Top = 132, Width = 200, Height = 58, Tag = "kutu" };
            kHiz.Controls.Add(new Label { Text = "Hız", Left = 10, Top = 6, AutoSize = true, Tag = "soluk" });
            lblHiz = new Label { Text = "—", Left = 10, Top = 26, AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
            kHiz.Controls.Add(lblHiz);
            var kKalan = new Panel { Left = 212, Top = 132, Width = 200, Height = 58, Tag = "kutu" };
            kKalan.Controls.Add(new Label { Text = "Kalan süre", Left = 10, Top = 6, AutoSize = true, Tag = "soluk" });
            lblKalan = new Label { Text = "—", Left = 10, Top = 26, AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
            kKalan.Controls.Add(lblKalan);
            lblSimdi = new Label { Left = 0, Top = 202, Width = 860, Height = 20, AutoEllipsis = true, Tag = "soluk" };
            lblISonuc = new Label { Left = 0, Top = 226, AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold) };
            btnDurdur = new Button { Text = "Durdur", Left = 0, Top = 256, Width = 110, Height = 32 };
            btnDurdur.Click += (s, e) => Durdur();
            btnKlasorAc = new Button { Text = "Klasörü aç", Left = 0, Top = 256, Width = 120, Height = 32, Visible = false };
            btnKlasorAc.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(Path.GetDirectoryName(ilerlemeDosya)) { UseShellExecute = true }); } catch { } };
            btnRapor = new Button { Text = "Raporu aç", Left = 128, Top = 256, Width = 120, Height = 32, Visible = false };
            btnRapor.Click += (s, e) => { var r = engine != null ? engine.RaporYolu : null; if (r != null) try { Process.Start(new ProcessStartInfo(r) { UseShellExecute = true }); } catch { } };
            btnKapatIptal = new Button { Text = "Kapatmayı iptal et", Left = 256, Top = 256, Width = 160, Height = 32, Visible = false, Tag = "ana" };
            btnKapatIptal.Click += (s, e) => { kapatSonra = false; if (kapatSayac != null) kapatSayac.Stop(); btnKapatIptal.Visible = false; lblSimdi.Text = "Kapatma iptal edildi."; };
            lnkKayit = new LinkLabel { Text = "Ayrıntılı kayıt ▾", Left = 0, Top = 300, AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };
            txtLog = new TextBox { Left = 0, Top = 324, Width = 860, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 8.5f), BorderStyle = BorderStyle.FixedSingle, Visible = false };
            lnkKayit.LinkClicked += (s, e) => { txtLog.Visible = !txtLog.Visible; lnkKayit.Text = txtLog.Visible ? "Ayrıntılı kaydı gizle ▴" : "Ayrıntılı kayıt ▾"; };
            p.Controls.AddRange(new Control[] { lblIBaslik, lblYuzde, lblMiktar, prg, kHiz, kKalan, lblSimdi, lblISonuc, btnDurdur, btnKlasorAc, btnRapor, btnKapatIptal, lnkKayit, txtLog });
            p.Resize += (s, e) => { int w = Math.Max(500, p.ClientSize.Width - 4); prg.Width = lblSimdi.Width = txtLog.Width = w; txtLog.Height = Math.Max(100, p.ClientSize.Height - 330); };
            foreach (var k in new[] { kHiz, kKalan })
                k.Paint += (s, e) =>
                {
                    var c = (Control)s;
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var path = Ciz.Yuvarlak(new Rectangle(0, 0, c.Width - 1, c.Height - 1), 8))
                    using (var b = new SolidBrush(tema.Kart)) { e.Graphics.FillPath(b, path); using (var pen = new Pen(tema.Kenar)) e.Graphics.DrawPath(pen, path); }
                };
            return p;
        }

        void IlerlemeBaslat(string baslik, string dosya, bool kapat)
        {
            ilerlemeDosya = dosya;
            kapatSonra = kapat;
            lblIBaslik.Text = baslik;
            lblYuzde.Text = "%0"; lblMiktar.Text = ""; lblHiz.Text = "—"; lblKalan.Text = "—"; lblSimdi.Text = "Hazırlanıyor…"; lblISonuc.Text = "";
            prg.Value = 0; txtLog.Clear();
            btnDurdur.Visible = true; btnKlasorAc.Visible = btnRapor.Visible = btnKapatIptal.Visible = false;
            hizOrnek.Clear();
            ilerlemeSaat.Restart();
            Goster(sIlerleme);
            adimCubugu.Adimlar = baslik.StartsWith("Yedek") ? AdimYedek : AdimGeri;
            adimCubugu.Aktif = 4; adimCubugu.Visible = true; adimCubugu.Invalidate();
            lblAltBaslik.Text = baslik.StartsWith("Yedek") ? "Yedek alma sihirbazı" : "Geri yükleme sihirbazı";
            pnlAlt.Visible = false;
        }

        void Durdur()
        {
            if (engine == null) return;
            if (engine is BackupEngine)
            {
                var r = MessageBox.Show(this, "Yedekleme durdurulsun mu?\n\nEvet: durdur, yarım yedeği sakla (sonra devam edilir)\nHayır: durdur ve yarım yedeği sil\nİptal: devam et", "Durdur", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                engine.DeleteOnCancel = r == DialogResult.No;
            }
            else if (MessageBox.Show(this, "Geri yükleme durdurulsun mu? Sonra kaldığı yerden devam edebilirsin.", "Durdur", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            kapatSonra = false;
            engine.Cancel = true;
        }

        void IlerlemeGuncelle(long d, long t, string n)
        {
            prg.Value = t > 0 ? (int)Math.Min(1000, d * 1000 / t) : 0;
            lblYuzde.Text = "%" + (t > 0 ? (int)Math.Min(100, d * 100 / t) : 0);
            lblMiktar.Text = Util.FormatSize(d) + " / " + Util.FormatSize(t);
            lblMiktar.Left = lblYuzde.Right + 12;
            if (!string.IsNullOrEmpty(n)) lblSimdi.Text = "Şu an: " + n;
            double now = ilerlemeSaat.Elapsed.TotalSeconds;
            hizOrnek.Enqueue(new KeyValuePair<double, long>(now, d));
            while (hizOrnek.Count > 2 && now - hizOrnek.Peek().Key > 10) hizOrnek.Dequeue();
            var ilk = hizOrnek.Peek();
            double dt = now - ilk.Key;
            if (dt > 1.5)
            {
                double hiz = (d - ilk.Value) / dt;
                lblHiz.Text = Util.FormatSize((long)hiz) + "/sn";
                lblKalan.Text = hiz > 0 ? Util.SureYaz((t - d) / hiz) : "—";
            }
        }

        void IsBitti(EngineBase eng)
        {
            busy = false;
            btnDurdur.Visible = false;
            pnlAlt.Visible = true;
            btnGeri.Visible = btnIleri.Visible = false;
            btnAna.Visible = true;
            lblToplam.Visible = false;
            bool basarili = !eng.Cancel && eng.Basarili;
            if (basarili)
            {
                prg.Value = 1000; lblYuzde.Text = "%100";
                lblHiz.Text = "—"; lblKalan.Text = "—";
                var not = new List<string>();
                if (eng.Bulut.Count > 0) not.Add(eng.Bulut.Count + " dosya bulutta olduğu için alınmadı (" + Util.FormatSize(eng.BulutBoyut) + ")");
                if (eng.Atlanan.Count > 0) not.Add(eng.Atlanan.Count + " öğe alınamadı");
                lblISonuc.Text = "Bitti. " + (not.Count > 0 ? string.Join(", ", not) + " — raporda listeli." : "Hata yok.");
                lblISonuc.ForeColor = not.Count > 0 ? tema.Hata : tema.Basari;
                lblSimdi.Text = ilerlemeDosya;
                btnKlasorAc.Visible = eng is BackupEngine;
                btnRapor.Visible = eng.RaporYolu != null;
                btnRapor.Left = btnKlasorAc.Visible ? 128 : 0;
                if (kapatSonra) KapatmaGeriSayim();
            }
            else
            {
                lblISonuc.Text = eng.Cancel ? "Durduruldu." : "Hata ile bitti. Ayrıntılı kayda bak; programı tekrar açınca kaldığı yerden devam edebilirsin.";
                lblISonuc.ForeColor = tema.Hata;
                if (!eng.Cancel && !txtLog.Visible) { txtLog.Visible = true; lnkKayit.Text = "Ayrıntılı kaydı gizle ▴"; }
            }
        }

        void KapatmaGeriSayim()
        {
            kapatKalan = 60;
            btnKapatIptal.Visible = true;
            btnKapatIptal.Left = btnRapor.Visible ? btnRapor.Right + 8 : btnKlasorAc.Visible ? btnKlasorAc.Right + 8 : 0;
            if (kapatSayac == null)
            {
                kapatSayac = new System.Windows.Forms.Timer { Interval = 1000 };
                kapatSayac.Tick += (s, e) =>
                {
                    kapatKalan--;
                    lblSimdi.Text = "Bilgisayar " + kapatKalan + " saniye sonra kapanacak.";
                    if (kapatKalan <= 0) { kapatSayac.Stop(); if (kapatSonra) Util.Kapat(); }
                };
            }
            lblSimdi.Text = "Bilgisayar 60 saniye sonra kapanacak.";
            kapatSayac.Start();
        }

        void RunEngine(EngineBase eng, Action work)
        {
            engine = eng;
            busy = true;
            eng.Log = s => BeginInvoke((Action)(() => txtLog.AppendText(s + Environment.NewLine)));
            eng.Progress = (d, t, n) => BeginInvoke((Action)(() => IlerlemeGuncelle(d, t, n)));
            var th = new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { eng.Basarili = false; eng.Log("HATA: " + ex.Message + " (Programı tekrar açınca kaldığı yerden devam edebilirsin.)"); }
                finally { try { BeginInvoke((Action)(() => IsBitti(eng))); } catch { } }
            }) { IsBackground = true };
            th.Start();
        }

        // ================= KALDIĞI YERDEN DEVAM =================
        void CheckResume()
        {
            var adaylar = new List<string>();
            string kayit = Ayar.Oku("YarimYedek", "");
            if (kayit.Length > 0) adaylar.Add(kayit);
            try { if (Directory.Exists(YedekKlasoru)) adaylar.AddRange(Directory.GetFiles(YedekKlasoru, "*.zip", SearchOption.AllDirectories)); } catch { }
            foreach (var f in adaylar.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var plan = BackupEngine.ReadPlanIfIncomplete(f);
                if (plan == null) continue;
                bool buPc = Util.IsPE || plan.Computer == null || plan.Computer == Environment.MachineName;
                if (!buPc) continue;
                var r = MessageBox.Show(this, "Yarım kalmış bir yedek var:\n" + f + "\n\nKaldığı yerden devam edilsin mi?", "Kaldığı yerden devam", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) { mod = Mod.Yedek; YedekCalistir(plan, true, false); return; }
                Ayar.Yaz("YarimYedek", "");
                break;
            }

            var durumlar = new List<string>();
            string gk = Ayar.Oku("YarimGeriYukle", "");
            if (gk.Length > 0) durumlar.Add(gk);
            try { if (Directory.Exists(YedekKlasoru)) durumlar.AddRange(Directory.GetFiles(YedekKlasoru, "*.geriyukle.xml", SearchOption.AllDirectories)); } catch { }
            try
            {
                string pd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "KullaniciYedek");
                if (Directory.Exists(pd)) durumlar.AddRange(Directory.GetFiles(pd, "*.geriyukle.xml"));
            }
            catch { }
            foreach (var f in durumlar.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(f)) continue;
                var st = RestoreEngine.ReadState(f);
                if (st == null || !File.Exists(st.ZipPath)) continue;
                var r = MessageBox.Show(this, "Yarım kalmış bir geri yükleme var:\n" + st.ZipPath + "\n\nKaldığı yerden devam edilsin mi?\n(Hayır: kaydı sil)", "Kaldığı yerden devam", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) { mod = Mod.Geri; GeriCalistir(st, true, false); return; }
                RestoreEngine.ClearState(f);
                break;
            }
        }

        // Ekran görüntüsü testi için (KY_SAYFA=y1..y4, g1, ilerleme)
        void TestSayfasi()
        {
            string s = Environment.GetEnvironmentVariable("KY_SAYFA");
            if (string.IsNullOrEmpty(s)) return;
            if (s.StartsWith("y")) { Basla(Mod.Yedek); for (int i = 1; i < int.Parse(s.Substring(1)); i++) Git(i); if (s == "y2") bKlasor.Ayarla(true); }
            else if (s == "g1") Basla(Mod.Geri);
            else if (s == "g1z" || s == "g3") { Basla(Mod.Geri); LoadBackup(Environment.GetEnvironmentVariable("KY_ZIP")); if (s == "g3") { Git(1); G2Dogrula(); Git(2); } }
            else if (s == "ilerleme") { mod = Mod.Yedek; IlerlemeBaslat("Yedek alınıyor", "/tmp/x.zip", false); IlerlemeGuncelle(8300000000, 13400000000, @"Outlook PST\tolga.pst"); }
        }

        // ================= GÖRÜNÜM =================
        void TemaUygula(Tema t, bool kaydet)
        {
            tema = t;
            BackColor = t.Zemin;
            menu.BackColor = t.Kart; menu.ForeColor = t.Yazi;
            menu.Renderer = new ToolStripProfessionalRenderer(new MenuRenk(t));
            foreach (ToolStripItem i_ in menu.Items)
            {
                var m = i_ as ToolStripMenuItem; if (m == null) continue;
                m.ForeColor = t.Yazi;
                foreach (ToolStripItem a in m.DropDownItems) { a.BackColor = t.Kart; a.ForeColor = t.Yazi; }
            }
            miAcik.Checked = !t.Koyu; miKoyu.Checked = t.Koyu;
            Boya(this);
            DiskRenk();
            if (kaydet) Ayar.Yaz("Tema", t.Koyu ? "koyu" : "acik");
        }

        void Boya(Control p)
        {
            var t = tema;
            foreach (Control c in p.Controls)
            {
                if (c is MenuStrip) continue;
                string tag = c.Tag as string;
                if (c is KartButon) { ((KartButon)c).T = t; c.Invalidate(); continue; }
                if (c is AdimCubugu) { ((AdimCubugu)c).T = t; c.Invalidate(); continue; }
                if (c is BilgiKarti) { ((BilgiKarti)c).T = t; c.BackColor = t.Zemin; c.Invalidate(); }
                else if (c is BolumKutusu) { ((BolumKutusu)c).T = t; c.BackColor = t.Zemin; c.Invalidate(); }
                else if (c is Button)
                {
                    var b = (Button)c;
                    b.FlatStyle = FlatStyle.Flat;
                    if (tag == "ana") { b.BackColor = t.Vurgu; b.ForeColor = Color.White; b.FlatAppearance.BorderSize = 0; }
                    else { b.BackColor = t.Kart; b.ForeColor = t.Yazi; b.FlatAppearance.BorderColor = t.Kenar; b.FlatAppearance.BorderSize = 1; }
                }
                else if (c is TextBox || c is ListBox || c is ListView || c is ComboBox)
                {
                    c.BackColor = t.Kart; c.ForeColor = t.Yazi;
                    var lv = c as ListView;
                    if (lv != null)
                        foreach (ListViewItem it in lv.Items) { var pi = it.Tag as PstItem; it.ForeColor = pi != null && pi.IsOst ? t.Soluk : t.Yazi; }
                }
                else if (c is DataGridView)
                {
                    var g = (DataGridView)c;
                    g.BackgroundColor = t.Kart; g.GridColor = t.Kenar;
                    g.DefaultCellStyle.BackColor = t.Kart; g.DefaultCellStyle.ForeColor = t.Yazi;
                    g.DefaultCellStyle.SelectionBackColor = t.Vurgu; g.DefaultCellStyle.SelectionForeColor = Color.White;
                    g.ColumnHeadersDefaultCellStyle.BackColor = t.Zemin; g.ColumnHeadersDefaultCellStyle.ForeColor = t.Yazi;
                    g.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Zemin;
                    foreach (DataGridViewRow r in g.Rows)
                        foreach (DataGridViewCell cell in r.Cells)
                            if ("kapali".Equals(cell.Tag)) cell.Style.BackColor = t.Kenar;
                }
                else if (c is LinkLabel)
                {
                    var l = (LinkLabel)c;
                    l.LinkColor = t.Vurgu; l.ActiveLinkColor = t.Vurgu; l.BackColor = Color.Transparent;
                }
                else if (c is Label || c is CheckBox)
                {
                    if (c == lblUyari) continue;
                    if (!(c == lblBos || c == lblISonuc)) c.ForeColor = tag == "soluk" ? t.Soluk : t.Yazi;
                    c.BackColor = Color.Transparent;
                }
                else if (c is Panel && !(c is BilgiKarti)) c.BackColor = t.Zemin;
                if (c.HasChildren && !(c is DataGridView)) Boya(c);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace KullaniciYedek
{
    class FolderItem
    {
        public string Name;
        public override string ToString()
        {
            string tr;
            return MainForm.TrNames.TryGetValue(Name, out tr) ? Name + "  (" + tr + ")" : Name;
        }
    }

    class PstItem
    {
        public string Path;
        public bool IsOst;
        public bool Manual;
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

        readonly Dictionary<string, HashSet<string>> folderChecks = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> manualPsts = new List<string>();
        bool loading, busy;
        EngineBase engine;
        BackupManifest restoreManifest;

        Tema tema;
        MenuStrip menu;
        ToolStripMenuItem miAcik, miKoyu;
        Button btnSekYedek, btnSekGeri;
        Panel pnlYedek, pnlGeri;
        ComboBox cmbDrive;

        // Yedekle
        CheckedListBox clbUsers, clbFolders, clbRoot;
        Label lblRoot;
        CheckBox chkChrome, chkEdge, chkFirefox, chkMail;
        ListView lvPst;
        TextBox txtTarget, txtLog;
        Button btnStart, btnCancel;
        ProgressBar prg;
        Label lblStatus;

        // Geri yükle
        TextBox txtRFile, txtRLog;
        Label lblRInfo, lblRStatus;
        DataGridView dgvUsers, dgvPst, dgvRoot;
        CheckBox chkRMail;
        Button btnRStart, btnRCancel;
        ProgressBar prgR;

        string mailpvPath = Path.Combine(Util.AppDir, "mailpv.exe");
        string YedekKlasoru { get { return Path.Combine(Util.AppDir, "Yedekler"); } }

        public MainForm()
        {
            Text = "Kullanıcı Yedek - Önsel" + (Util.IsPE ? "  [PE]" : "");
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1000, 690);
            var ik = Logo.Ikon(); if (ik != null) Icon = ik;

            menu = new MenuStrip();
            var mTema = new ToolStripMenuItem("Tema");
            miAcik = new ToolStripMenuItem("Beyaz (açık)", null, delegate { TemaUygula(Tema.Acik, true); });
            miKoyu = new ToolStripMenuItem("Siyah (koyu)", null, delegate { TemaUygula(Tema.KoyuT, true); });
            mTema.DropDownItems.Add(miAcik); mTema.DropDownItems.Add(miKoyu);
            var mHak = new ToolStripMenuItem("Hakkında", null, delegate { using (var h = new HakkindaForm(tema)) h.ShowDialog(this); });
            menu.Items.Add(mTema); menu.Items.Add(mHak);
            MainMenuStrip = menu;

            const int W = 1000;
            int y0 = 30;
            Controls.Add(new PictureBox { Image = Logo.Al(), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(20, y0 + 4), Size = new Size(40, 40) });
            Controls.Add(new Label { Text = "Kullanıcı Yedek", Font = new Font("Segoe UI", 14f, FontStyle.Bold), Location = new Point(68, y0 + 2), AutoSize = true });
            Controls.Add(new Label { Text = "Kullanıcı dosyaları, tarayıcılar, C:\\ klasörleri, Outlook PST ve mail hesapları tek dosyaya. Kesilirse kaldığı yerden devam eder.", Font = new Font("Segoe UI", 8.5f), Location = new Point(70, y0 + 28), AutoSize = true, Tag = "soluk" });
            Controls.Add(new Label { Text = "Önsel", Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(W - 130, y0 + 6), Size = new Size(110, 20), TextAlign = ContentAlignment.MiddleRight, Tag = "soluk" });

            btnSekYedek = new Button { Text = "Yedekle", Location = new Point(20, y0 + 56), Size = new Size(140, 32), FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Tag = "sekme" };
            btnSekGeri = new Button { Text = "Geri Yükle", Location = new Point(166, y0 + 56), Size = new Size(140, 32), FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Tag = "sekme" };
            btnSekYedek.Click += (s, e) => Sekme(true);
            btnSekGeri.Click += (s, e) => Sekme(false);
            Controls.Add(btnSekYedek); Controls.Add(btnSekGeri);

            // PE: Windows sürücüsü seçimi
            if (Util.IsPE)
            {
                Controls.Add(new Label { Text = "Windows sürücüsü:", Location = new Point(W - 290, y0 + 63), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) });
                cmbDrive = new ComboBox { Location = new Point(W - 170, y0 + 60), Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
                foreach (var d in Util.FindWindowsDrives()) cmbDrive.Items.Add(d);
                if (cmbDrive.Items.Count == 0) cmbDrive.Items.Add(Util.WinDrive);
                cmbDrive.SelectedItem = Util.WinDrive;
                if (cmbDrive.SelectedIndex < 0) cmbDrive.SelectedIndex = 0;
                cmbDrive.SelectedIndexChanged += (s, e) =>
                {
                    Util.WinDrive = (string)cmbDrive.SelectedItem;
                    folderChecks.Clear();
                    LoadUsers();
                };
                Controls.Add(cmbDrive);
            }

            // Paneller pencereyle büyür/küçülür; ekran küçükse kayıt alanı kısalır, yine sığmazsa kaydırma çubuğu çıkar
            var ank = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            pnlYedek = new Panel { Location = new Point(10, y0 + 96), Size = new Size(990, 560), Anchor = ank, AutoScroll = true, AutoScrollMinSize = new Size(985, 500) };
            pnlGeri = new Panel { Location = new Point(10, y0 + 96), Size = new Size(990, 560), Visible = false, Anchor = ank, AutoScroll = true, AutoScrollMinSize = new Size(985, 500) };
            Controls.Add(pnlYedek); Controls.Add(pnlGeri);
            Controls.Add(menu);

            BuildBackup(pnlYedek);
            BuildRestore(pnlGeri);

            TemaUygula(Ayar.Oku("Tema", "acik") == "koyu" ? Tema.KoyuT : Tema.Acik, false);
            Sekme(true);

            Load += (s, e) => { EkranaSigdir(); LoadUsers(); };
            Shown += (s, e) => BeginInvoke((Action)CheckResume);
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show(this, "İşlem sürüyor. Çıkılsın mı?\n(Sonra kaldığı yerden devam edebilirsin.)", "Uyarı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    e.Cancel = true;
                else if (engine != null) { engine.DeleteOnCancel = false; engine.Cancel = true; }
            };
        }

        // Pencere ekrandan büyükse (küçük ekran / PE'de büyük yazı ölçeği) ekrana sığdır
        void EkranaSigdir()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(Width, 700), Math.Min(Height, 420));
            if (Width > wa.Width) { Left = wa.Left; Width = wa.Width; }
            if (Height > wa.Height) { Top = wa.Top; Height = wa.Height; }
            if (Left < wa.Left) Left = wa.Left;
            if (Top < wa.Top) Top = wa.Top;
        }

        static Label Lbl(Control p, string t, int x, int y, bool bold = false)
        {
            var l = new Label { Text = t, Left = x, Top = y, AutoSize = true };
            if (bold) l.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            p.Controls.Add(l);
            return l;
        }

        // ================= YEDEKLE =================
        void BuildBackup(Control p)
        {
            Lbl(p, "Kullanıcılar", 10, 0, true);
            clbUsers = new CheckedListBox { Left = 10, Top = 20, Width = 280, Height = 90, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            p.Controls.Add(clbUsers);
            clbUsers.SelectedIndexChanged += (s, e) => LoadFolders();
            clbUsers.ItemCheck += (s, e) => BeginInvoke((Action)ScanPst);

            Lbl(p, "Klasörler (seçili kullanıcının)", 10, 116, true);
            clbFolders = new CheckedListBox { Left = 10, Top = 136, Width = 280, Height = 100, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            p.Controls.Add(clbFolders);
            clbFolders.ItemCheck += (s, e) =>
            {
                if (loading) return;
                var u = clbUsers.SelectedItem as string;
                if (u == null) return;
                var name = ((FolderItem)clbFolders.Items[e.Index]).Name;
                if (e.NewValue == CheckState.Checked) folderChecks[u].Add(name); else folderChecks[u].Remove(name);
            };

            lblRoot = Lbl(p, "C:\\ ana dizin klasörleri (yedekte ayrı tutulur)", 10, 242, true);
            clbRoot = new CheckedListBox { Left = 10, Top = 262, Width = 280, Height = 76, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
            p.Controls.Add(clbRoot);

            Lbl(p, "Tarayıcılar / Mail", 300, 0, true);
            chkChrome = new CheckBox { Text = "Chrome", Left = 300, Top = 22, AutoSize = true, Checked = true };
            chkEdge = new CheckBox { Text = "Edge", Left = 390, Top = 22, AutoSize = true, Checked = true };
            chkFirefox = new CheckBox { Text = "Firefox", Left = 470, Top = 22, AutoSize = true, Checked = true };
            bool hasMpv = File.Exists(mailpvPath) && !Util.IsPE;
            chkMail = new CheckBox
            {
                Text = Util.IsPE ? "Mail hesapları (PE'de alınamaz)" : hasMpv ? "Mail hesapları (Mail PassView)" : "Mail hesapları (mailpv.exe programın yanında yok)",
                Left = 560, Top = 22, AutoSize = true, Checked = hasMpv, Enabled = hasMpv
            };
            p.Controls.AddRange(new Control[] { chkChrome, chkEdge, chkFirefox, chkMail });
            var note = Lbl(p, "Geçmiş alınmaz. Chrome/Edge şifreleri format sonrası açılmaz; Firefox şifreleri gelir.", 300, 46);
            note.Tag = "soluk";

            Lbl(p, "Outlook dosyaları — yedeklenecek PST'leri işaretle (OST yedeklenmez)", 300, 70, true);
            lvPst = new ListView
            {
                Left = 300, Top = 90, Width = 680, Height = 214, View = View.Details, CheckBoxes = true,
                FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.FixedSingle
            };
            lvPst.Columns.Add("Tür", 50);
            lvPst.Columns.Add("Dosya", 170);
            lvPst.Columns.Add("Konum", 270);
            lvPst.Columns.Add("Boyut", 75, HorizontalAlignment.Right);
            lvPst.Columns.Add("Durum", 110);
            lvPst.ItemCheck += (s, e) =>
            {
                var pi = lvPst.Items[e.Index].Tag as PstItem;
                if (pi != null && pi.IsOst) e.NewValue = CheckState.Unchecked;
            };
            lvPst.ItemChecked += (s, e) =>
            {
                var pi = e.Item.Tag as PstItem;
                if (pi != null && !pi.IsOst && e.Item.SubItems.Count > 4)
                    e.Item.SubItems[4].Text = e.Item.Checked ? "Yedeklenecek" : "Yedeklenmeyecek";
            };
            p.Controls.Add(lvPst);

            var btnScan = new Button { Text = "Yeniden tara", Left = 300, Top = 310, Width = 110, Height = 28 };
            btnScan.Click += (s, e) => ScanPst();
            var btnAdd = new Button { Text = "PST ekle...", Left = 416, Top = 310, Width = 110, Height = 28 };
            btnAdd.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = "Outlook veri dosyası (*.pst)|*.pst", Multiselect = true, Title = "PST seç" })
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    foreach (var f in d.FileNames)
                        if (!manualPsts.Contains(f, StringComparer.OrdinalIgnoreCase)) manualPsts.Add(f);
                    ScanPst();
                }
            };
            var lblWhere = Lbl(p, "Taranan: Belgeler, Masaüstü, OneDrive, AppData\\...\\Outlook", 535, 316);
            lblWhere.Tag = "soluk";
            p.Controls.AddRange(new Control[] { btnScan, btnAdd });

            Lbl(p, "Yedek dosyası:", 10, 352, true);
            txtTarget = new TextBox { Left = 110, Top = 349, Width = 754, BorderStyle = BorderStyle.FixedSingle };
            var btnBrowse = new Button { Text = "Gözat...", Left = 870, Top = 347, Width = 110, Height = 26 };
            btnBrowse.Click += (s, e) => BrowseTarget();
            p.Controls.AddRange(new Control[] { txtTarget, btnBrowse });

            btnStart = new Button { Text = "Yedekle", Left = 10, Top = 382, Width = 150, Height = 34, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Tag = "ana" };
            btnStart.Click += (s, e) => StartBackup();
            btnCancel = new Button { Text = "Durdur", Left = 166, Top = 382, Width = 80, Height = 34, Enabled = false };
            btnCancel.Click += (s, e) => StopBackup();
            prg = new ProgressBar { Left = 254, Top = 387, Width = 726, Height = 24, Maximum = 1000, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            lblStatus = new Label { Left = 10, Top = 422, Width = 970, Height = 18, AutoEllipsis = true, Tag = "soluk" };
            txtLog = new TextBox
            {
                Left = 10, Top = 442, Width = 970, Height = 112, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.5f), BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            p.Controls.AddRange(new Control[] { btnStart, btnCancel, prg, lblStatus, txtLog });
        }

        void LoadUsers()
        {
            clbUsers.Items.Clear();
            string me = Environment.UserName;
            var users = Util.GetUsers();
            foreach (var u in users)
            {
                int i = clbUsers.Items.Add(u);
                if (u.Equals(me, StringComparison.OrdinalIgnoreCase) || (Util.IsPE && users.Count == 1)) clbUsers.SetItemChecked(i, true);
            }
            if (clbUsers.Items.Count > 0)
            {
                int sel = clbUsers.CheckedIndices.Count > 0 ? clbUsers.CheckedIndices[0] : 0;
                clbUsers.SelectedIndex = sel;
            }
            else LoadFolders();

            lblRoot.Text = Util.WinDrive + " ana dizin klasörleri (yedekte ayrı tutulur)";
            clbRoot.Items.Clear();
            foreach (var r in Util.GetRootFolders(Util.WinDrive)) clbRoot.Items.Add(r);

            ScanPst();
            LoadRestoreTargets();
            if (string.IsNullOrEmpty(txtTarget.Text)) txtTarget.Text = DefaultTarget();
        }

        string DefaultTarget()
        {
            string ad = Util.IsPE ? (CheckedUsers().FirstOrDefault() ?? "PE") : Environment.MachineName;
            return Path.Combine(YedekKlasoru, "Yedek_" + ad + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".zip");
        }

        void EnsureFolders(string user)
        {
            if (folderChecks.ContainsKey(user)) return;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in GetFolders(user))
                if (DefaultFolders.Contains(f, StringComparer.OrdinalIgnoreCase)) set.Add(f);
            folderChecks[user] = set;
        }

        static List<string> GetFolders(string user)
        {
            var list = new List<string>();
            try
            {
                foreach (var d in new DirectoryInfo(Util.ProfileOf(user)).GetDirectories())
                {
                    if (Util.IsReparse(d)) continue;
                    if ((d.Attributes & FileAttributes.Hidden) != 0) continue;
                    if (d.Name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(d.Name);
                }
            }
            catch { }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        void LoadFolders()
        {
            var u = clbUsers.SelectedItem as string;
            loading = true;
            clbFolders.Items.Clear();
            if (u != null)
            {
                EnsureFolders(u);
                foreach (var f in GetFolders(u))
                {
                    int i = clbFolders.Items.Add(new FolderItem { Name = f });
                    if (folderChecks[u].Contains(f)) clbFolders.SetItemChecked(i, true);
                }
            }
            loading = false;
        }

        List<string> CheckedUsers()
        {
            return clbUsers.CheckedItems.Cast<string>().ToList();
        }

        void ScanPst()
        {
            var unchecked_ = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ListViewItem it in lvPst.Items)
            {
                var pi = (PstItem)it.Tag;
                if (!pi.IsOst && !it.Checked) unchecked_.Add(pi.Path);
            }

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
                        Path.Combine(prof, "Documents"),
                        Path.Combine(prof, "Desktop"),
                        Path.Combine(prof, @"AppData\Local\Microsoft\Outlook"),
                        Path.Combine(prof, @"AppData\Roaming\Microsoft\Outlook")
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
                            found.Add(new PstItem { Path = f.FullName, IsOst = ext == ".ost" });
                        }
                    }
                }
                foreach (var m in manualPsts)
                    if (File.Exists(m) && seen.Add(m)) found.Add(new PstItem { Path = m, Manual = true });
            }
            finally { Cursor = Cursors.Default; }

            lvPst.BeginUpdate();
            lvPst.Items.Clear();
            foreach (var pi in found.OrderBy(x => x.IsOst).ThenBy(x => x.Path))
            {
                long size = 0;
                try { size = new FileInfo(pi.Path).Length; } catch { }
                var it = new ListViewItem(new[]
                {
                    pi.IsOst ? "OST" : "PST",
                    Path.GetFileName(pi.Path),
                    Path.GetDirectoryName(pi.Path),
                    Util.FormatSize(size),
                    pi.IsOst ? "OST – yedeklenmez" : "Yedeklenecek"
                }) { Tag = pi };
                it.ForeColor = pi.IsOst ? tema.Soluk : tema.Yazi;
                lvPst.Items.Add(it);
                if (!pi.IsOst) it.Checked = !unchecked_.Contains(pi.Path);
            }
            lvPst.EndUpdate();
        }

        void BrowseTarget()
        {
            using (var d = new SaveFileDialog
            {
                Filter = "Kullanıcı yedeği (*.zip)|*.zip",
                FileName = Path.GetFileName(DefaultTarget()),
                Title = "Yedek nereye kaydedilsin?",
                OverwritePrompt = false
            })
            {
                try { if (Directory.Exists(YedekKlasoru)) d.InitialDirectory = YedekKlasoru; } catch { }
                if (d.ShowDialog(this) == DialogResult.OK) txtTarget.Text = d.FileName;
            }
        }

        void StartBackup()
        {
            if (string.IsNullOrWhiteSpace(txtTarget.Text)) BrowseTarget();
            if (string.IsNullOrWhiteSpace(txtTarget.Text)) return;
            string target = txtTarget.Text.Trim();
            if (!target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) target += ".zip";

            // Aynı dosya yarımsa devam et
            if (File.Exists(target))
            {
                var plan = BackupEngine.ReadPlanIfIncomplete(target);
                if (plan != null)
                {
                    var r = MessageBox.Show(this, "Bu dosya yarım kalmış bir yedek.\n" + target + "\n\nEvet: kaldığı yerden devam et\nHayır: sil, baştan al", "Yedekle", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return;
                    if (r == DialogResult.Yes) { ResumeBackup(plan); return; }
                }
                else if (MessageBox.Show(this, "Dosya var, üzerine yazılsın mı?\n" + target, "Yedekle", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            }

            var users = CheckedUsers();
            var psts = lvPst.Items.Cast<ListViewItem>().Where(i => i.Checked && !((PstItem)i.Tag).IsOst).Select(i => ((PstItem)i.Tag).Path).ToList();
            var roots = clbRoot.CheckedItems.Cast<string>().ToList();
            if (users.Count == 0 && psts.Count == 0 && roots.Count == 0) { MessageBox.Show(this, "Yedeklenecek bir şey seçilmedi.", "Yedekle"); return; }

            if (target.StartsWith(Util.WinDrive, StringComparison.OrdinalIgnoreCase) &&
                MessageBox.Show(this, "Yedek, yedeklenen diskin üzerine kaydediliyor. Format öncesiyse NAS veya harici disk seçmen gerekir.\n\nYine de devam edilsin mi?", "Uyarı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var o = new BackupOptions
            {
                Chrome = chkChrome.Checked, Edge = chkEdge.Checked, Firefox = chkFirefox.Checked,
                Mail = chkMail.Checked && chkMail.Enabled, MailUser = Environment.UserName,
                Target = target, Psts = psts, RootDrive = Util.WinDrive, RootFolders = roots,
                Computer = Util.IsPE ? "(PE) " + string.Join(",", users) : Environment.MachineName
            };
            foreach (var u in users)
            {
                EnsureFolders(u);
                o.Users.Add(new UserSel { Name = u, Profile = Util.ProfileOf(u), Folders = folderChecks[u].ToList() });
            }

            if (!AskClose(o)) return;
            txtLog.Clear();
            var eng = new BackupEngine();
            RunEngine(eng, () => eng.Run(o, false), txtLog, prg, lblStatus, btnStart, btnCancel);
        }

        void ResumeBackup(BackupOptions plan)
        {
            Sekme(true);
            txtTarget.Text = plan.Target;
            if (!AskClose(plan)) return;
            txtLog.Clear();
            var eng = new BackupEngine();
            RunEngine(eng, () => eng.Run(plan, true), txtLog, prg, lblStatus, btnStart, btnCancel);
        }

        bool AskClose(BackupOptions o)
        {
            if (Util.IsPE) return true;
            var procs = new List<string>();
            if (o.Psts.Count > 0) procs.Add("outlook");
            if (o.Chrome) procs.Add("chrome");
            if (o.Edge) procs.Add("msedge");
            if (o.Firefox) procs.Add("firefox");
            return Util.AskCloseApps(this, procs);
        }

        void StopBackup()
        {
            if (engine == null) return;
            if (engine is BackupEngine)
            {
                var r = MessageBox.Show(this, "Yedekleme durdurulsun mu?\n\nEvet: durdur, yarım yedeği sakla (sonra devam edilir)\nHayır: durdur ve yarım yedeği sil\nİptal: devam et", "Durdur", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                engine.DeleteOnCancel = r == DialogResult.No;
            }
            engine.Cancel = true;
        }

        // ================= GERİ YÜKLE =================
        void BuildRestore(Control p)
        {
            Lbl(p, "Yedek dosyası:", 10, 4, true);
            txtRFile = new TextBox { Left = 110, Top = 1, Width = 754, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle };
            var btnOpen = new Button { Text = "Aç...", Left = 870, Top = -1, Width = 110, Height = 26 };
            btnOpen.Click += (s, e) => OpenBackup();
            lblRInfo = new Label { Left = 10, Top = 32, Width = 970, Height = 18, Tag = "soluk" };
            p.Controls.AddRange(new Control[] { txtRFile, btnOpen, lblRInfo });

            Lbl(p, "Kullanıcılar — hedef kullanıcı en az bir kez oturum açmış olmalı", 10, 56, true);
            dgvUsers = MakeGrid(10, 76, 970, 100);
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "src", HeaderText = "Yedekteki kullanıcı", ReadOnly = true, Width = 200 });
            dgvUsers.Columns.Add(new DataGridViewComboBoxColumn { Name = "dst", HeaderText = "Hedef kullanıcı (bu PC)", Width = 220, FlatStyle = FlatStyle.Flat });
            foreach (var c in new[] { "Dosyalar", "Chrome", "Edge", "Firefox" })
                dgvUsers.Columns.Add(new DataGridViewCheckBoxColumn { Name = c, HeaderText = c, Width = 80 });
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "info", HeaderText = "Yedeklenen klasörler", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            dgvUsers.CurrentCellDirtyStateChanged += (s, e) => { if (dgvUsers.IsCurrentCellDirty) dgvUsers.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            dgvUsers.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 1) RemapPsts(); };
            dgvUsers.DataError += (s, e) => { e.ThrowException = false; };
            p.Controls.Add(dgvUsers);

            Lbl(p, "PST dosyaları — eski yerine konur (konum değiştirilebilir; aynı isim varsa eskisi .eski olarak kenara alınır)", 10, 182, true);
            dgvPst = MakeGrid(10, 202, 970, 70);
            dgvPst.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "Koy", Width = 45 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "orig", HeaderText = "Eski konum", ReadOnly = true, Width = 360 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "Boyut", ReadOnly = true, Width = 75 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "Konacağı yer (düzenlenebilir)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            p.Controls.Add(dgvPst);

            Lbl(p, "Ana dizin klasörleri — eski yerine konur (konum değiştirilebilir)", 10, 278, true);
            dgvRoot = MakeGrid(10, 298, 970, 58);
            dgvRoot.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "Koy", Width = 45 });
            dgvRoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "orig", HeaderText = "Eski konum", ReadOnly = true, Width = 435 });
            dgvRoot.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "Konacağı yer (düzenlenebilir)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            p.Controls.Add(dgvRoot);

            chkRMail = new CheckBox { Text = "Mail hesap listesini (Mail PassView) masaüstüne \"Mail Hesapları.txt\" olarak koy", Left = 10, Top = 360, AutoSize = true, Checked = true, Enabled = false };
            p.Controls.Add(chkRMail);

            btnRStart = new Button { Text = "Geri Yükle", Left = 10, Top = 382, Width = 150, Height = 34, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Enabled = false, Tag = "ana" };
            btnRStart.Click += (s, e) => StartRestore();
            btnRCancel = new Button { Text = "Durdur", Left = 166, Top = 382, Width = 80, Height = 34, Enabled = false };
            btnRCancel.Click += (s, e) => { if (engine != null) engine.Cancel = true; };
            prgR = new ProgressBar { Left = 254, Top = 387, Width = 726, Height = 24, Maximum = 1000, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            lblRStatus = new Label { Left = 10, Top = 422, Width = 970, Height = 18, AutoEllipsis = true, Tag = "soluk" };
            txtRLog = new TextBox
            {
                Left = 10, Top = 442, Width = 970, Height = 112, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.5f), BorderStyle = BorderStyle.FixedSingle,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            p.Controls.AddRange(new Control[] { btnRStart, btnRCancel, prgR, lblRStatus, txtRLog });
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

        List<string> restoreTargets = new List<string>();

        void LoadRestoreTargets()
        {
            restoreTargets = Util.GetUsers();
            var col = (DataGridViewComboBoxColumn)dgvUsers.Columns["dst"];
            col.Items.Clear();
            col.Items.Add("(atla)");
            foreach (var u in restoreTargets) col.Items.Add(u);
            foreach (DataGridViewRow r in dgvUsers.Rows)
            {
                var v = r.Cells["dst"].Value as string;
                if (v != null && !col.Items.Contains(v)) r.Cells["dst"].Value = "(atla)";
            }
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
            try { restoreManifest = RestoreEngine.ReadManifest(path); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Açılamadı", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
            txtRFile.Text = path;

            var m = restoreManifest;
            lblRInfo.Text = "Bilgisayar: " + m.Computer + "   Tarih: " + m.Date.ToString("dd.MM.yyyy HH:mm") + "   Kullanıcı: " + m.Users.Count +
                            "   PST: " + m.Psts.Count + "   Ana dizin klasörü: " + m.RootFolders.Count +
                            (m.HasMailList ? "   Mail listesi: var (" + m.MailUser + ")" : "");

            LoadRestoreTargets();
            dgvUsers.Rows.Clear();
            string me = Environment.UserName;
            foreach (var u in m.Users)
            {
                string dst = restoreTargets.FirstOrDefault(t => t.Equals(u.Name, StringComparison.OrdinalIgnoreCase));
                if (dst == null && m.Users.Count == 1) dst = restoreTargets.FirstOrDefault(t => t.Equals(me, StringComparison.OrdinalIgnoreCase));
                int r = dgvUsers.Rows.Add(u.Name, dst ?? "(atla)", u.Files, u.Chrome, u.Edge, u.Firefox, string.Join(", ", u.Folders));
                var row = dgvUsers.Rows[r];
                row.Tag = u;
                SetCellEnabled(row.Cells["Dosyalar"], u.Files);
                SetCellEnabled(row.Cells["Chrome"], u.Chrome);
                SetCellEnabled(row.Cells["Edge"], u.Edge);
                SetCellEnabled(row.Cells["Firefox"], u.Firefox);
            }

            dgvPst.Rows.Clear();
            foreach (var pe in m.Psts)
            {
                int r = dgvPst.Rows.Add(true, pe.OriginalPath, Util.FormatSize(pe.Size), pe.OriginalPath);
                dgvPst.Rows[r].Tag = pe;
            }
            RemapPsts();

            dgvRoot.Rows.Clear();
            foreach (var rf in m.RootFolders)
            {
                string orig = Path.Combine(m.RootDrive ?? "C:\\", rf);
                int r = dgvRoot.Rows.Add(true, orig, Path.Combine(Util.WinDrive, rf));
                dgvRoot.Rows[r].Tag = rf;
            }

            chkRMail.Enabled = m.HasMailList;
            chkRMail.Checked = m.HasMailList;
            btnRStart.Enabled = true;
            Boya(this);
            return true;
        }

        void SetCellEnabled(DataGridViewCell c, bool on)
        {
            if (on) return;
            c.Value = false;
            c.ReadOnly = true;
            c.Tag = "kapali";
            c.Style.BackColor = tema.Kenar;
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

        // Kullanıcı adı / sürücü değişirse PST konumunu kaydır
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
                        target = Path.Combine(Util.ProfileOf(dst), pe.OriginalPath.Substring(oldRoot.Length));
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

        void StartRestore()
        {
            if (restoreManifest == null) return;
            dgvUsers.EndEdit(); dgvPst.EndEdit(); dgvRoot.EndEdit();

            // Aynı yedeğin yarım geri yüklemesi varsa
            var st = RestoreEngine.ReadState(RestoreEngine.StateFile(txtRFile.Text));
            if (st != null)
            {
                var a = MessageBox.Show(this, "Bu yedeğin yarım kalmış bir geri yüklemesi var.\n\nEvet: kaldığı yerden devam et\nHayır: yeni seçimlerle baştan başla", "Geri Yükle", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.Yes) { ResumeRestore(st); return; }
            }

            var o = new RestoreOptions { ZipPath = txtRFile.Text, Manifest = restoreManifest };
            bool any = false;
            foreach (DataGridViewRow r in dgvUsers.Rows)
            {
                var u = (UserEntry)r.Tag;
                string dst = TargetFor(u.Name);
                if (dst == null) continue;
                var m = new RestoreUserMap
                {
                    Src = u, TargetProfile = Util.ProfileOf(dst),
                    Files = Cb(r.Cells["Dosyalar"]), Chrome = Cb(r.Cells["Chrome"]), Edge = Cb(r.Cells["Edge"]), Firefox = Cb(r.Cells["Firefox"])
                };
                if (m.Files || m.Chrome || m.Edge || m.Firefox) { o.Users.Add(m); any = true; }
            }
            foreach (DataGridViewRow r in dgvPst.Rows)
            {
                if (!Cb(r.Cells["on"])) continue;
                string t = (r.Cells["target"].Value as string ?? "").Trim();
                if (t.Length == 0) continue;
                o.Psts.Add(new RestorePst { Pst = (PstEntry)r.Tag, Target = t });
                any = true;
            }
            foreach (DataGridViewRow r in dgvRoot.Rows)
            {
                if (!Cb(r.Cells["on"])) continue;
                string t = (r.Cells["target"].Value as string ?? "").Trim();
                if (t.Length == 0) continue;
                o.Roots.Add(new RootMap { Folder = (string)r.Tag, Target = t });
                any = true;
            }
            if (chkRMail.Enabled && chkRMail.Checked)
            {
                string mu = TargetFor(restoreManifest.MailUser ?? "") ?? o.Users.Select(x => Path.GetFileName(x.TargetProfile)).FirstOrDefault() ?? Environment.UserName;
                o.MailDesktop = Path.Combine(Util.ProfileOf(mu), "Desktop");
                any = true;
            }
            if (!any) { MessageBox.Show(this, "Geri yüklenecek bir şey seçilmedi.", "Geri Yükle"); return; }

            if (!AskCloseR(o)) return;
            txtRLog.Clear();
            var eng = new RestoreEngine();
            RunEngine(eng, () => eng.Run(o, false), txtRLog, prgR, lblRStatus, btnRStart, btnRCancel);
        }

        void ResumeRestore(RestoreOptions st)
        {
            Sekme(false);
            if (txtRFile.Text != st.ZipPath && !LoadBackup(st.ZipPath)) return;
            if (!AskCloseR(st)) return;
            txtRLog.Clear();
            var eng = new RestoreEngine();
            RunEngine(eng, () => eng.Run(st, true), txtRLog, prgR, lblRStatus, btnRStart, btnRCancel);
        }

        bool AskCloseR(RestoreOptions o)
        {
            if (Util.IsPE) return true;
            var procs = new List<string>();
            if (o.Psts.Count > 0) procs.Add("outlook");
            if (o.Users.Any(u => u.Chrome)) procs.Add("chrome");
            if (o.Users.Any(u => u.Edge)) procs.Add("msedge");
            if (o.Users.Any(u => u.Firefox)) procs.Add("firefox");
            return Util.AskCloseApps(this, procs);
        }

        // ================= KALDIĞI YERDEN DEVAM =================
        void CheckResume()
        {
            // Yarım yedek
            var adaylar = new List<string>();
            string kayit = Ayar.Oku("YarimYedek", "");
            if (kayit.Length > 0) adaylar.Add(kayit);
            try { if (Directory.Exists(YedekKlasoru)) adaylar.AddRange(Directory.GetFiles(YedekKlasoru, "*.zip")); } catch { }
            foreach (var f in adaylar.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var plan = BackupEngine.ReadPlanIfIncomplete(f);
                if (plan == null) continue;
                bool buPc = Util.IsPE || plan.Computer == null || plan.Computer == Environment.MachineName;
                if (!buPc) continue;
                var r = MessageBox.Show(this, "Yarım kalmış bir yedek var:\n" + f + "\n\nKaldığı yerden devam edilsin mi?", "Kaldığı yerden devam", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes) { ResumeBackup(plan); return; }
                Ayar.Yaz("YarimYedek", "");
                break;
            }

            // Yarım geri yükleme
            var durumlar = new List<string>();
            string gk = Ayar.Oku("YarimGeriYukle", "");
            if (gk.Length > 0) durumlar.Add(gk);
            try { if (Directory.Exists(YedekKlasoru)) durumlar.AddRange(Directory.GetFiles(YedekKlasoru, "*.geriyukle.xml")); } catch { }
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
                if (r == DialogResult.Yes) { ResumeRestore(st); return; }
                RestoreEngine.ClearState(f);
                break;
            }
        }

        // ================= GÖRÜNÜM =================
        bool sekmeYedek = true;

        void Sekme(bool yedek)
        {
            sekmeYedek = yedek;
            pnlYedek.Visible = yedek; pnlGeri.Visible = !yedek;
            SekmeRenk();
        }

        void SekmeRenk()
        {
            foreach (var b in new[] { btnSekYedek, btnSekGeri })
            {
                bool aktif = (b == btnSekYedek) == sekmeYedek;
                b.BackColor = aktif ? tema.Vurgu : tema.Kart;
                b.ForeColor = aktif ? Color.White : tema.Yazi;
                b.FlatAppearance.BorderColor = aktif ? tema.Vurgu : tema.Kenar;
                b.FlatAppearance.BorderSize = 1;
            }
        }

        void TemaUygula(Tema t, bool kaydet)
        {
            tema = t;
            BackColor = t.Zemin;
            menu.BackColor = t.Kart; menu.ForeColor = t.Yazi;
            menu.Renderer = new ToolStripProfessionalRenderer(new MenuRenk(t));
            foreach (ToolStripMenuItem m in menu.Items)
            {
                m.ForeColor = t.Yazi;
                foreach (ToolStripItem a in m.DropDownItems) { a.BackColor = t.Kart; a.ForeColor = t.Yazi; }
            }
            miAcik.Checked = !t.Koyu; miKoyu.Checked = t.Koyu;
            Boya(this);
            SekmeRenk();
            if (kaydet) Ayar.Yaz("Tema", t.Koyu ? "koyu" : "acik");
        }

        void Boya(Control p)
        {
            var t = tema;
            foreach (Control c in p.Controls)
            {
                if (c is MenuStrip) continue;
                string tag = c.Tag as string;
                if (c is Button)
                {
                    var b = (Button)c;
                    if (tag == "sekme") continue;
                    b.FlatStyle = FlatStyle.Flat;
                    if (tag == "ana") { b.BackColor = t.Vurgu; b.ForeColor = Color.White; b.FlatAppearance.BorderSize = 0; }
                    else { b.BackColor = t.Kart; b.ForeColor = t.Yazi; b.FlatAppearance.BorderColor = t.Kenar; b.FlatAppearance.BorderSize = 1; }
                }
                else if (c is TextBox || c is ListBox || c is ListView || c is ComboBox)
                {
                    c.BackColor = t.Kart; c.ForeColor = t.Yazi;
                    var lv = c as ListView;
                    if (lv != null)
                        foreach (ListViewItem it in lv.Items)
                        {
                            var pi = it.Tag as PstItem;
                            it.ForeColor = pi != null && pi.IsOst ? t.Soluk : t.Yazi;
                        }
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
                else if (c is Label || c is CheckBox)
                {
                    c.ForeColor = tag == "soluk" ? t.Soluk : t.Yazi;
                    c.BackColor = Color.Transparent;
                }
                else if (c is Panel) c.BackColor = t.Zemin;
                if (c.HasChildren && !(c is DataGridView)) Boya(c);
            }
        }

        // ================= ORTAK =================
        void RunEngine(EngineBase eng, Action work, TextBox log, ProgressBar bar, Label status, Button start, Button cancel)
        {
            engine = eng;
            busy = true;
            start.Enabled = false; cancel.Enabled = true; bar.Value = 0;
            btnSekYedek.Enabled = btnSekGeri.Enabled = false;
            if (cmbDrive != null) cmbDrive.Enabled = false;
            eng.Log = s => BeginInvoke((Action)(() => { log.AppendText(s + Environment.NewLine); }));
            eng.Progress = (d, t, n) => BeginInvoke((Action)(() =>
            {
                bar.Value = t > 0 ? (int)Math.Min(1000, d * 1000 / t) : 1000;
                status.Text = Util.FormatSize(d) + " / " + Util.FormatSize(t) + "   " + n;
            }));
            var th = new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { eng.Log("HATA: " + ex.Message + " (Programı tekrar açınca kaldığı yerden devam edebilirsin.)"); }
                finally
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            busy = false; start.Enabled = true; cancel.Enabled = false; status.Text = "";
                            btnSekYedek.Enabled = btnSekGeri.Enabled = true;
                            if (cmbDrive != null) cmbDrive.Enabled = true;
                            if (!eng.Cancel) bar.Value = 1000;
                        }));
                    }
                    catch { }
                }
            }) { IsBackground = true };
            th.Start();
        }
    }
}

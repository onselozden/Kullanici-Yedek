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

        // Yedekle
        CheckedListBox clbUsers, clbFolders;
        CheckBox chkChrome, chkEdge, chkFirefox, chkMail;
        ListView lvPst;
        TextBox txtTarget, txtLog;
        Button btnStart, btnCancel;
        ProgressBar prg;
        Label lblStatus;

        // Geri yükle
        TextBox txtRFile, txtRLog;
        Label lblRInfo, lblRStatus;
        DataGridView dgvUsers, dgvPst;
        CheckBox chkRMail;
        Button btnRStart, btnRCancel;
        ProgressBar prgR;

        string mailpvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mailpv.exe");

        public MainForm()
        {
            Text = "Kullanıcı Yedek " + typeof(MainForm).Assembly.GetName().Version.ToString(2);
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(1000, 680);
            MinimumSize = new Size(1016, 719);
            StartPosition = FormStartPosition.CenterScreen;

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var tBackup = new TabPage("Yedekle");
            var tRestore = new TabPage("Geri Yükle");
            tabs.TabPages.Add(tBackup);
            tabs.TabPages.Add(tRestore);
            Controls.Add(tabs);

            BuildBackup(tBackup);
            BuildRestore(tRestore);

            Load += (s, e) => LoadUsers();
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show(this, "İşlem sürüyor. Çıkılsın mı?", "Uyarı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    e.Cancel = true;
                else if (engine != null) engine.Cancel = true;
            };
        }

        static Label Lbl(Control p, string t, int x, int y, bool bold = false)
        {
            var l = new Label { Text = t, Left = x, Top = y, AutoSize = true };
            if (bold) l.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            p.Controls.Add(l);
            return l;
        }

        // ================= YEDEKLE =================
        void BuildBackup(TabPage p)
        {
            Lbl(p, "Kullanıcılar", 10, 8, true);
            clbUsers = new CheckedListBox { Left = 10, Top = 28, Width = 280, Height = 112, CheckOnClick = true, IntegralHeight = false };
            p.Controls.Add(clbUsers);
            clbUsers.SelectedIndexChanged += (s, e) => LoadFolders();
            clbUsers.ItemCheck += (s, e) => BeginInvoke((Action)ScanPst);

            Lbl(p, "Klasörler (seçili kullanıcının)", 10, 148, true);
            clbFolders = new CheckedListBox { Left = 10, Top = 168, Width = 280, Height = 190, CheckOnClick = true, IntegralHeight = false };
            p.Controls.Add(clbFolders);
            clbFolders.ItemCheck += (s, e) =>
            {
                if (loading) return;
                var u = clbUsers.SelectedItem as string;
                if (u == null) return;
                var name = ((FolderItem)clbFolders.Items[e.Index]).Name;
                if (e.NewValue == CheckState.Checked) folderChecks[u].Add(name); else folderChecks[u].Remove(name);
            };

            Lbl(p, "Tarayıcılar / Mail", 300, 8, true);
            chkChrome = new CheckBox { Text = "Chrome", Left = 300, Top = 30, AutoSize = true, Checked = true };
            chkEdge = new CheckBox { Text = "Edge", Left = 390, Top = 30, AutoSize = true, Checked = true };
            chkFirefox = new CheckBox { Text = "Firefox", Left = 470, Top = 30, AutoSize = true, Checked = true };
            bool hasMpv = File.Exists(mailpvPath);
            chkMail = new CheckBox
            {
                Text = hasMpv ? "Mail hesapları (Mail PassView)" : "Mail hesapları (mailpv.exe programın yanında yok)",
                Left = 560, Top = 30, AutoSize = true, Checked = hasMpv, Enabled = hasMpv
            };
            p.Controls.AddRange(new Control[] { chkChrome, chkEdge, chkFirefox, chkMail });
            var note = Lbl(p, "Not: Chrome/Edge kayıtlı şifreleri format sonrası çözülemez (Windows'a bağlı). Yer imleri ve eklentiler gelir, geçmiş alınmaz. Firefox şifreleri dahil gelir.", 300, 55);
            note.ForeColor = Color.DimGray; note.AutoSize = false; note.Width = 680; note.Height = 18;

            Lbl(p, "Outlook dosyaları — yedeklenecek PST'leri işaretle (OST yedeklenmez)", 300, 80, true);
            lvPst = new ListView
            {
                Left = 300, Top = 100, Width = 680, Height = 222, View = View.Details, CheckBoxes = true,
                FullRowSelect = true, GridLines = true, HideSelection = false
            };
            lvPst.Columns.Add("Tür", 50);
            lvPst.Columns.Add("Dosya", 170);
            lvPst.Columns.Add("Konum", 280);
            lvPst.Columns.Add("Boyut", 75, HorizontalAlignment.Right);
            lvPst.Columns.Add("Durum", 100);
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

            var btnScan = new Button { Text = "Yeniden tara", Left = 300, Top = 328, Width = 110, Height = 28 };
            btnScan.Click += (s, e) => ScanPst();
            var btnAdd = new Button { Text = "PST ekle...", Left = 416, Top = 328, Width = 110, Height = 28 };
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
            var lblWhere = Lbl(p, "Taranan yerler: Belgeler, Masaüstü, OneDrive, AppData\\Local ve Roaming\\Microsoft\\Outlook", 535, 334);
            lblWhere.ForeColor = Color.DimGray;
            p.Controls.AddRange(new Control[] { btnScan, btnAdd });

            Lbl(p, "Yedek dosyası:", 10, 372, true);
            txtTarget = new TextBox { Left = 110, Top = 369, Width = 754 };
            var btnBrowse = new Button { Text = "Gözat...", Left = 870, Top = 367, Width = 110, Height = 26 };
            btnBrowse.Click += (s, e) => BrowseTarget();
            p.Controls.AddRange(new Control[] { txtTarget, btnBrowse });

            btnStart = new Button { Text = "YEDEKLE", Left = 10, Top = 402, Width = 150, Height = 34, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            btnStart.Click += (s, e) => StartBackup();
            btnCancel = new Button { Text = "İptal", Left = 166, Top = 402, Width = 80, Height = 34, Enabled = false };
            btnCancel.Click += (s, e) => { if (engine != null) engine.Cancel = true; };
            prg = new ProgressBar { Left = 254, Top = 407, Width = 726, Height = 24, Maximum = 1000 };
            lblStatus = new Label { Left = 10, Top = 442, Width = 970, Height = 18, AutoEllipsis = true };
            txtLog = new TextBox
            {
                Left = 10, Top = 462, Width = 970, Height = 180, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.5f), BackColor = Color.White,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom
            };
            p.Controls.AddRange(new Control[] { btnStart, btnCancel, prg, lblStatus, txtLog });
        }

        void LoadUsers()
        {
            clbUsers.Items.Clear();
            string me = Environment.UserName;
            foreach (var u in Util.GetUsers())
            {
                int i = clbUsers.Items.Add(u);
                if (u.Equals(me, StringComparison.OrdinalIgnoreCase)) clbUsers.SetItemChecked(i, true);
            }
            if (clbUsers.Items.Count > 0)
            {
                int sel = clbUsers.CheckedIndices.Count > 0 ? clbUsers.CheckedIndices[0] : 0;
                clbUsers.SelectedIndex = sel;
            }
            ScanPst();
            LoadRestoreTargets();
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
            // önceki işaretleri koru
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
                if (pi.IsOst) it.ForeColor = Color.Gray;
                lvPst.Items.Add(it);
                if (!pi.IsOst) it.Checked = !unchecked_.Contains(pi.Path);
            }
            lvPst.EndUpdate();
        }

        void BrowseTarget()
        {
            using (var d = new SaveFileDialog
            {
                Filter = "Yedek dosyası (*.zip)|*.zip",
                FileName = "Yedek_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".zip",
                Title = "Yedek nereye kaydedilsin? (Harici disk önerilir)"
            })
            {
                if (d.ShowDialog(this) == DialogResult.OK) txtTarget.Text = d.FileName;
            }
        }

        void StartBackup()
        {
            var users = CheckedUsers();
            var psts = lvPst.Items.Cast<ListViewItem>().Where(i => i.Checked && !((PstItem)i.Tag).IsOst).Select(i => ((PstItem)i.Tag).Path).ToList();
            if (users.Count == 0 && psts.Count == 0) { MessageBox.Show(this, "En az bir kullanıcı seç.", "Yedekle"); return; }
            if (string.IsNullOrWhiteSpace(txtTarget.Text)) BrowseTarget();
            if (string.IsNullOrWhiteSpace(txtTarget.Text)) return;

            string target = txtTarget.Text.Trim();
            if (!target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) target += ".zip";
            if (File.Exists(target) && MessageBox.Show(this, "Dosya var, üzerine yazılsın mı?\n" + target, "Yedekle", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (target.StartsWith(Util.UsersRoot, StringComparison.OrdinalIgnoreCase) &&
                MessageBox.Show(this, "Yedek, yedeklenen diskin üzerine kaydediliyor. Format öncesiyse harici disk seçmen gerekir.\n\nYine de devam edilsin mi?", "Uyarı", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            var o = new BackupOptions { Chrome = chkChrome.Checked, Edge = chkEdge.Checked, Firefox = chkFirefox.Checked, Mail = chkMail.Checked && chkMail.Enabled, Target = target, Psts = psts };
            foreach (var u in users)
            {
                EnsureFolders(u);
                o.Users.Add(new UserSel { Name = u, Profile = Util.ProfileOf(u), Folders = folderChecks[u].ToList() });
            }

            var procs = new List<string>();
            if (psts.Count > 0) procs.Add("outlook");
            if (o.Chrome) procs.Add("chrome");
            if (o.Edge) procs.Add("msedge");
            if (o.Firefox) procs.Add("firefox");
            if (!Util.AskCloseApps(this, procs)) return;

            txtLog.Clear();
            var eng = new BackupEngine();
            RunEngine(eng, () => eng.Run(o), txtLog, prg, lblStatus, btnStart, btnCancel);
        }

        // ================= GERİ YÜKLE =================
        void BuildRestore(TabPage p)
        {
            Lbl(p, "Yedek dosyası:", 10, 12, true);
            txtRFile = new TextBox { Left = 110, Top = 9, Width = 754, ReadOnly = true };
            var btnOpen = new Button { Text = "Aç...", Left = 870, Top = 7, Width = 110, Height = 26 };
            btnOpen.Click += (s, e) => OpenBackup();
            lblRInfo = new Label { Left = 10, Top = 40, Width = 970, Height = 18, ForeColor = Color.DimGray };
            p.Controls.AddRange(new Control[] { txtRFile, btnOpen, lblRInfo });

            Lbl(p, "Kullanıcılar — hedef kullanıcı en az bir kez oturum açmış olmalı", 10, 64, true);
            dgvUsers = MakeGrid(10, 84, 970, 140);
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "src", HeaderText = "Yedekteki kullanıcı", ReadOnly = true, Width = 200 });
            dgvUsers.Columns.Add(new DataGridViewComboBoxColumn { Name = "dst", HeaderText = "Hedef kullanıcı (bu PC)", Width = 220, FlatStyle = FlatStyle.Flat });
            foreach (var c in new[] { "Dosyalar", "Chrome", "Edge", "Firefox" })
                dgvUsers.Columns.Add(new DataGridViewCheckBoxColumn { Name = c, HeaderText = c, Width = 80 });
            dgvUsers.Columns.Add(new DataGridViewTextBoxColumn { Name = "info", HeaderText = "Yedeklenen klasörler", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            dgvUsers.CurrentCellDirtyStateChanged += (s, e) => { if (dgvUsers.IsCurrentCellDirty) dgvUsers.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            dgvUsers.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 1) RemapPsts(); };
            dgvUsers.DataError += (s, e) => { e.ThrowException = false; };
            p.Controls.Add(dgvUsers);

            Lbl(p, "PST dosyaları — yerine konacak (konum değiştirilebilir; aynı isim varsa eskisi .eski olarak kenara alınır)", 10, 232, true);
            dgvPst = MakeGrid(10, 252, 970, 120);
            dgvPst.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "Koy", Width = 45 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "orig", HeaderText = "Eski konum", ReadOnly = true, Width = 360 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = "Boyut", ReadOnly = true, Width = 75 });
            dgvPst.Columns.Add(new DataGridViewTextBoxColumn { Name = "target", HeaderText = "Konacağı yer (düzenlenebilir)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            p.Controls.Add(dgvPst);

            chkRMail = new CheckBox { Text = "Mail hesap listesini (Mail PassView) masaüstüne \"Mail Hesapları.txt\" olarak koy", Left = 10, Top = 378, AutoSize = true, Checked = true, Enabled = false };
            p.Controls.Add(chkRMail);

            btnRStart = new Button { Text = "GERİ YÜKLE", Left = 10, Top = 402, Width = 150, Height = 34, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Enabled = false };
            btnRStart.Click += (s, e) => StartRestore();
            btnRCancel = new Button { Text = "İptal", Left = 166, Top = 402, Width = 80, Height = 34, Enabled = false };
            btnRCancel.Click += (s, e) => { if (engine != null) engine.Cancel = true; };
            prgR = new ProgressBar { Left = 254, Top = 407, Width = 726, Height = 24, Maximum = 1000 };
            lblRStatus = new Label { Left = 10, Top = 442, Width = 970, Height = 18, AutoEllipsis = true };
            txtRLog = new TextBox
            {
                Left = 10, Top = 462, Width = 970, Height = 180, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.5f), BackColor = Color.White,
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
                BackgroundColor = Color.White, EditMode = DataGridViewEditMode.EditOnEnter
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
        }

        void OpenBackup()
        {
            using (var d = new OpenFileDialog { Filter = "Yedek dosyası (*.zip)|*.zip", Title = "Yedek dosyasını seç" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { restoreManifest = RestoreEngine.ReadManifest(d.FileName); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Açılamadı", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                txtRFile.Text = d.FileName;
            }
            var m = restoreManifest;
            lblRInfo.Text = "Bilgisayar: " + m.Computer + "   Tarih: " + m.Date.ToString("dd.MM.yyyy HH:mm") + "   Kullanıcı: " + m.Users.Count + "   PST: " + m.Psts.Count +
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

            chkRMail.Enabled = m.HasMailList;
            chkRMail.Checked = m.HasMailList;
            btnRStart.Enabled = true;
        }

        static void SetCellEnabled(DataGridViewCell c, bool on)
        {
            if (on) return;
            c.Value = false;
            c.ReadOnly = true;
            c.Style.BackColor = Color.Gainsboro;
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

        // Kullanıcı adı değişirse PST konumunu yeni profile kaydır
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
                r.Cells["target"].Value = target;
            }
        }

        void StartRestore()
        {
            if (restoreManifest == null) return;
            dgvUsers.EndEdit(); dgvPst.EndEdit();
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
                    Files = r.Cells["Dosyalar"].Value is bool && (bool)r.Cells["Dosyalar"].Value,
                    Chrome = r.Cells["Chrome"].Value is bool && (bool)r.Cells["Chrome"].Value,
                    Edge = r.Cells["Edge"].Value is bool && (bool)r.Cells["Edge"].Value,
                    Firefox = r.Cells["Firefox"].Value is bool && (bool)r.Cells["Firefox"].Value
                };
                if (m.Files || m.Chrome || m.Edge || m.Firefox) { o.Users.Add(m); any = true; }
            }
            foreach (DataGridViewRow r in dgvPst.Rows)
            {
                if (!(r.Cells["on"].Value is bool) || !(bool)r.Cells["on"].Value) continue;
                string t = (r.Cells["target"].Value as string ?? "").Trim();
                if (t.Length == 0) continue;
                o.Psts.Add(new RestorePst { Pst = (PstEntry)r.Tag, Target = t });
                any = true;
            }
            if (chkRMail.Enabled && chkRMail.Checked)
            {
                string mu = TargetFor(restoreManifest.MailUser ?? "") ?? Environment.UserName;
                o.MailDesktop = Path.Combine(Util.ProfileOf(mu), "Desktop");
                any = true;
            }
            if (!any) { MessageBox.Show(this, "Geri yüklenecek bir şey seçilmedi.", "Geri Yükle"); return; }

            var procs = new List<string>();
            if (o.Psts.Count > 0) procs.Add("outlook");
            if (o.Users.Any(u => u.Chrome)) procs.Add("chrome");
            if (o.Users.Any(u => u.Edge)) procs.Add("msedge");
            if (o.Users.Any(u => u.Firefox)) procs.Add("firefox");
            if (!Util.AskCloseApps(this, procs)) return;

            txtRLog.Clear();
            var eng = new RestoreEngine();
            RunEngine(eng, () => eng.Run(o), txtRLog, prgR, lblRStatus, btnRStart, btnRCancel);
        }

        // ================= ORTAK =================
        void RunEngine(EngineBase eng, Action work, TextBox log, ProgressBar bar, Label status, Button start, Button cancel)
        {
            engine = eng;
            busy = true;
            start.Enabled = false; cancel.Enabled = true; bar.Value = 0;
            eng.Log = s => BeginInvoke((Action)(() => { log.AppendText(s + Environment.NewLine); }));
            eng.Progress = (d, t, n) => BeginInvoke((Action)(() =>
            {
                bar.Value = t > 0 ? (int)Math.Min(1000, d * 1000 / t) : 1000;
                status.Text = Util.FormatSize(d) + " / " + Util.FormatSize(t) + "   " + n;
            }));
            var th = new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { eng.Log("HATA: " + ex.Message); }
                finally
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false; start.Enabled = true; cancel.Enabled = false; status.Text = "";
                        if (!eng.Cancel) bar.Value = 1000;
                    }));
                }
            }) { IsBackground = true };
            th.Start();
        }
    }
}

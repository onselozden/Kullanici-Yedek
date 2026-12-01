using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace KullaniciYedek
{
    class Tema
    {
        public Color Zemin, Kart, Yazi, Soluk, Vurgu, Kenar, Basari, Hata;
        public bool Koyu;
        public static readonly Tema Acik = new Tema { Zemin = Color.FromArgb(245, 247, 250), Kart = Color.White, Yazi = Color.FromArgb(20, 24, 31), Soluk = Color.FromArgb(110, 118, 130), Vurgu = Color.FromArgb(10, 92, 255), Kenar = Color.FromArgb(220, 224, 230), Basari = Color.FromArgb(0, 140, 70), Hata = Color.FromArgb(200, 40, 40), Koyu = false };
        public static readonly Tema KoyuT = new Tema { Zemin = Color.FromArgb(20, 24, 31), Kart = Color.FromArgb(32, 37, 46), Yazi = Color.FromArgb(235, 238, 243), Soluk = Color.FromArgb(150, 158, 170), Vurgu = Color.FromArgb(40, 115, 255), Kenar = Color.FromArgb(55, 62, 74), Basari = Color.FromArgb(60, 200, 120), Hata = Color.FromArgb(255, 90, 90), Koyu = true };
    }

    static class Logo
    {
        static Image img;
        public static Image Al()
        {
            if (img == null)
            {
                var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo96.png");
                if (s != null) img = Image.FromStream(s);
            }
            return img;
        }
        public static Icon Ikon()
        {
            try
            {
                var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.ico");
                if (s != null) return new Icon(s);
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { return null; }
        }
    }

    static class Ayar
    {
        const string Yol = @"Software\KullaniciYedek";
        public static string Oku(string ad, string vars)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(Yol)) { if (k != null) { var v = k.GetValue(ad) as string; if (v != null) return v; } } } catch { }
            return vars;
        }
        public static void Yaz(string ad, string deger) { try { using (var k = Registry.CurrentUser.CreateSubKey(Yol)) k.SetValue(ad, deger); } catch { } }
    }

    class MenuRenk : ProfessionalColorTable
    {
        Tema t;
        public MenuRenk(Tema t) { this.t = t; UseSystemColors = false; }
        public override Color MenuStripGradientBegin { get { return t.Kart; } }
        public override Color MenuStripGradientEnd { get { return t.Kart; } }
        public override Color ToolStripDropDownBackground { get { return t.Kart; } }
        public override Color ImageMarginGradientBegin { get { return t.Kart; } }
        public override Color ImageMarginGradientMiddle { get { return t.Kart; } }
        public override Color ImageMarginGradientEnd { get { return t.Kart; } }
        public override Color MenuItemSelected { get { return t.Kenar; } }
        public override Color MenuItemSelectedGradientBegin { get { return t.Kenar; } }
        public override Color MenuItemSelectedGradientEnd { get { return t.Kenar; } }
        public override Color MenuItemPressedGradientBegin { get { return t.Kenar; } }
        public override Color MenuItemPressedGradientEnd { get { return t.Kenar; } }
        public override Color MenuItemBorder { get { return t.Kenar; } }
        public override Color MenuBorder { get { return t.Kenar; } }
        public override Color CheckBackground { get { return t.Kenar; } }
        public override Color CheckSelectedBackground { get { return t.Kenar; } }
    }

    class HakkindaForm : Form
    {
        public HakkindaForm(Tema t)
        {
            Text = "Hakkında";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(340, 260);
            Font = new Font("Segoe UI", 10f);
            BackColor = t.Zemin;
            var ik = Logo.Ikon(); if (ik != null) Icon = ik;
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            var pb = new PictureBox { Image = Logo.Al(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(80, 80), Location = new Point(130, 20) };
            var ad = new Label { Text = "Kullanıcı Yedek", Font = new Font("Segoe UI", 13f, FontStyle.Bold), ForeColor = t.Yazi, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(0, 108), Size = new Size(340, 28) };
            var sur = new Label { Text = "Sürüm " + v.Major + "." + v.Minor, ForeColor = t.Soluk, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(0, 136), Size = new Size(340, 22) };
            var haz = new Label { Text = "Hazırlayan: Önsel Özden", Font = new Font("Segoe UI", 11f, FontStyle.Bold), ForeColor = t.Yazi, TextAlign = ContentAlignment.MiddleCenter, Location = new Point(0, 166), Size = new Size(340, 24) };
            var tamam = new Button { Text = "Tamam", DialogResult = DialogResult.OK, Size = new Size(100, 32), Location = new Point(120, 210), FlatStyle = FlatStyle.Flat, BackColor = t.Vurgu, ForeColor = Color.White };
            tamam.FlatAppearance.BorderSize = 0;
            AcceptButton = tamam; CancelButton = tamam;
            Controls.AddRange(new Control[] { pb, ad, sur, haz, tamam });
        }
    }
}

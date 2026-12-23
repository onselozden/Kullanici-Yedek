using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KullaniciYedek
{
    static class Ciz
    {
        public static GraphicsPath Yuvarlak(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // Açılış ekranındaki büyük kart düğme (Yedekle / Geri Yükle)
    class KartButon : Control
    {
        public string Baslik = "", Alt = "";
        public bool Yukari = true;
        public Tema T = Tema.Acik;
        bool uzerinde;

        public KartButon()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { uzerinde = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { uzerinde = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty);
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : T.Zemin);
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            bool vurgu = uzerinde || Focused;
            using (var p = Ciz.Yuvarlak(r, 14))
            {
                using (var b = new SolidBrush(T.Kart)) g.FillPath(b, p);
                using (var pen = new Pen(vurgu ? T.Vurgu : T.Kenar, vurgu ? 2f : 1f)) g.DrawPath(pen, p);
            }
            int cx = Width / 2, cy = (int)(Height * 0.34), rr = 34;
            using (var b = new SolidBrush(T.Vurgu)) g.FillEllipse(b, cx - rr, cy - rr, rr * 2, rr * 2);
            using (var pen = new Pen(Color.White, 6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                int top = cy - 16, bot = cy + 16;
                g.DrawLine(pen, cx, top, cx, bot);
                if (Yukari) g.DrawLines(pen, new[] { new Point(cx - 13, top + 13), new Point(cx, top), new Point(cx + 13, top + 13) });
                else g.DrawLines(pen, new[] { new Point(cx - 13, bot - 13), new Point(cx, bot), new Point(cx + 13, bot - 13) });
            }
            using (var f = new Font("Segoe UI", 16f, FontStyle.Bold))
            using (var b = new SolidBrush(T.Yazi))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(Baslik, f, b, new RectangleF(0, cy + rr + 14, Width, 34), sf);
            }
            using (var f = new Font("Segoe UI", 9.5f))
            using (var b = new SolidBrush(T.Soluk))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString(Alt, f, b, new RectangleF(16, cy + rr + 50, Width - 32, 60), sf);
            }
        }
    }

    // Sihirbaz adım çubuğu
    class AdimCubugu : Control
    {
        public string[] Adimlar = new string[0];
        public int Aktif;
        public Tema T = Tema.Acik;

        public AdimCubugu()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(T.Zemin);
            int n = Adimlar.Length;
            if (n == 0) return;
            int pad = 20, gap = 6;
            float w = (Width - pad * 2 - gap * (n - 1)) / (float)n;
            using (var fAkt = new Font("Segoe UI", 9f, FontStyle.Bold))
            using (var fPas = new Font("Segoe UI", 9f))
            {
                for (int i = 0; i < n; i++)
                {
                    float x = pad + i * (w + gap);
                    using (var b = new SolidBrush(i <= Aktif ? T.Vurgu : T.Kenar)) g.FillRectangle(b, x, 8, w, 4);
                    using (var b = new SolidBrush(i == Aktif ? T.Yazi : T.Soluk))
                        g.DrawString((i + 1) + ". " + Adimlar[i], i == Aktif ? fAkt : fPas, b, new RectangleF(x, 16, w, 20));
                }
            }
        }
    }

    // Sihirbazdaki açılır bölüm (başlık satırı + ayrıntı)
    class BolumKutusu : Panel
    {
        public readonly CheckBox Chk;
        public readonly Label Boyut;
        public readonly LinkLabel Ac;
        public readonly Panel Detay;
        public readonly Label Aciklama;
        public int DetayYukseklik;
        public Tema T = Tema.Acik;
        bool acik;

        public BolumKutusu(string baslik, string aciklama, Control detay, int detayYukseklik)
        {
            DetayYukseklik = detayYukseklik;
            Margin = new Padding(0, 0, 0, 8);
            Padding = new Padding(0);
            Chk = new CheckBox { Text = baslik, Left = 14, Top = 10, AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Checked = true };
            Aciklama = new Label { Text = aciklama, Left = 34, Top = 34, AutoSize = true, Tag = "soluk" };
            Boyut = new Label { Text = "", Top = 12, Width = 150, TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            Ac = new LinkLabel { Text = detay != null ? "Ayrıntı ▾" : "", Top = 34, AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            Detay = new Panel { Left = 14, Top = 60, Height = detayYukseklik, Visible = false, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            if (detay != null) { detay.Dock = DockStyle.Fill; Detay.Controls.Add(detay); }
            Controls.AddRange(new Control[] { Chk, Aciklama, Boyut, Ac, Detay });
            Ac.LinkClicked += (s, e) => Ayarla(!acik);
            Height = 60;
            Resize += (s, e) => Yerlestir();
            Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = Ciz.Yuvarlak(new Rectangle(0, 0, Width - 1, Height - 1), 10))
                {
                    using (var b = new SolidBrush(T.Kart)) e.Graphics.FillPath(b, p);
                    using (var pen = new Pen(T.Kenar)) e.Graphics.DrawPath(pen, p);
                }
            };
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        void Yerlestir()
        {
            Boyut.Left = Width - Boyut.Width - 14;
            Ac.Left = Width - Ac.PreferredWidth - 14;
            Detay.Width = Width - 28;
        }

        public void Ayarla(bool ac)
        {
            acik = ac && Detay.Controls.Count > 0;
            Detay.Visible = acik;
            Ac.Text = Detay.Controls.Count == 0 ? "" : acik ? "Gizle ▴" : "Ayrıntı ▾";
            Height = acik ? 60 + DetayYukseklik + 12 : 60;
            Yerlestir();
        }
    }
}

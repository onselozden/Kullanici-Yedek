using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace KullaniciYedek
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
#if NETFRAMEWORK
            Guncelleme.Basla();
#endif
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);

            foreach (var a in args)
                if (a.StartsWith("/base:", StringComparison.OrdinalIgnoreCase)) Util.AppDir = a.Substring(6).Trim('"');

            if (!YoneticiMi())
            {
                // NAS'tan (ağ sürücüsünden) açıldıysa UNC yolla yönetici olarak yeniden başlat
                string exe = Util.ToUnc(Application.ExecutablePath);
                string dir = Path.GetDirectoryName(exe);
                try { Process.Start(new ProcessStartInfo(exe, "\"/base:" + dir + "\"") { UseShellExecute = true, Verb = "runas", WorkingDirectory = dir }); }
                catch { MessageBox.Show("Program yönetici izniyle çalışmalı.", "Kullanıcı Yedek", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        static bool YoneticiMi()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }
}

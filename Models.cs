using System;
using System.Collections.Generic;

namespace KullaniciYedek
{
    public class BackupManifest
    {
        public string Computer;
        public DateTime Date;
        public string AppVersion;
        public string Customer;
        public string Kisi;
        public int FormatVersion = Bolum.FormatVersion;
        public string MailUser;
        public bool HasMailList;
        public bool HasPrinters;
        public List<string> Veritabanlari = new List<string>();
        public int WifiCount;
        public List<AgSurucu> AgSuruculeri = new List<AgSurucu>();
        public List<UserEntry> Users = new List<UserEntry>();
        public List<PstEntry> Psts = new List<PstEntry>();
        public string RootDrive;
        public List<string> RootFolders = new List<string>();
    }

    public class UserEntry
    {
        public string Name;
        public string ProfilePath;
        public bool Files;
        public bool Chrome;
        public bool Edge;
        public bool Firefox;
        public bool Imzalar, Notlar, Duzen;
        public List<string> Folders = new List<string>();
    }

    public class PstEntry
    {
        public string OriginalPath;
        public string ZipName;
        public string User;
        public long Size;
    }

    public class UserSel
    {
        public string Name;
        public string Profile;
        public List<string> Folders = new List<string>();      // eski planlar için
        public List<KlasorSec> Klasorler = new List<KlasorSec>();
    }

    // Yedeklenecek kullanıcı klasörü: Rel = profildeki yeri (ör. OneDrive\Belgeler), Canon = yedekteki adı (ör. Documents)
    public class KlasorSec
    {
        public string Rel;
        public string Canon;
        public List<string> Haric = new List<string>();        // Rel içinde atlanacak alt klasörler
    }

    public class BackupOptions
    {
        public List<UserSel> Users = new List<UserSel>();
        public bool Chrome, Edge, Firefox, Mail, Yazicilar, PcBilgi, Programlar, Imzalar, Notlar, Duzen, SqlServisDurdur;
        public List<SqlSec> Veritabanlari = new List<SqlSec>();
        public List<string> Psts = new List<string>();
        public string RootDrive;
        public List<string> RootFolders = new List<string>();
        public string Target;
        public string Computer;
        public string MailUser;
        public string Customer;
        public string Kisi;
    }

    public class RestoreUserMap
    {
        public UserEntry Src;
        public string TargetProfile;
        public bool Files, Chrome, Edge, Firefox, Imzalar, Notlar, Duzen;
    }

    public class RestorePst
    {
        public PstEntry Pst;
        public string Target;
    }

    public class RestoreOptions
    {
        public string ZipPath;
        public BackupManifest Manifest;
        public List<RestoreUserMap> Users = new List<RestoreUserMap>();
        public List<RestorePst> Psts = new List<RestorePst>();
        public string MailDesktop;
        public bool Yazicilar, Wifi;
        public string SqlKlasor;
        public List<AgHedef> AgSuruculeri = new List<AgHedef>();
        public List<RootMap> Roots = new List<RootMap>();
        public bool Renamed;
    }

    public class AgHedef
    {
        public string Profil;
        public List<AgSurucu> Suruculer = new List<AgSurucu>();
    }

    public class RootMap
    {
        public string Folder;
        public string Target;
    }

    public static class Paths
    {
        public const string Chrome = @"AppData\Local\Google\Chrome\User Data";
        public const string Edge = @"AppData\Local\Microsoft\Edge\User Data";
        public const string Firefox = @"AppData\Roaming\Mozilla\Firefox";
        public const string OutlookOrtak = @"AppData\Roaming\Microsoft";
        public static readonly string[] ImzaKlasorleri = { "Signatures", "İmzalar" };   // Türkçe Outlook "İmzalar" kullanır
        public const string RoamCache = @"AppData\Local\Microsoft\Outlook\RoamCache";
        public const string Notlar = @"AppData\Local\Packages\Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe\LocalState";
    }
}

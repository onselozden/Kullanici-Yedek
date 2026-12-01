# Kullanıcı Yedek

Format öncesi kullanıcı yedeği alıp format sonrası geri koyan Windows programı. Yedek tek bir `.zip` dosyası olur.

**Yedekle**
- Kullanıcı seçilir (birden fazla olabilir), her kullanıcı için klasörler listeden seçilir (Masaüstü, Belgeler, İndirilenler, Resimler, Videolar, Müzik, Sık Kullanılanlar varsayılan işaretli). AppData yedeklenmez.
- Chrome, Edge, Firefox profilleri (önbellek ve geçmiş hariç; yer imleri, eklentiler, ayarlar gelir).
- Outlook: Belgeler, Masaüstü, OneDrive ve `AppData\Local|Roaming\Microsoft\Outlook` taranır; bulunan PST'ler konumuyla listelenir, hangisinin yedekleneceği işaretlenir. OST'ler "OST – yedeklenmez" diye gösterilir.
- Mail hesapları: `mailpv.exe` (NirSoft Mail PassView) programın yanındaysa `/stext` ile alınır (sadece programı çalıştıran kullanıcının hesapları).

**Geri Yükle**
- Yedek açılır, her yedekteki kullanıcı bu PC'deki bir kullanıcıya eşlenir.
- Dosyalar, tarayıcı profilleri (mevcut profil `.eski_tarih` olarak kenara alınır) ve PST'ler eski konumuna konur (kullanıcı adı değiştiyse konum otomatik kaydırılır, elle değiştirilebilir).
- Mail listesi masaüstüne `Mail Hesapları.txt` olarak konur.

Not: Chrome/Edge kayıtlı şifreleri Windows'a (DPAPI) bağlı olduğu için format sonrası açılmaz.

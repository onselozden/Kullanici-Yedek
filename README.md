# Kullanıcı Yedek

<img src="assets/logo.png" width="96">

Format öncesi kullanıcı verilerini **tek bir ZIP dosyasına** alan, format sonrası aynı programla geri yükleyen Windows programı. **Elektrik kesilirse kaldığı yerden devam eder.**

**İndir:** [Releases](../../releases/latest)
- `KullaniciYedek.exe` — Windows'ta / NAS'tan çalıştırmak için (küçük, .NET Framework 4.8)
- `KullaniciYedek-PE.exe` — PE'de çalıştırmak için (.NET gerektirmez, büyük)

Mail hesapları için `mailpv.exe` (NirSoft Mail PassView) exe'nin yanına konmalı.

## Özellikler

### Yedekle
- **Kullanıcı seçimi:** Bilgisayardaki Windows kullanıcıları listelenir, bir veya birden fazlası seçilir.
- **Klasör seçimi:** Her kullanıcının klasörleri ayrı listelenir. Masaüstü, Belgeler, İndirilenler, Resimler, Videolar, Müzik, Sık Kullanılanlar varsayılan işaretli gelir. AppData yedeklenmez.
- **C:\ ana dizin klasörleri:** C:\ altındaki sistem dışı klasörler listelenir, istenenler işaretlenir. Yedekte kullanıcı dosyalarından **ayrı bölümde** tutulur, geri yüklemede kendi yerine konur.
- **Tarayıcılar:** Chrome, Edge, Firefox profilleri. Yer imleri, eklentiler, ayarlar alınır; **önbellek ve geçmiş alınmaz**. Firefox kayıtlı şifreleri de gelir.
- **Outlook PST:** Belgeler, Masaüstü, OneDrive ve `AppData\Local|Roaming\Microsoft\Outlook` taranır.
  - Bulunan her dosya türü, adı, konumu ve boyutuyla listelenir; her PST için yedeklensin / yedeklenmesin seçilir.
  - OST dosyaları "OST – yedeklenmez" olarak gri gösterilir.
  - Başka yerdeki PST'ler "PST ekle" ile eklenir.
- **Mail hesapları:** `mailpv.exe` yanındaysa hesaplar ve şifreler yedeğe eklenir (programı çalıştıran kullanıcının hesapları; PE'de alınamaz).
- **Açık programlar:** Outlook / Chrome / Edge / Firefox açıksa kapatılsın mı diye sorar.
- **Tek dosya, standart ZIP:** Her şey tek `.zip` dosyasına yazılır. Çift tıklayınca Windows'ta açılır (7-Zip / WinRAR da açar); içinde `Kullanıcılar`, `Ana Dizin`, `Outlook PST`, `Mail` klasörleri görünür. Varsayılan konum exe'nin yanındaki `Yedekler` klasörüdür (NAS'tan çalışınca yedek doğrudan NAS'a gider).
- Zaten sıkıştırılmış dosyalar (fotoğraf, video, arşiv) sıkıştırılmadan eklenir.
- Kullanımdaki dosyalar ve indirilmemiş OneDrive dosyaları atlanır, kayıtta gösterilir.

### Geri Yükle
- Yedek açılır; bilgisayar adı, tarih, kullanıcı, PST ve ana dizin klasörü sayısı gösterilir.
- **Kullanıcı eşleme:** Yedekteki her kullanıcı bu bilgisayardaki bir kullanıcıya eşlenir (aynı isim otomatik seçilir). Hedef kullanıcının en az bir kez oturum açmış olması gerekir.
- Her kullanıcı için Dosyalar / Chrome / Edge / Firefox ayrı ayrı seçilir.
- **Tarayıcılar:** Mevcut profil silinmez, `.eski_<tarih>` olarak kenara alınır.
- **PST:** Eski konumuna konur. Kullanıcı adı / sürücü değiştiyse yol otomatik düzeltilir; konum elle değiştirilebilir. Aynı isimde dosya varsa eskisi `.eski_<tarih>` olarak kenara alınır. Outlook'a ekleme / hesap kurulumu elle yapılır.
- **Ana dizin klasörleri:** Eski yerine (`C:\Klasör`) konur, konum değiştirilebilir.
- **Mail listesi:** Hedef kullanıcının masaüstüne `Mail Hesapları.txt` olarak konur.

### Kaldığı yerden devam
- Yedek her dosya bitince tamamlanmış olarak işaretlenir; devam ederken son yazılan dosyalar CRC ile doğrulanır. Elektrik kesilir, bilgisayar kapanır ya da "Durdur" denirse, program tekrar açılınca **"Yarım kalmış bir yedek var, devam edilsin mi?"** diye sorar, yazılmış dosyaları atlayıp devam eder.
- Geri yükleme hangi dosyaların bittiğini yedeğin yanına (`.geriyukle.xml`) kaydeder; tekrar açılınca devam etmeyi önerir.
- Yarım yedek geri yüklenemez ve Windows'ta açılmaz; önce tamamlanması gerekir.
- Bu sürümden (v1.3) itibaren alınan yedekler sonraki sürümlerle de açılır.

### NAS / PE
- **NAS'tan çalıştırma:** Ağ sürücüsünden (ör. `Z:\`) açılınca yönetici izni isterken kendini UNC yolla (`\\nas\...`) açar; `mailpv.exe` ve `Yedekler` klasörü bulunur.
- **PE:** `KullaniciYedek-PE.exe` kullanılır. Üstte **Windows sürücüsü** seçimi çıkar (PE'de sürücü harfleri değişebilir). Mail hesapları PE'de alınamaz.

### Görünüm
- **Tema** menüsü: Beyaz (açık) / Siyah (koyu). Seçim kaydedilir.
- **Hakkında**: logo, sürüm, "Hazırlayan: Önsel Özden".

## Notlar
- Yönetici olarak çalışır.
- Chrome/Edge kayıtlı şifreleri Windows'a (DPAPI) bağlı olduğundan format sonrası açılmaz.
- Uzun dosya yolları ve çok büyük yedekler desteklenir.
- Pencere ekrana göre kendini küçültür, boyutlandırılabilir ve tam ekran yapılabilir; ekran çok küçükse kaydırma çubuğu çıkar.

## Derleme
GitHub Actions her `main` push'unda iki exe'yi derler ve csproj'daki sürümle (`<Version>`) release'i oluşturur/günceller.

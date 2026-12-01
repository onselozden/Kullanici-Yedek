# Kullanıcı Yedek

<img src="assets/logo.png" width="96">

Format öncesi kullanıcı verilerini **tek bir .zip dosyasına** yedekleyen, format sonrası aynı programla geri yükleyen Windows programı.

**İndir:** [Releases](../../releases/latest) → `KullaniciYedek.exe`
Mail hesapları için `mailpv.exe` (NirSoft Mail PassView) exe'nin yanına konmalı.

## Özellikler

### Yedekle
- **Kullanıcı seçimi:** Bilgisayardaki Windows kullanıcıları listelenir, bir veya birden fazlası seçilir.
- **Klasör seçimi:** Her kullanıcının klasörleri ayrı listelenir. Masaüstü, Belgeler, İndirilenler, Resimler, Videolar, Müzik, Sık Kullanılanlar varsayılan işaretli gelir; diğerleri elle eklenir. AppData yedeklenmez.
- **Tarayıcılar:** Chrome, Edge, Firefox profilleri. Yer imleri, eklentiler, ayarlar alınır; **önbellek ve geçmiş alınmaz**. Firefox kayıtlı şifreleri de gelir.
- **Outlook PST:** Belgeler, Masaüstü, OneDrive, `AppData\Local\Microsoft\Outlook` ve `AppData\Roaming\Microsoft\Outlook` taranır.
  - Bulunan her dosya türü, adı, konumu ve boyutuyla listelenir.
  - Her PST için yedeklensin / yedeklenmesin seçilir.
  - OST dosyaları "OST – yedeklenmez" olarak gri gösterilir.
  - Başka yerdeki PST'ler "PST ekle" ile eklenir.
- **Mail hesapları:** `mailpv.exe` yanındaysa hesaplar ve şifreler metin dosyası olarak yedeğe eklenir (programı çalıştıran kullanıcının hesapları).
- **Açık programlar:** Outlook / Chrome / Edge / Firefox açıksa kapatılsın mı diye sorar.
- **Tek dosya:** Her şey `Yedek_<PC>_<tarih>.zip` içine yazılır. Fotoğraf, video, arşiv gibi zaten sıkıştırılmış dosyalar sıkıştırılmadan eklenir (hızlı).
- Kullanımdaki dosyalar ve indirilmemiş OneDrive dosyaları atlanır, kayıtta gösterilir.
- İlerleme çubuğu, kayıt penceresi, İptal (yarım yedek silinir).

### Geri Yükle
- Yedek dosyası açılır; bilgisayar adı, tarih, kullanıcı ve PST sayısı gösterilir.
- **Kullanıcı eşleme:** Yedekteki her kullanıcı bu bilgisayardaki bir kullanıcıya eşlenir (aynı isim otomatik seçilir). Hedef kullanıcının en az bir kez oturum açmış olması gerekir.
- Her kullanıcı için Dosyalar / Chrome / Edge / Firefox ayrı ayrı seçilir.
- **Tarayıcılar:** Mevcut profil silinmez, `.eski_<tarih>` olarak kenara alınır.
- **PST:** Eski konumuna konur. Kullanıcı adı değiştiyse yol otomatik düzeltilir; konum elle de değiştirilebilir. Aynı isimde dosya varsa eskisi `.eski_<tarih>` olarak kenara alınır. Outlook'a ekleme / hesap kurulumu elle yapılır.
- **Mail listesi:** Hedef kullanıcının masaüstüne `Mail Hesapları.txt` olarak konur.

### Görünüm
- **Tema** menüsü: Beyaz (açık) / Siyah (koyu). Seçim kaydedilir, program açılışta aynı temayla başlar.
- **Hakkında**: logo, sürüm, "Hazırlayan: Önsel Özden".

## Notlar
- Yönetici olarak çalışır (diğer kullanıcıların klasörlerine erişmek için).
- Chrome/Edge kayıtlı şifreleri Windows'a (DPAPI) bağlı olduğundan format sonrası açılmaz.
- Uzun dosya yolları desteklenir, 4 GB üzeri yedek (Zip64) desteklenir.
- .NET Framework 4.8 (Windows 10/11'de hazır gelir), tek exe.

## Derleme
GitHub Actions her `main` push'unda derler ve csproj'daki sürümle (`<Version>`) release'i oluşturur/günceller.

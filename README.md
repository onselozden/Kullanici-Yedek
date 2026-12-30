# Kullanıcı Yedek

<img src="assets/logo.png" width="96">

Format öncesi kullanıcı verilerini **tek bir ZIP dosyasına** alan, format sonrası aynı programla geri yükleyen Windows programı. **Elektrik kesilirse kaldığı yerden devam eder.**

**İndir:** [Releases](../../releases/latest)
- `KullaniciYedek.zip` — Windows'ta / NAS'tan çalıştırmak için (küçük, .NET Framework 4.8)
- `KullaniciYedek-PE.zip` — PE'de çalıştırmak için (.NET gerektirmez, büyük)

Mail hesapları için `mailpv.exe` (NirSoft Mail PassView) exe'nin yanına konmalı.

## Özellikler

Açılışta iki büyük kart var: **Yedekle** ve **Geri Yükle**. İkisi de adım adım ilerleyen bir sihirbaz.

### Yedekle (5 adım)
1. **Kullanıcı** — Windows kullanıcıları seçilir (PE'de Windows sürücüsü de). İsteğe bağlı **müşteri / firma adı** yazılır; yedek `Yedekler\<müşteri>` klasörüne kaydedilir, dosya adına eklenir.
2. **Ne yedeklensin** — Bölümler, her birinin **boyutuyla** (arka planda hesaplanır), "Ayrıntı" ile içi düzenlenir:
   - **Kullanıcı klasörleri** (Masaüstü, Belgeler, İndirilenler, Resimler… varsayılan işaretli; AppData hariç)
   - **Outlook PST** — Belgeler, Masaüstü, OneDrive ve `AppData\Local|Roaming\Microsoft\Outlook` taranır; her PST konumu ve boyutuyla listelenir, yedeklensin/yedeklenmesin seçilir; OST'ler "OST – yedeklenmez" diye gösterilir; başka yerdeki PST elle eklenir.
   - **Tarayıcılar** — Chrome, Edge, Firefox (yer imleri, eklentiler, ayarlar; geçmiş ve önbellek alınmaz; Firefox şifreleri gelir)
   - **C:\ ana dizin klasörleri** — sistem dışı klasörler, yedekte ayrı bölümde
   - **Mail hesapları** — `mailpv.exe` yanındaysa (PE'de alınamaz)
   - **Ağ sürücüleri, Wi-Fi ve anahtarlar** — ağ sürücüsü adresleri, Wi-Fi şifreleri, Windows / Office / BitLocker anahtarları, yazıcı ve disk listesi; zip içinde `PC Bilgileri.txt`
   - **SQL Server veritabanları** (Logo, Netsis, Mikro…) — her biri `.bak` olarak alınır ve doğrulanır. Windows girişi olmazsa sa şifresi istenir (kaydedilmez); şifre yoksa servis durdurulup MDF/LDF kopyalanabilir. PE'de dosya kopyası alınır. Geri yüklerken `C:\\SQL Yedekleri` klasörüne çıkarılır.
   - **Outlook imzaları, otomatik tamamlama, Yapışkan Notlar ve masaüstü simge konumları**
   - Bilgisayar adı, domain ve kullanıcıların domain hesapları (`PC Bilgileri.txt`)
   - İlk sayfada bilgisayar özeti (model, seri no, Windows, disk, BitLocker, SQL, yazıcı), kullanıcı boyutları ve son yedekler; firma adı ve kullanan kişi isteğe bağlı
   - Kurulu program listesi (`Kurulu Programlar.txt`) ve elle verilmiş IP / DNS ayarları
   - **Yazıcılar** — sürücüleri ve portlarıyla (Windows'un PrintBrm aracıyla; PE'de ve bu aracın olmadığı sürümlerde alınamaz, listesi yazılır)
3. **Nereye** — sürücü listesi fiziksel disk, GPT/MBR ve boş alanla gösterilir, bilgisayarın EFI mi Legacy mi olduğu yazar; Windows ile aynı fiziksel disk kırmızıdır. BitLocker aktifse üstte uyarı çıkar. klasör ve dosya adı; **hedefteki boş alan** seçilen boyutla karşılaştırılır, yetmeyecekse uyarır. **Bitince bilgisayarı kapat** seçeneği (60 sn geri sayım, iptal edilebilir).
4. **Özet** — seçilenlerin listesi ve toplam boyut, **Başlat**.
5. **İlerleme** — yüzde, hız, kalan süre, o an işlenen dosya; ayrıntılı kayıt açılıp kapanır. Bitince **Klasörü aç** / **Raporu aç**.

**Rapor:** Yedeğin yanına `<ad>_rapor.txt` yazılır (ne alındı, atlanan dosyalar); aynısı zip içinde `_yedek\rapor.txt`.

**Tek dosya, standart ZIP:** Çift tıklayınca Windows'ta açılır (7-Zip / WinRAR da açar); içinde `Kullanıcılar`, `Ana Dizin`, `Outlook PST`, `Mail` klasörleri görünür. Varsayılan konum exe'nin yanındaki `Yedekler` klasörü (NAS'tan çalışınca yedek doğrudan NAS'a gider).

### Geri Yükle (5 adım)
1. **Yedek dosyası** — seçilir; bilgisayar, tarih, müşteri, içerik özeti gösterilir.
2. **Kullanıcılar** — yedekteki kullanıcılar bu PC'deki kullanıcılarla otomatik eşlenir (aynı isim), istenirse değiştirilir.
3. **Ne geri yüklensin** — kullanıcı başına Dosyalar / Chrome / Edge / Firefox; PST'ler ve ana dizin klasörleri konacakları yerle (düzenlenebilir); mail listesi masaüstüne.
4. **Özet** — Başlat (bitince kapat seçeneği).
5. **İlerleme**.

Var olan tarayıcı profilleri ve aynı isimli PST'ler silinmez, `.eski_<tarih>` olarak kenara alınır.

### OneDrive
- OneDrive açıksa program bunu görür: OneDrive'a taşınmış **Masaüstü, Belgeler, Resimler, Müzik, Videolar** klasörleri listede normal adlarıyla, "(OneDrive'da)" notuyla çıkar; OneDrive'daki diğer dosyalar ayrı satırda.
- Bilgisayara **indirilmiş** OneDrive dosyaları yedeklenir (PE'de de okunur).
- **Bulutta olup indirilmemiş** dosyalar alınmaz; sayısı ve boyutu sihirbazda, özette, bitiş ekranında gösterilir, tek tek **raporda listelenir**.
- **Geri yüklerken** OneDrive klasörleri soru sormadan **normal Masaüstü / Belgeler / Resimler** klasörlerine konur (eski yedeklerde de). PST'ler de buna göre yerleşir.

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
- Pencere ekrana göre kendini küçültür, boyutlandırılabilir; sayfalar gerekirse kaydırılır.
- **Hakkında**: logo, sürüm, "Hazırlayan: Önsel Özden".

## Notlar
- Yönetici olarak çalışır.
- Chrome/Edge kayıtlı şifreleri Windows'a (DPAPI) bağlı olduğundan format sonrası açılmaz.
- Uzun dosya yolları ve çok büyük yedekler desteklenir.

## Güncelleme
Windows sürümü açılınca yeni sürüme kendisi bakar. Yeni sürüm varsa sağ üstte mavi **Güncelle** düğmesi çıkar; basınca indirir, kendini yeniler ve yeniden açılır. Yedekler ve ayarlar yerinde kalır. PE sürümü elle güncellenir.

## Derleme
GitHub Actions her `main` push'unda iki exe'yi derler ve csproj'daki sürümle (`<Version>`) release'i oluşturur; sürüm değişmediyse yeni yayın çıkmaz.

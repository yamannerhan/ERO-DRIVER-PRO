# ERO DRIVER PRO

Premium Windows masaüstü uygulaması (.NET 8 / WPF). Arayüz tamamen Türkçedir.
Depo: https://github.com/yamannerhan/ERO-DRIVER-PRO

## Durum — Aşama 1 (bu sürüm)

| Modül | Durum |
|---|---|
| Altın/siyah tema, animasyonlar, özel pencere çerçevesi | Yazıldı |
| Genel Bakış ekranı (1. görsel) | Yazıldı |
| Sistem Taraması ekranı (3. görsel) | Yazıldı |
| Gerçek donanım okuma (WMI) ve canlı CPU/RAM/Disk izleme | Yazıldı |
| Sürücü taraması (PnP, hatalı/eksik aygıt) | Yazıldı (yalnızca okuma) |
| Geçici dosya boyutu ölçümü | Yazıldı (silme YOK) |
| Gizli lisans altyapısı (varsayılan sınırsız) | Yazıldı, arayüzde görünmez |
| Gizli GitHub sürüm denetimi | Yazıldı, arayüzde görünmez |
| Animasyonlu Türkçe Setup sihirbazı, GitHub Actions | Yazıldı; CI derliyor, **kurulum Windows'ta elle test edilmedi** |
| Sürücü Merkezi, İndirme Merkezi, DLL, Bakım, Oyun, OBS, Yazılım, EROAI | **Henüz yazılmadı** (ekranlarda "Aşama N" olarak görünür) |

Dürüstlük notları:
- DLL Analizi, Oyun Optimizasyonu, Sistem Onarımı aşamaları tarama ekranında "Yakında" görünür; sahte sonuç üretilmez.
- GPU kullanım yüzdesi henüz okunmuyor (Aşama 2), bu yüzden "—" gösterilir.
- "Güncellenmesi gereken sürücü" sayısı çevrimiçi sürücü veritabanı gerektirir; Aşama 2'de eklenecek.
- Uygulama simgesi (.ico) ve gerçek logo/araba görselleri henüz eklenmedi; "E" harfi geçici logodur.

## Derleme (Windows, .NET 8 SDK)

```powershell
dotnet restore tests/EroDriverPro.Tests/EroDriverPro.Tests.csproj
dotnet build src/EroDriverPro/EroDriverPro.csproj -c Release
dotnet test tests/EroDriverPro.Tests/EroDriverPro.Tests.csproj -c Release
dotnet publish src/EroDriverPro/EroDriverPro.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish
```

## Setup.exe

Setup, kendi animasyonlu Türkçe sihirbazıdır (`src/EroDriverPro.Setup`): karşılama, klasör ve kısayol seçimi, gerçek ilerlemeli kurulum, bitiş. Güncelleme (üzerine kurma) ve Windows "Uygulamalar" listesinden kaldırma desteklenir. Kullanıcı verileri (`%LOCALAPPDATA%\EroDriverPro`) kaldırmada korunur.

GitHub'da **Actions → CI** her push'ta Setup.exe üretir (artifact). **Actions → Test sürümü yayınla** ise onu *ön sürüm* olarak Releases'a koyar (kararlı kanala dokunmaz).

## Lisans altyapısı (gizli)

Ortam değişkenleri (varsayılanlar): `LICENSE_MODE=UNLIMITED`, `LICENSE_UI_VISIBLE=false`, `LICENSE_VALIDATION_REQUIRED=false`.
Uzak doğrulama sunucusu **henüz yoktur**; `IRemoteLicenseApi` yalnızca sözleşmedir. `UNLIMITED` dışındaki bir mod istenirse doğrulayıcı olmadığından uygulama sınırsız modda çalışır ve günlüğe uyarı yazar.

## Güncelleme altyapısı (gizli)

`GitHubUpdateService` yalnızca `releases/latest` üzerinden sürüm denetimi yapar ve hiçbir yerden çağrılmaz. İndirme, doğrulama, kurulum ve geri alma sonraki aşamadadır.

## Sürüm yayınlama

`release.yml` elle çalıştırılır, `ONAYLIYORUM` yazılmasını ister ve ayrıca `production` ortamı onayı bekler (depo ayarlarından zorunlu onaylayıcı ekleyin). Test yapılmamış sürüm kararlı kanala otomatik çıkmaz.

## Günlükler

`%LOCALAPPDATA%\EroDriverPro\logs`

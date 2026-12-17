# Üçüncü Taraf Bildirimleri

Aşama 1'de aşağıdaki NuGet paketleri kullanılır (her ikisi de MIT lisanslıdır):
- System.Management 8.0.0
- System.Diagnostics.PerformanceCounter 8.0.0

Test projesi: xunit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT).

## Planlanan entegrasyonlar (henüz koda dahil edilmedi)
| Proje | Lisans | Yaklaşım |
|---|---|---|
| OpenDriverUpdater | MIT | Aşama 2'de lisansı depoda doğrulanarak değerlendirilecek |
| Snappy Driver Installer Origin | GPLv3 | Kaynak gömülmeyecek; ayrı süreç olarak değerlendirilecek |
| Driver Store Explorer | Depoda doğrulanacak | Silme işlemleri riskli; yalnızca onaylı |
| Dependencies | MIT | Teşhis aracı olarak Aşama 3 |
| OBS Studio | GPL-2.0 | Gömülmez; ayrı uygulama olarak çağrılır |
| winget-cli | MIT | Sistemdeki winget çağrılır |

Lisans bilgileri kaynak arşivindeki README_TR.md'den alınmıştır; entegrasyondan önce her depoda yeniden doğrulanmalıdır.

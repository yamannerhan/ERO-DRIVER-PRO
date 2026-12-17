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

## Pakete dahil edilen üçüncü taraf bileşenler (Aşama 3)

### Dependencies — lucasg/Dependencies v1.11.1
- Lisans: MIT (metin: `tools/Dependencies/LICENSE.md`, kaynak: `third_party/Dependencies-LICENSE.md`)
- Kullanım: DLL Merkezi'nin bağımlılık analiz motoru; ayrı bir süreç olarak (`Dependencies.exe -chain`) çalıştırılır.
- Kaynak: https://github.com/lucasg/Dependencies — arşiv derleme sırasında resmî sürümden indirilir ve SHA-256 ile doğrulanır
  (`7D22DC00F1C09FD4415D48AD74D1CF801893E83B9A39944B0FCE6DEA7CEAEA99`).
- Arşivle birlikte gelen bileşenler: Mono.Cecil (MIT), Newtonsoft.Json (MIT), NDesk.Options (MIT/X11), Dragablz (MIT),
  ClrPhlib, Microsoft dbghelp.dll ve Visual C++ çalışma zamanı DLL'leri (Microsoft yeniden dağıtılabilir dosyaları).

### EROAI APK ve EROAI PC Asistanı
- Proje sahibinin kendi ürünleridir (`assets/eroai/`). Bütünlükleri `manifest.json` içindeki SHA-256 değerleriyle doğrulanır.
- `EROAI_Kurulum.exe` dijital olarak imzalı değildir.

### restic — restic/restic v0.20.0
- Lisans: BSD-2-Clause (metin: `tools/restic/LICENSE.txt`, kaynak: `third_party/restic-LICENSE.txt`). Telif bildirimi korunmuştur.
- Kullanım: ERO BACKUP & RESTORE PRO'nun yedekleme motoru; ayrı süreç olarak çalıştırılır (şifreli, artımlı, sürümlü depo).
- Arşiv derleme sırasında resmî sürümden indirilir ve SHA-256 ile doğrulanır (`BBA9061C3DCE081701AB353EC8CB73A78BE73B71A538AAD560F2D1067602B7FE`).
- Duplicati bu sürümde kullanılmamıştır.

### BleachBit / Kleaner / WinDirStat
- Yalnızca davranış referansı olarak incelenmiştir; bu projeden kod alınmamıştır.

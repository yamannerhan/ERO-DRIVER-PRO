<#
 Yayımlanmış uygulama klasörüne (artifacts/publish) şunları ekler:
  - eroai/        : EROAI APK, EROAI PC kurulumu ve manifest.json (SHA-256)
  - tools/Dependencies : DLL analiz motoru (MIT) — resmî GitHub sürümünden, SHA-256 doğrulamalı
  - THIRD_PARTY_NOTICES.md ve üçüncü taraf lisans metinleri
#>
param([Parameter(Mandatory)][string]$PublishDir)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# --- EROAI ---
$eroai = Join-Path $PublishDir 'eroai'
New-Item -ItemType Directory -Force $eroai | Out-Null
Copy-Item (Join-Path $root 'assets/eroai/*') $eroai -Force

# --- Dependencies (lucasg/Dependencies v1.11.1, MIT) ---
$url = 'https://github.com/lucasg/Dependencies/releases/download/v1.11.1/Dependencies_x64_Release.zip'
$expected = '7D22DC00F1C09FD4415D48AD74D1CF801893E83B9A39944B0FCE6DEA7CEAEA99'
$zip = Join-Path ([IO.Path]::GetTempPath()) 'Dependencies_x64_Release.zip'
Invoke-WebRequest -Uri $url -OutFile $zip
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw "Dependencies arşivinin SHA-256 değeri beklenenle eşleşmiyor: $actual" }
$dest = Join-Path $PublishDir 'tools/Dependencies'
Expand-Archive -Path $zip -DestinationPath $dest -Force
Copy-Item (Join-Path $root 'third_party/Dependencies-LICENSE.md') (Join-Path $dest 'LICENSE.md') -Force

Copy-Item (Join-Path $root 'THIRD_PARTY_NOTICES.md') $PublishDir -Force
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $PublishDir 'LICENSE.txt') -Force
Write-Host "Yük hazır: $PublishDir"

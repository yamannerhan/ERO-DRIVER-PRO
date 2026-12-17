; ERO DRIVER PRO — Inno Setup betiği (Windows'ta derlenir: iscc installer\EroDriverPro.iss)
#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif

[Setup]
AppId={{8F3C2B1A-6D4E-4A7B-9C15-3E2D7A6B1F40}
AppName=ERO DRIVER PRO
AppVersion={#AppVersion}
AppPublisher=ERO
AppPublisherURL=https://github.com/yamannerhan/ERO-DRIVER-PRO
DefaultDirName={autopf}\ERO DRIVER PRO
DefaultGroupName=ERO DRIVER PRO
OutputDir=..\artifacts
OutputBaseFilename=ERO-DRIVER-PRO-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayName=ERO DRIVER PRO
UninstallDisplayIcon={app}\EroDriverPro.exe
CloseApplications=yes

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "Masaüstü kısayolu oluştur"; GroupDescription: "Ek kısayollar:"; Flags: unchecked

[Files]
; Uygulama kendi içinde .NET çalışma zamanını taşır (self-contained) — ayrıca runtime kurulumu gerekmez.
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ERO DRIVER PRO"; Filename: "{app}\EroDriverPro.exe"
Name: "{group}\ERO DRIVER PRO'yu Kaldır"; Filename: "{uninstallexe}"
Name: "{autodesktop}\ERO DRIVER PRO"; Filename: "{app}\EroDriverPro.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EroDriverPro.exe"; Description: "ERO DRIVER PRO'yu başlat"; Flags: nowait postinstall skipifsilent

; Kullanıcı verileri (%LOCALAPPDATA%\EroDriverPro) kaldırmada ve güncellemede korunur.

; Inno-Setup-Skript für PhosphorForge.
; Wird von build\publish.ps1 aufgerufen, das Version und Ordner übergibt:
;   ISCC /DAppVersion=1.2.3 /DSourceDir=..\dist\publish /DOutputDir=..\dist PhosphorForge.iss

#ifndef AppVersion
  #error AppVersion fehlt – bitte über build\publish.ps1 bauen.
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName "PhosphorForge"
#define AppExe "PhosphorForge.exe"
#define ProjectProgId "PhosphorForge.Project"
#define PresetProgId "PhosphorForge.Preset"

[Setup]
; Feste AppId: Updates ersetzen die vorhandene Installation, statt eine zweite anzulegen.
AppId={{6F1C2A0E-3B7D-4E59-9A1F-5C8D2E4B7A31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installation für alle Benutzer (Administrator) oder nur für den aktuellen Benutzer – Auswahl im Setup.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\assets\PhosphorForge.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
de.AssocGroup=Dateizuordnungen:
de.AssocProject=PhosphorForge-Projekte (.pfproj) mit PhosphorForge öffnen
de.AssocPreset=PhosphorForge-Presets (.pfpreset) mit PhosphorForge öffnen
de.ProjectType=PhosphorForge-Projekt
de.PresetType=PhosphorForge-Preset
de.UserGuide=Benutzerhandbuch
en.AssocGroup=File associations:
en.AssocProject=Open PhosphorForge projects (.pfproj) with PhosphorForge
en.AssocPreset=Open PhosphorForge presets (.pfpreset) with PhosphorForge
en.ProjectType=PhosphorForge project
en.PresetType=PhosphorForge preset
en.UserGuide=User guide

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "assocproject"; Description: "{cm:AssocProject}"; GroupDescription: "{cm:AssocGroup}"
Name: "assocpreset"; Description: "{cm:AssocPreset}"; GroupDescription: "{cm:AssocGroup}"

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\presets\*"; DestDir: "{app}\presets"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SourceDir}\demos\*"; DestDir: "{app}\demos"; Flags: ignoreversion
Source: "{#SourceDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\USER_GUIDE.md"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; Mitgelieferte Presets/Demos einer älteren Version entfernen (eigene Presets liegen im Benutzerordner).
Type: filesandordirs; Name: "{app}\presets"
Type: filesandordirs; Name: "{app}\demos"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\{#AppName} – {cm:UserGuide}"; Filename: "{app}\USER_GUIDE.md"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Dateizuordnungen (pro Benutzer oder systemweit, je nach Installationsart). Werden bei der Deinstallation entfernt.
Root: HKA; Subkey: "Software\Classes\.pfproj\OpenWithProgids"; ValueType: string; ValueName: "{#ProjectProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocproject
Root: HKA; Subkey: "Software\Classes\{#ProjectProgId}"; ValueType: string; ValueName: ""; ValueData: "{cm:ProjectType}"; Flags: uninsdeletekey; Tasks: assocproject
Root: HKA; Subkey: "Software\Classes\{#ProjectProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"; Tasks: assocproject
Root: HKA; Subkey: "Software\Classes\{#ProjectProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assocproject
Root: HKA; Subkey: "Software\Classes\.pfproj"; ValueType: string; ValueName: ""; ValueData: "{#ProjectProgId}"; Flags: uninsdeletevalue; Tasks: assocproject

Root: HKA; Subkey: "Software\Classes\.pfpreset\OpenWithProgids"; ValueType: string; ValueName: "{#PresetProgId}"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assocpreset
Root: HKA; Subkey: "Software\Classes\{#PresetProgId}"; ValueType: string; ValueName: ""; ValueData: "{cm:PresetType}"; Flags: uninsdeletekey; Tasks: assocpreset
Root: HKA; Subkey: "Software\Classes\{#PresetProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"; Tasks: assocpreset
Root: HKA; Subkey: "Software\Classes\{#PresetProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: assocpreset
Root: HKA; Subkey: "Software\Classes\.pfpreset"; ValueType: string; ValueName: ""; ValueData: "{#PresetProgId}"; Flags: uninsdeletevalue; Tasks: assocpreset

Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".pfproj"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".pfpreset"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

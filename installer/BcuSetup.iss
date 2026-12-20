; Tested with innosetup-6.4.3
; Fluent Uninstaller (FU) v0.7.8 Installer Script
;
; Default (Normal): self-contained WinUI 3 Unpackaged binaries for x64 and ARM64 (supports Standard & Portable install)
; Light (#define Light): framework-dependent binaries for x64 and ARM64 (downloads .NET 8 Desktop Runtime if needed)
;#define Light

; =============================================================================

#define MyAppName          "Fluent Uninstaller"
#define MyAppNameShort     "FluentUninstaller"
#define MyAppPublisher     "Fluent Uninstaller Contributors"
#define MyAppURL           "https://github.com/weskongxing/Bulk-Crap-Uninstaller"
#define MyAppExeName       "FluentUninstaller.exe"
#define CurrentYear        GetDateTimeString('yyyy','','')
#define MyAppCopyright     "Copyright " + CurrentYear + " " + MyAppPublisher

#ifdef Light
#define InputDir           "..\bin\publish-framework-dependent"
#define MainExePath        InputDir+'\win-x64\'+MyAppExeName
; Downloading .NET 8 Desktop Runtime is only necessary in light (framework-dependent) mode
#include "CodeDependencies.iss"
#else
#define InputDir           "..\bin\publish"
#define MainExePath        InputDir+'\win-x64\'+MyAppExeName
; Portable page works in self-contained mode
#include "PortablePage.iss"
#endif

#define                    MajorVersion
#define                    MinorVersion
#define                    RevisionVersion
#define                    BuildVersion
#define TempVersion        ParseVersion(MainExePath, MajorVersion, MinorVersion, RevisionVersion, BuildVersion)
#define MyAppVersion       str(MajorVersion) + "." + str(MinorVersion) + "." + str(RevisionVersion) + "." + str(BuildVersion)
#define MyAppVersionShort  str(MajorVersion) + "." + str(MinorVersion) + "." + str(RevisionVersion)


[Setup]
AppId={{f4fef76c-1aa9-441c-af7e-d27f58d898d1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}

AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}

AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases

DefaultDirName={commonpf}\{#MyAppName}
DefaultGroupName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}

WizardImageFile=assets\bigImage.bmp
WizardSmallImageFile=assets\smallImage.bmp
SetupIconFile=assets\logo.ico

AllowNoIcons=yes
DisableDirPage=no
LicenseFile={#InputDir}\Licence.txt
OutputBaseFilename={#MyAppNameShort}_{#MyAppVersionShort}_setup

Compression=lzma2/ultra
SolidCompression=yes
LZMAUseSeparateProcess=yes
LZMADictionarySize=548570
LZMANumFastBytes=273
LZMANumBlockThreads=8

PrivilegesRequired=admin
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64

VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Fluent Uninstaller (FU) Setup
VersionInfoCopyright={#MyAppCopyright}
VersionInfoProductName={#MyAppName}
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoTextVersion={#MyAppVersion}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "sl"; MessagesFile: "compiler:Languages\Slovenian.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "bpt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "hu"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "vi"; MessagesFile: "lang\Vietnamese.isl"
Name: "uk"; MessagesFile: "lang\Ukrainian.isl"
Name: "hi"; MessagesFile: "lang\Hindi.isl"
Name: "zh_cn"; MessagesFile: "lang\ChineseSimplified.isl"

[Components]
Name: "main"; Description: "{cm:MainFiles}"; Types: full compact custom; Flags: fixed
Name: "lang"; Description: "{cm:ExtraLanguages}"; Types: full

[Files]
Source: "{#InputDir}\*";                        DestDir: "{app}"; Components: main; Flags: ignoreversion; Check: IsPortable or not IsPortable
Source: "{#InputDir}\BCU_manual.html";          DestDir: "{app}"; Components: main; Flags: ignoreversion isreadme skipifsourcedoesntexist; Check: IsPortable or not IsPortable

; Separate language satellite folders (under Languages\) from main app files (x64 & ARM64)
Source: "{#InputDir}\win-x64\*";                DestDir: "{app}\win-x64";           Components: main; Flags: ignoreversion; Excludes: "CleanLogs.bat"; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Assets\*";         DestDir: "{app}\win-x64\Assets";    Components: main; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Resources\*";      DestDir: "{app}\win-x64\Resources"; Components: main; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-arm64\*";              DestDir: "{app}\win-arm64";           Components: main; Flags: ignoreversion; Excludes: "CleanLogs.bat"; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Assets\*";       DestDir: "{app}\win-arm64\Assets";    Components: main; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Resources\*";    DestDir: "{app}\win-arm64\Resources"; Components: main; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable

; If installing all extra languages, copy everything under Languages\ recursively
Source: "{#InputDir}\win-x64\Languages\*";      DestDir: "{app}\win-x64\Languages";   Components: lang; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-arm64\Languages\*";    DestDir: "{app}\win-arm64\Languages"; Components: lang; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable

; Always install the translation matching the language chosen during setup, even when
; "Extra Languages" is deselected. Inno Setup deduplicates identical source files.
Source: "{#InputDir}\win-x64\Languages\fr\*";      DestDir: "{app}\win-x64\Languages\fr";      Components: not lang; Languages: fr;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\pl\*";      DestDir: "{app}\win-x64\Languages\pl";      Components: not lang; Languages: pl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\de\*";      DestDir: "{app}\win-x64\Languages\de";      Components: not lang; Languages: de;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\sl\*";      DestDir: "{app}\win-x64\Languages\sl";      Components: not lang; Languages: sl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\nl\*";      DestDir: "{app}\win-x64\Languages\nl";      Components: not lang; Languages: nl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\es\*";      DestDir: "{app}\win-x64\Languages\es";      Components: not lang; Languages: es;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\pt\*";      DestDir: "{app}\win-x64\Languages\pt";      Components: not lang; Languages: bpt;   Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\pt-BR\*";   DestDir: "{app}\win-x64\Languages\pt-BR";   Components: not lang; Languages: bpt;   Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\ru\*";      DestDir: "{app}\win-x64\Languages\ru";      Components: not lang; Languages: ru;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\it\*";      DestDir: "{app}\win-x64\Languages\it";      Components: not lang; Languages: it;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\hu\*";      DestDir: "{app}\win-x64\Languages\hu";      Components: not lang; Languages: hu;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\tr\*";      DestDir: "{app}\win-x64\Languages\tr";      Components: not lang; Languages: tr;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\vi\*";      DestDir: "{app}\win-x64\Languages\vi";      Components: not lang; Languages: vi;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\uk\*";      DestDir: "{app}\win-x64\Languages\uk";      Components: not lang; Languages: uk;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\zh-Hans\*"; DestDir: "{app}\win-x64\Languages\zh-Hans"; Components: not lang; Languages: zh_cn; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable
Source: "{#InputDir}\win-x64\Languages\zh-CN\*";   DestDir: "{app}\win-x64\Languages\zh-CN";   Components: not lang; Languages: zh_cn; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsX64OS or IsPortable

Source: "{#InputDir}\win-arm64\Languages\fr\*";      DestDir: "{app}\win-arm64\Languages\fr";      Components: not lang; Languages: fr;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\pl\*";      DestDir: "{app}\win-arm64\Languages\pl";      Components: not lang; Languages: pl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\de\*";      DestDir: "{app}\win-arm64\Languages\de";      Components: not lang; Languages: de;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\sl\*";      DestDir: "{app}\win-arm64\Languages\sl";      Components: not lang; Languages: sl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\nl\*";      DestDir: "{app}\win-arm64\Languages\nl";      Components: not lang; Languages: nl;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\es\*";      DestDir: "{app}\win-arm64\Languages\es";      Components: not lang; Languages: es;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\pt\*";      DestDir: "{app}\win-arm64\Languages\pt";      Components: not lang; Languages: bpt;   Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\pt-BR\*";   DestDir: "{app}\win-arm64\Languages\pt-BR";   Components: not lang; Languages: bpt;   Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\ru\*";      DestDir: "{app}\win-arm64\Languages\ru";      Components: not lang; Languages: ru;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\it\*";      DestDir: "{app}\win-arm64\Languages\it";      Components: not lang; Languages: it;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\hu\*";      DestDir: "{app}\win-arm64\Languages\hu";      Components: not lang; Languages: hu;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\tr\*";      DestDir: "{app}\win-arm64\Languages\tr";      Components: not lang; Languages: tr;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\vi\*";      DestDir: "{app}\win-arm64\Languages\vi";      Components: not lang; Languages: vi;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\uk\*";      DestDir: "{app}\win-arm64\Languages\uk";      Components: not lang; Languages: uk;    Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\zh-Hans\*"; DestDir: "{app}\win-arm64\Languages\zh-Hans"; Components: not lang; Languages: zh_cn; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable
Source: "{#InputDir}\win-arm64\Languages\zh-CN\*";   DestDir: "{app}\win-arm64\Languages\zh-CN";   Components: not lang; Languages: zh_cn; Flags: ignoreversion recursesubdirs skipifsourcedoesntexist; Check: IsARM64 or IsPortable

; Only copy the cleaning script if installing as portable
Source: "{#InputDir}\win-x64\CleanLogs.bat";    DestDir: "{app}\win-x64";   Components: main; Flags: ignoreversion skipifsourcedoesntexist; Check: IsPortable
Source: "{#InputDir}\win-arm64\CleanLogs.bat";  DestDir: "{app}\win-arm64"; Components: main; Flags: ignoreversion skipifsourcedoesntexist; Check: IsPortable

[InstallDelete]
Name: {app}\BCU-launcher.exe; Type: files
Name: {app}\BCUninstaller.exe; Type: files
; Ensure there are no stale architecture folders. Root settings survive in {app}.
Name: {app}\win-x64; Type: filesandordirs
Name: {app}\win-arm64; Type: filesandordirs
Name: {app}\win-x86; Type: filesandordirs

[UninstallDelete]
; Remove files generated by Fluent Uninstaller itself. Installed files are removed automatically by Inno Setup.
Type: files; Name: "{app}\CleanLogs.bat"
Type: files; Name: "{app}\FluentUninstaller.settings"
Type: files; Name: "{app}\BCUninstaller.settings"
Type: files; Name: "{app}\*.log"
Type: files; Name: "{app}\Exception_*.zip"
Type: files; Name: "{app}\CustomNotes.xml"
Type: files; Name: "{app}\InfoCache.xml"
Type: files; Name: "{app}\CertCache.xml"
Type: files; Name: "{app}\UsageStatistics.xml"
Type: files; Name: "{app}\*\CleanLogs.bat"
Type: files; Name: "{app}\*\FluentUninstaller.settings"
Type: files; Name: "{app}\*\BCUninstaller.settings"
Type: files; Name: "{app}\*\*.log"
Type: files; Name: "{app}\*\Exception_*.zip"
Type: files; Name: "{app}\*\CustomNotes.xml"
Type: files; Name: "{app}\*\InfoCache.xml"
Type: files; Name: "{app}\*\CertCache.xml"
Type: files; Name: "{app}\*\UsageStatistics.xml"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Check: IsNotPortable

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Check: IsNotPortable;
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"; Check: IsNotPortable;
Name: "{commondesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Check: IsNotPortable;

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent shellexec

#ifdef Light
[Code]
function IsPortable(): Boolean;
begin
  Result := False
end;
function IsNotPortable(): Boolean;
begin
  Result := True
end;

function InitializeSetup: Boolean;
begin
  Dependency_AddDotNet80Desktop;
  Result := True;
end;
#endif

[CustomMessages]
en.MainFiles=Main Files
pl.MainFiles=Główne pliki
fr.MainFiles=Principaux fichiers
de.MainFiles=Haupt Dateien
hu.MainFiles=Fő fájlok
sl.MainFiles=Glavne datoteke
nl.MainFiles=Hoofdbestanden
es.MainFiles=Archivos principales
bpt.MainFiles=Arquivos principais
ru.MainFiles=Основные файлы программы
it.MainFiles=File programma
vi.MainFiles=Các tập tin chương trình chính
uk.MainFiles=Основні файли
tr.MainFiles=Ana Dosyalar
zh_cn.MainFiles=主文件
hi.MainFiles=मुख्य फ़ाइलें

en.ExtraLanguages=Extra Languages
pl.ExtraLanguages=Dodatkowe języki
fr.ExtraLanguages=Langues supplémentaires
de.ExtraLanguages=Zusätzliche Sprachen
hu.ExtraLanguages=Extra nyelvek
sl.ExtraLanguages=Dodatni jeziki
nl.ExtraLanguages=Extra talen
es.ExtraLanguages=Idiomas adicionales
bpt.ExtraLanguages=Línguas extras
ru.ExtraLanguages=Дополнительные языки
it.ExtraLanguages=Lingue aggiuntive
vi.ExtraLanguages=Ngôn ngữ bổ sung
uk.ExtraLanguages=Додаткові мови
tr.ExtraLanguages=İlave Diller
zh_cn.ExtraLanguages=其他语言
hi.ExtraLanguages=अतिरिक्त भाषाएँ

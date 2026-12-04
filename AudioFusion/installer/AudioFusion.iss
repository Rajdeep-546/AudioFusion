[Setup]
AppId=AudioFusion.Desktop
AppName=AudioFusion
#ifndef ReleaseVersion
#define ReleaseVersion "0.5.0"
#endif
AppVersion={#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}
DefaultDirName={localappdata}\Programs\AudioFusion
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\release
OutputBaseFilename=AudioFusion-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\AudioFusion.Desktop.exe
CloseApplications=yes
[InstallDelete]
#include "retired-files.iss"
[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
[Icons]
Name: "{userprograms}\AudioFusion"; Filename: "{app}\AudioFusion.Desktop.exe"
[Run]
Filename: "{app}\AudioFusion.Desktop.exe"; Description: "Open AudioFusion"; Flags: nowait postinstall skipifsilent



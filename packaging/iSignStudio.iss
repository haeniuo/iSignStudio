[Setup]
AppName=iSign Studio
AppVersion=0.1.0
DefaultDirName={localappdata}\Programs\iSignStudio
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts
OutputBaseFilename=iSignStudio-Setup-x64
LicenseFile=..\LICENSE
UninstallDisplayIcon={app}\iSignStudio.exe
[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
[Icons]
Name: "{userprograms}\iSign Studio"; Filename: "{app}\iSignStudio.exe"

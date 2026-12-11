; Foom Screen Recorder — Inno Setup 6 Installer Script (Windows 10 & 11 x64)
; Prerequisite: Publish the self-contained x64 app first from the repository root:
;   dotnet publish src\Foom\Foom.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -o publish\win-x64

#define MyAppName "Foom"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Foom Project"
#define MyAppExeName "Foom.exe"

[Setup]
AppId={{8B4E3C2A-9F1D-4A5E-B6C8-1D2E3F4A5B6C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\installer_output
OutputBaseFilename=FoomSetup-{#MyAppVersion}-win-x64
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Package everything from publish\win-x64 EXCEPT any local OAuth secret files
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Excludes: "google_oauth.json,client_secret*.json,*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

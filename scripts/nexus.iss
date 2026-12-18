; NEXUS per-user Windows 11 x64 installer (Inno Setup 6)
; Build via: ./scripts/installer.ps1

#ifndef PayloadDir
  #error Define PayloadDir (e.g. /DPayloadDir=...)
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif
#ifndef AppVersion
  #error Pass the application version from Directory.Build.props via scripts/installer.ps1
#endif

[Setup]
AppId={{8F6C6A4E-2B58-4F92-9A7C-9D31A52E7B11}
AppName=NEXUS
AppVersion={#AppVersion}
AppPublisher=Gilbert S. Lerion
DefaultDirName={localappdata}\Programs\NEXUS
DefaultGroupName=NEXUS
DisableDirPage=no
AlwaysShowDirOnReadyPage=yes
UsePreviousAppDir=yes
DirExistsWarning=no
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=NEXUS-Setup-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile={#PayloadDir}\Assets\Nexus.ico
CloseApplications=yes
CloseApplicationsFilter=Nexus.App.exe
RestartApplications=no
UninstallDisplayName=NEXUS
UninstallDisplayIcon={app}\Nexus.App.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\NEXUS"; Filename: "{app}\Nexus.App.exe"
Name: "{autodesktop}\NEXUS"; Filename: "{app}\Nexus.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Nexus.App.exe"; Description: "Launch NEXUS"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Nexus.App.exe"; Flags: nowait skipifnotsilent; Check: IsInAppUpdate

[Code]
function IsInAppUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;
function HasDotNet10Runtime(): Boolean;
var
  FindRec: TFindRec;
  BaseDir: String;
begin
  Result := False;
  BaseDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.NETCore.App');
  if FindFirst(BaseDir + '\10.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not HasDotNet10Runtime() then
  begin
    Result := MsgBox(
      'Microsoft .NET 10 (x64) Runtime was not detected in the default location.' + #13#10 + #13#10 +
      'NEXUS requires the .NET 10 x64 runtime to launch. Continue installing anyway?',
      mbConfirmation, MB_YESNO) = IDYES;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Existing, Expected: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Expected := '"' + ExpandConstant('{app}\Nexus.App.exe') + '" --background';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Nexus.App', Existing) then
    begin
      if CompareText(Existing, Expected) = 0 then
        RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Nexus.App');
    end;
  end;
end;

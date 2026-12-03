; LinuXperience installer. Build with Inno Setup 6.3 or newer:
;   iscc /DAppVersion=0.8.0 installer\LinuXperience.iss                    (framework-dependent: needs the .NET 10 Desktop Runtime, x64)
;   iscc /DAppVersion=0.8.0 /DSelfContained installer\LinuXperience.iss    (self-contained: bigger, carries its own runtime)
; scripts\build.ps1 stages the files under artifacts\stage and runs this automatically when Inno Setup is installed.
;
; Signing (optional, used only by scripts\build.ps1 when a code-signing certificate is configured):
;   iscc /DAppVersion=0.8.0 /DSign "/Slxsign=<sign command with $f and $q placeholders>" installer\LinuXperience.iss
; With /DSign, Inno Setup signs the setup file AND the uninstaller it generates (unins000.exe) through the sign tool named "lxsign", so the
; uninstaller that runs the "restore Windows" step is a signed file too. Without /DSign nothing is signed and the output file name ends in
; -UNSIGNED, so an unsigned development build can never be mistaken for a release. See documentation/SIGNING.md.
;
; STATUS: NOT COMPILED AND NOT RUN. This script was written without a Windows machine or Inno Setup available.
; See documentation/UPGRADE_REPORT_V080.md and documentation/UPGRADE_REPORT_V080_SIGNING.md for the list of things that still need a real Windows test.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppName "LinuXperience"
#define StageDir "..\artifacts\stage"
#ifdef SelfContained
  #define Flavor "-SelfContained"
#else
  #define Flavor ""
#endif
#ifdef Sign
  #define SignFlavor ""
#else
  #define SignFlavor "-UNSIGNED"
#endif

[Setup]
AppId={{4203B67F-55D7-461B-BD7F-0795BEA6A756}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=LinuXperience contributors
AppPublisherURL=https://github.com/
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 is the floor of what the app's own APIs need. .NET 10 itself is officially supported on fewer Windows 10 releases:
; setup warns (and lets the user decide) instead of silently refusing. See InitializeSetup below.
MinVersion=10.0.17763
OutputDir=..\artifacts\installer
OutputBaseFilename=LinuXperience-v{#AppVersion}-Setup{#Flavor}{#SignFlavor}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\LinuXperience.exe
LicenseFile=..\LICENSE
InfoBeforeFile=permissions.txt
SetupLogging=yes
; Upgrades: Windows Restart Manager closes only the programs that hold the exact files being replaced, and asks first. It never targets a process by name.
CloseApplications=yes
RestartApplications=no
#ifdef Sign
; Sign the setup file and the generated uninstaller with the sign tool that scripts\build.ps1 registers on the compiler command line.
SignTool=lxsign
SignedUninstaller=yes
#endif

[Types]
Name: "full"; Description: "Full installation"
Name: "compact"; Description: "Compact (program only)"
Name: "custom"; Description: "Custom installation"; Flags: iscustom

[Components]
Name: "main"; Description: "LinuXperience (required)"; Types: full compact custom; Flags: fixed
Name: "themes"; Description: "Built-in themes and wallpapers (7 themes)"; Types: full
Name: "cursors"; Description: "Cursor packs (Linux Dark and Linux Light)"; Types: full
Name: "iconpacks"; Description: "Icon pack (Tiles)"; Types: full
Name: "bench"; Description: "Battery and resource measurement tool"; Types: full
Name: "docs"; Description: "Documentation"; Types: full

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start the dock when I sign in to Windows (adds one entry to your own startup list)"; Flags: unchecked

[Files]
Source: "{#StageDir}\main\*"; DestDir: "{app}"; Components: main; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDir}\themes\*"; DestDir: "{app}\themes"; Components: themes; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDir}\cursors\*"; DestDir: "{app}\cursors"; Components: cursors; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDir}\iconpacks\*"; DestDir: "{app}\iconpacks"; Components: iconpacks; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDir}\bench\*"; DestDir: "{app}"; Components: bench; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}\docs"; Components: docs; Flags: ignoreversion
Source: "..\documentation\*.md"; DestDir: "{app}\docs"; Components: docs; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Components: main; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Components: main; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\LinuXperience.exe"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\LinuXperience.exe"; Tasks: desktopicon

[Registry]
; The startup entry is written only when the task above is ticked. It is removed by the verified cleanup step below
; (which deletes it only if it still points at this installation), not by a blind registry delete.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LinuXperience"; ValueData: """{app}\LinuXperience.exe"" --dock"; Tasks: startup

[Run]
Filename: "{app}\LinuXperience.exe"; Description: "Start LinuXperience"; Flags: nowait postinstall skipifsilent

[Code]
var
  PurgeData: Boolean;

function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

{ True when the file's version is 0.8.0 or newer, i.e. it understands --stop-instance. An older LinuXperience.exe would treat the
  unknown argument as a normal start, so it is never called with it. }
function ExeKnowsStopInstance(const Path: String): Boolean;
var
  MS, LS: Cardinal;
begin
  Result := False;
  if GetVersionNumbers(Path, MS, LS) then
    Result := ((MS shr 16) > 0) or ((MS and $FFFF) >= 8);
end;

{ Looks for any installed .NET 10 Desktop Runtime for x64 in the registry location .NET's own installers use.
  NOT VERIFIED on a real Windows machine. }
function DesktopRuntime10Installed(): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 3) = '10.' then
      begin
        Result := True;
        Exit;
      end;
end;

function InitializeSetup(): Boolean;
var
  Version: TWindowsVersion;
begin
  Result := True;
#ifndef SelfContained
  if not DesktopRuntime10Installed() then
  begin
    if MsgBox('LinuXperience needs the .NET 10 Desktop Runtime (x64), which was not found on this PC.' + #13#10 + #13#10 +
              'Setup will not download anything. Install it yourself from https://dotnet.microsoft.com/download/dotnet/10.0 ' +
              '(".NET Desktop Runtime", x64), or use the self-contained setup file, then run this setup again.' + #13#10 + #13#10 +
              'Continue anyway? (LinuXperience will not start until the runtime is installed.)',
              mbError, MB_YESNO or MB_DEFBUTTON2) = IDNO then
    begin
      Result := False;
      Exit;
    end;
  end;
#endif
  GetWindowsVersionEx(Version);
  if (Version.Major = 10) and (Version.Build < 22000) then
  begin
    if MsgBox('This PC runs Windows 10. .NET 10 is officially supported on only some Windows 10 releases (see the .NET 10 supported-OS list), ' +
              'and LinuXperience has not been verified on Windows 10. It may work, but it is not supported there.' + #13#10 + #13#10 +
              'Continue with the installation?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDNO then
      Result := False;
  end;
end;

{ Upgrade over a running 0.8.0+ install: ask that one verified instance to close. Older installs are handled by Restart Manager (CloseApplications). }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{app}\LinuXperience.exe');
  if FileExists(Exe) and ExeKnowsStopInstance(Exe) then
    Exec(Exe, '--stop-instance', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function InitializeUninstall(): Boolean;
var
  Answer: Integer;
begin
  Result := True;
  PurgeData := False;
  if UninstallSilent then
  begin
    { Silent uninstall keeps your data unless you pass /PURGEDATA explicitly. }
    PurgeData := HasParam('/PURGEDATA');
    Exit;
  end;

  Answer := MsgBox(
    'How do you want to uninstall LinuXperience?' + #13#10 + #13#10 +
    'Yes     = Uninstall the program and KEEP my settings, imported themes, backups and logs (recommended).' + #13#10 +
    'No      = Uninstall and also DELETE LinuXperience''s own data (you will be asked to confirm).' + #13#10 +
    'Cancel = Do not uninstall.' + #13#10 + #13#10 +
    'Either way, your original Windows appearance is restored first, and your documents and files are never touched.',
    mbConfirmation, MB_YESNOCANCEL or MB_DEFBUTTON1);

  if Answer = IDCANCEL then
  begin
    Result := False;
    Exit;
  end;

  if Answer = IDNO then
    PurgeData := MsgBox(
      'This permanently deletes everything LinuXperience stored for your account in:' + #13#10 +
      ExpandConstant('{localappdata}\LinuXperience') + #13#10 + #13#10 +
      '(settings, imported themes, earlier versions of themes, Windows backups, logs and measurements).' + #13#10 + #13#10 +
      'It happens only if your Windows appearance is restored successfully. Delete it?',
      mbError, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

{ Asks the installed LinuXperience.exe to stop the ONE verified instance started from that exact file.
  Never uses a process-name kill. Exit codes: 0 stopped or not running, 4 could not verify (left running), 5 would not stop. }
procedure StopRunningApp();
var
  Exe: String;
  Code: Integer;
begin
  Exe := ExpandConstant('{app}\LinuXperience.exe');
  if not FileExists(Exe) then Exit;
  if not Exec(Exe, '--stop-instance --timeout-ms 8000', '', SW_HIDE, ewWaitUntilTerminated, Code) then Exit;
  if Code = 4 then
    MsgBox('A LinuXperience process was found, but it could not be verified as the one installed here, so it was left running. ' +
           'If LinuXperience is still open, close it yourself. Uninstall will continue.', mbInformation, MB_OK)
  else if Code = 5 then
    MsgBox('LinuXperience did not close. Please close it yourself (right-click its window or dock, or use Task Manager), then click OK. ' +
           'Uninstall will continue.', mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
  Params: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopRunningApp();
    Params := '--uninstall-cleanup';
    if PurgeData then
      Params := Params + ' --purge-data';
    { Restores the original Windows settings, then removes only what LinuXperience created: its startup entry, its terminal style
      (and puts back any terminal file it replaced) and its cursor copies. Nothing is purged unless every earlier step succeeded. }
    if not Exec(ExpandConstant('{app}\LinuXperience.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      MsgBox('The step that restores your Windows appearance could not be started, so nothing was restored or removed.' + #13#10 +
             'Your backups are kept in ' + ExpandConstant('{localappdata}\LinuXperience\backup') + '.' + #13#10 +
             'Reinstall LinuXperience and use "Turn off and restore Windows", or review Windows Settings > Personalization by hand.', mbError, MB_OK)
    else if ResultCode = 2 then
      MsgBox('Windows could not be restored automatically. Your saved settings and backups were KEPT (nothing was deleted), so you can reinstall ' +
             'LinuXperience and choose "Turn off and restore Windows". You can also review Windows Settings > Personalization by hand.', mbError, MB_OK)
    else if ResultCode <> 0 then
      MsgBox('Your Windows appearance was restored, but one cleanup step did not finish (exit code ' + IntToStr(ResultCode) + '). ' +
             'Details are in ' + ExpandConstant('{localappdata}\LinuXperience\linuxperience.log') + '.', mbInformation, MB_OK);
  end;
end;

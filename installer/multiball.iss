; Multiball Launcher setup: MultiballLauncherSetup.exe. Built by tools\Publish.ps1 with Inno Setup 7
; (ISCC /DAppVersion=x.y.z /DSourceDir=publish\multiball /DOutputDir=publish).
;
; A thin wrapper round "multiball.exe install": the setup unpacks the build into a temporary folder, asks about the
; desktop icon and starting with Windows, and runs the install command from there. That
; command does what it always did (copies the version into %LOCALAPPDATA%\Multiball\app, the shortcuts, the entry in
; Settings > Apps, self-updates), so a setup install and an updated install are the same thing. Per user, no admin.
; Uninstall is in Settings > Apps (the entry the install command writes): the setup itself keeps no uninstaller.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\multiball"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif
; Code signing: /DSignTool=NAME with /SNAME=COMMAND (Publish.ps1 passes both when signing is on) signs the setup.

[Setup]
AppId={{6F0B8C52-3D1E-4C1B-9B7A-2E5D4A1C9F31}
AppName=Multiball Launcher
AppVersion={#AppVersion}
AppVerName=Multiball Launcher {#AppVersion}
AppPublisher=Multiball Launcher
AppPublisherURL=https://github.com/skylerkingdev/multiball-launcher
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Where it goes is fixed (%LOCALAPPDATA%\Multiball): self-updates and the data live there.
CreateAppDir=no
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=yes
Uninstallable=no
OutputDir={#OutputDir}
OutputBaseFilename=MultiballLauncherSetup
SetupIconFile=..\src\multiball.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
; Inno Setup's RedirectionGuard (on by default) stops the setup, and what it starts, from following junctions, and
; app\current is one: "Start Multiball Launcher" failed with "cannot find the file". It guards elevated setups
; against junction tricks; this one runs as the user, without admin rights.
RedirectionGuard=no
#ifdef SignTool
SignTool={#SignTool}
#endif

[Messages]
WelcomeLabel2=This sets up Multiball Launcher {#AppVersion} for your Windows user: no administrator rights needed.%n%nYour games, pictures and settings are kept if it is already installed.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{tmp}\multiball"; Flags: recursesubdirs ignoreversion deleteafterinstall

[Code]
var
  OptionsPage: TInputOptionWizardPage;

function GetSystemMetrics(nIndex: Integer): Integer; external 'GetSystemMetrics@user32.dll stdcall';

{ Both modes get a Start menu shortcut ("(cabinet)" and "(desktop)"), so nothing to choose: the desktop icon opens it
  the way it was last used. Starting with Windows is for a cabinet: on by default on a PC with three screens. }
procedure InitializeWizard;
begin
  OptionsPage := CreateInputOptionPage(wpWelcome, 'Options',
    'The Start menu gets Multiball Launcher (cabinet), (desktop) and its companion.', '', False, False);
  OptionsPage.Add('Desktop icon');
  OptionsPage.Add('Start in cabinet mode when Windows signs in (for a pinball cabinet)');
  OptionsPage.Add('Let phones and other computers connect (Windows asks for permission once)');
  OptionsPage.Values[0] := True;
  OptionsPage.Values[1] := GetSystemMetrics(80) >= 3; { SM_CMONITORS }
  { Asked at a first install; an update has its answer already (System > Settings has it too). }
  OptionsPage.Values[2] := not FileExists(ExpandConstant('{localappdata}\Multiball\app\current\multiball-watch.exe'));
end;

{ Windows Firewall: one allow rule for the installed program, on every network type (Windows calls new home networks
  Public), for devices on the local subnet only. Any rule left by a cancelled firewall prompt is removed first: a block rule would win. Needs admin, so
  Windows asks (UAC); the rest of the setup does not. }
procedure AllowThroughFirewall;
var
  Exe, Params: String;
  Code: Integer;
begin
  Exe := ExpandConstant('{localappdata}\Multiball\app\current\multiball.exe');
  Params := '/c netsh advfirewall firewall delete rule name=all dir=in program="' + Exe + '" >nul & ' +
    'netsh advfirewall firewall add rule name="Multiball Launcher" dir=in action=allow program="' + Exe + '" protocol=tcp profile=any remoteip=localsubnet enable=yes';
  if not ShellExec('runas', ExpandConstant('{cmd}'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    MsgBox('Windows did not let phones connect (' + SysErrorMessage(Code) + '). You can do it later on the cabinet: System > Settings > Let phones connect.', mbInformation, MB_OK);
end;

function InstallArgs: String;
begin
  Result := 'install --no-start';
  if not OptionsPage.Values[1] then Result := Result + ' --no-autostart';
  if not OptionsPage.Values[0] then Result := Result + ' --no-desktop-icon';
end;

function WatchExe: String;
begin
  Result := ExpandConstant('{localappdata}\Multiball\app\current\multiball-watch.exe');
end;

function Installed: Boolean;
begin
  Result := FileExists(WatchExe);
end;

{ The install command's errors (the last ERROR lines of the newest Multiball log), for the message. Newest by write
  time: a busy day goes on in multiball-yyyyMMdd.1.log, .2.log and so on. }
function LogErrors: String;
var
  Logs: TFindRec;
  Newest: String;
  NewestHigh, NewestLow: Cardinal;
  Lines: TArrayOfString;
  I: Integer;
begin
  Result := '';
  Newest := '';
  NewestHigh := 0;
  NewestLow := 0;
  if FindFirst(ExpandConstant('{localappdata}\Multiball\logs\multiball-*.log'), Logs) then
  begin
    repeat
      if (Newest = '') or (Logs.LastWriteTime.dwHighDateTime > NewestHigh) or
         ((Logs.LastWriteTime.dwHighDateTime = NewestHigh) and (Logs.LastWriteTime.dwLowDateTime > NewestLow)) then
      begin
        Newest := Logs.Name;
        NewestHigh := Logs.LastWriteTime.dwHighDateTime;
        NewestLow := Logs.LastWriteTime.dwLowDateTime;
      end;
    until not FindNext(Logs);
    FindClose(Logs);
  end;
  if (Newest = '') or not LoadStringsFromFile(ExpandConstant('{localappdata}\Multiball\logs\') + Newest, Lines) then Exit;
  for I := GetArrayLength(Lines) - 1 downto 0 do
    if (Pos('ERROR', Lines[I]) > 0) and (Length(Result) < 600) then
      Result := Lines[I] + #13#10 + Result
    else if (Length(Result) > 0) and (GetArrayLength(Lines) - I > 40) then Break;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  Started: Boolean;
  Why: String;
begin
  if CurStep <> ssPostInstall then Exit;
  WizardForm.StatusLabel.Caption := 'Installing Multiball Launcher...';
  Started := Exec(ExpandConstant('{tmp}\multiball\multiball.exe'), InstallArgs, ExpandConstant('{tmp}\multiball'), SW_HIDE, ewWaitUntilTerminated, Code);
  if Started then Why := 'code ' + IntToStr(Code) else Why := SysErrorMessage(Code);
  if not Started or (Code <> 0) or not Installed then
    MsgBox('Multiball Launcher could not be installed (' + Why + ').' + #13#10#13#10 + LogErrors + #13#10 +
      'If a game is running, close it and run the setup again. The full log is in ' +
      ExpandConstant('{localappdata}\Multiball\logs') + '.', mbError, MB_OK)
  else if OptionsPage.Values[2] then
  begin
    WizardForm.StatusLabel.Caption := 'Asking Windows to let phones connect...';
    AllowThroughFirewall;
  end;
end;

[Run]
Filename: "{localappdata}\Multiball\app\current\multiball-watch.exe"; WorkingDir: "{localappdata}\Multiball\app\current"; Description: "Start Multiball Launcher"; Flags: postinstall nowait skipifsilent; Check: Installed

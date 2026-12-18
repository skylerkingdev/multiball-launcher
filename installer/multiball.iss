; Multiball Launcher setup: MultiballLauncherSetup.exe. Built by tools\Publish.ps1 with Inno Setup 7
; (ISCC /DAppVersion=x.y.z /DSourceDir=publish\multiball /DOutputDir=publish).
;
; A thin wrapper round "multiball.exe install": the setup unpacks the build into a temporary folder, asks the two
; questions that matter (cabinet or desktop, start with Windows), and runs the install command from there. That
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

[Messages]
WelcomeLabel2=This sets up Multiball Launcher {#AppVersion} for your Windows user: no administrator rights needed.%n%nYour games, pictures and settings are kept if it is already installed.

[Files]
Source: "{#SourceDir}\*"; DestDir: "{tmp}\multiball"; Flags: recursesubdirs ignoreversion deleteafterinstall

[Code]
var
  ModePage: TInputOptionWizardPage;
  OptionsPage: TInputOptionWizardPage;

function GetSystemMetrics(nIndex: Integer): Integer; external 'GetSystemMetrics@user32.dll stdcall';

procedure InitializeWizard;
var
  Screens: Integer;
begin
  Screens := GetSystemMetrics(80); { SM_CMONITORS }
  ModePage := CreateInputOptionPage(wpWelcome, 'How will you use it?',
    'Multiball Launcher can fill a pinball cabinet''s screens or run in a window.',
    'Both get a Start menu shortcut, so you can use either later. Choose the one for this PC:', True, False);
  ModePage.Add('Pinball cabinet: full screen on the playfield, backglass and DMD screens');
  ModePage.Add('Desktop: the wheel in a window on this PC');
  if Screens >= 3 then ModePage.SelectedValueIndex := 0 else ModePage.SelectedValueIndex := 1;

  OptionsPage := CreateInputOptionPage(ModePage.ID, 'Options', '', '', False, False);
  OptionsPage.Add('Start Multiball Launcher when Windows signs in');
  OptionsPage.Add('Desktop icon');
  OptionsPage.Values[1] := True;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  { A cabinet starts with Windows; a PC with a window usually does not. }
  if CurPageID = OptionsPage.ID then
    OptionsPage.Values[0] := ModePage.SelectedValueIndex = 0;
end;

function InstallArgs: String;
begin
  Result := 'install --no-start';
  if ModePage.SelectedValueIndex = 0 then Result := Result + ' --mode cabinet' else Result := Result + ' --mode desktop';
  if not OptionsPage.Values[0] then Result := Result + ' --no-autostart';
  if not OptionsPage.Values[1] then Result := Result + ' --no-desktop-icon';
end;

function WatchExe: String;
begin
  Result := ExpandConstant('{localappdata}\Multiball\app\current\multiball-watch.exe');
end;

function Installed: Boolean;
begin
  Result := FileExists(WatchExe);
end;

{ The install command's errors (the last ERROR lines of the newest Multiball log), for the message. }
function LogErrors: String;
var
  Logs: TFindRec;
  Newest: String;
  Lines: TArrayOfString;
  I: Integer;
begin
  Result := '';
  Newest := '';
  if FindFirst(ExpandConstant('{localappdata}\Multiball\logs\multiball-*.log'), Logs) then
  begin
    repeat
      if CompareText(Logs.Name, Newest) > 0 then Newest := Logs.Name;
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
      ExpandConstant('{localappdata}\Multiball\logs') + '.', mbError, MB_OK);
end;

function ModeArg(Param: String): String;
begin
  if ModePage.SelectedValueIndex = 0 then Result := '--cabinet' else Result := '--desktop';
end;

[Run]
Filename: "{localappdata}\Multiball\app\current\multiball-watch.exe"; Parameters: "{code:ModeArg}"; WorkingDir: "{localappdata}\Multiball\app\current"; Description: "Start Multiball Launcher"; Flags: postinstall nowait skipifsilent; Check: Installed

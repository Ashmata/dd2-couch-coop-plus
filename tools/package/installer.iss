; The installer for Windows. Built by tools/package/package.sh with Inno Setup 6 (a free installer builder):
;   ISCC /DAppVer=1.0.4 /DSrc=<the "COPY CONTENTS INTO GAME FOLDER" folder> /DDocs=<the package folder> /DOut=<dist> installer.iss
; It finds the game, puts the mod in, and adds the mod loader (BepInEx) only if the game has none.
; The mod's updater runs it with /SILENT /SUPPRESSMSGBOXES /NORESTART /WAITGAME=1 /DIR="<game folder>" (Coop/Update/Updater.cs).
; Removing it takes away only what it put there: a mod loader that was there before, or that other mods now use, stays.
; Windows Firewall: Setup adds one inbound rule for the game's program, private (home) networks only, the mod's five TCP
; ports only, so phones on the same Wi-Fi can open the page. That needs administrator rights: an ordinary run asks
; Windows once (the usual "allow changes" prompt), a silent run never asks and skips the rule when it has no rights.

#define Plugin "BepInEx\plugins\Dd2CouchCoopPlus"

[Setup]
AppId={{6F0C3B0E-52D1-4E8F-9A77-DD2C0C0A0001}
AppName=DD2 Couch Co-op+
AppVersion={#AppVer}
AppVerName=DD2 Couch Co-op+ {#AppVer}
AppPublisher=Ashmatonia Studios
AppPublisherURL=https://dd2cc.ashmatonia.com
AppSupportURL=https://github.com/Ashmata/dd2-couch-coop-plus/issues
AppUpdatesURL=https://github.com/Ashmata/dd2-couch-coop-plus/releases
AppContact=contactus@ashmatonia.com
AppCopyright=Copyright (c) 2026 Ashmatonia Studios. MIT licence.
VersionInfoVersion={#AppVer}
VersionInfoDescription=DD2 Couch Co-op+ Setup
SetupMutex=Dd2CouchCoopPlusSetup
UninstallDisplayName=DD2 Couch Co-op+ (Darkest Dungeon II mod)
DefaultDirName={code:GameFolder}
AppendDefaultDirName=no
DisableDirPage=no
DirExistsWarning=no
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
DisableReadyPage=no
PrivilegesRequired=lowest
CloseApplications=no
UninstallFilesDir={app}\{#Plugin}\uninstall
OutputDir={#Out}
OutputBaseFilename=DD2-Couch-Co-op-Plus-{#AppVer}-Setup
Compression=lzma2
SolidCompression=yes
; The F8 panel's look: Inno Setup 6.6's built-in dark style, the panel's near-black, the brand pictures (made by
; tools/package/art/make_art.py from release/brand/masters; Setup picks the size that fits the Windows scaling).
WizardStyle=modern dark hidebevels
WizardBackColor=#120e0b
WizardImageFile=art\wizard-202x386.png,art\wizard-269x515.png,art\wizard-336x643.png,art\wizard-430x824.png,art\wizard-534x1022.png
WizardImageBackColor=#0d0b0a
WizardSmallImageFile=art\small-58.png,art\small-77.png,art\small-97.png,art\small-124.png,art\small-159.png
WizardSmallImageBackColor=#120e0b
SetupIconFile=art\setup.ico
DisableWelcomePage=no

[Messages]
WelcomeLabel1=DD2 Couch Co-op+ · An Ashmatonian Mod
WelcomeLabel2=Play Darkest Dungeon II together: Local or Online. Friends join from their phones, control their own heroes and vote on the road ahead. They install nothing and need not own the game.%n%nThis puts the mod into your game folder (about 1 minute). Close the game first.
FinishedHeadingLabel=The mod is in. Gather your party.
WizardSelectDir=Choose your Darkest Dungeon II game folder
SelectDirDesc=The folder with "Darkest Dungeon II.exe" in it. The mod goes into that folder.
SelectDirLabel3=Setup puts the mod into the game's own folder: the one with "Darkest Dungeon II.exe" in it.
SelectDirBrowseLabel=Steam: right-click Darkest Dungeon II, Manage, Browse local files; the folder that opens is the one. Epic: the game's folder under Epic Games.
FinishedLabel=Start Darkest Dungeon II: the F8 panel opens on the main menu, and F8 opens and closes it. Scan the HOST ONLY code with your own phone, then choose LAN (Couch Co-op) or WAN (Online Co-op).%n%nDD2 Couch Co-op+ · An Ashmatonian Mod

[Tasks]
Name: "saves"; Description: "Make a copy of my save files first (recommended)"
Name: "firewall"; Description: "Let phones on my home network reach the game: add a Windows Firewall rule (private networks only; Windows asks for permission once)"

[Files]
Source: "{#Src}\{#Plugin}\*"; DestDir: "{app}\{#Plugin}"; Flags: recursesubdirs ignoreversion
Source: "{#Docs}\README.txt"; DestDir: "{app}\{#Plugin}"; Flags: ignoreversion
Source: "{#Docs}\licences\*"; DestDir: "{app}\{#Plugin}\licences"; Flags: ignoreversion
; The mod loader. Never taken away by the plain file list: the code below decides, so other mods are not broken.
Source: "{#Src}\*"; Excludes: "Dd2CouchCoopPlus"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion uninsneveruninstall; Check: AddLoader

[Run]
Filename: "{app}\{#Plugin}\README.txt"; Description: "Read how to invite a friend"; Flags: postinstall shellexec skipifsilent unchecked

[Code]
const
  Exe = 'Darkest Dungeon II.exe';
  SteamApp = '1940340';
  DRIVE_FIXED = 3;
  // The Windows Firewall rule's name: one rule, found again by this name, so it is never added twice.
  FwRule = 'DD2 Couch Co-op+ (Darkest Dungeon II mod)';
  // The mod's web server uses the first free one of these (CoopBridge.DefaultPort and the four after it).
  FwPorts = '26953-26957';
  // The F8 panel's colours on the dark pages ($bbggrr): gold #d9a441, good #7fc77a, bad #e2735f.
  PanelGold = $41A4D9;
  Good = $7AC77F;
  Bad = $5F73E2;
var
  Loader: Boolean;   // this setup puts the mod loader in (install), or once did (remove)
  Searched: Boolean; // FindGame ran (it runs once: the folder page and the default folder use the same answer)
  Found, FoundHow: String;
  Heading, FoundLine: TNewStaticText;
  OldDirChange: TNotifyEvent;

function GetDriveType(Root: String): Cardinal; external 'GetDriveTypeW@kernel32.dll stdcall';

function HasGame(Dir: String): Boolean;
begin
  Result := (Dir <> '') and FileExists(AddBackslash(Dir) + Exe);
end;

// A folder that has the game, or one level below it (Epic Games\<game>, Games\<game>). '' when not.
function GameUnder(Dir: String): String;
var
  F: TFindRec;
begin
  Result := '';
  if (Dir = '') or not DirExists(Dir) then Exit;
  if HasGame(Dir) then begin Result := RemoveBackslashUnlessRoot(Dir); Exit; end;
  if FindFirst(AddBackslash(Dir) + '*', F) then
  try
    repeat
      if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0) and (F.Name <> '.') and (F.Name <> '..') and HasGame(AddBackslash(Dir) + F.Name) then
      begin
        Result := AddBackslash(Dir) + F.Name;
        Exit;
      end;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

// One Steam library. Steam names the folder "Darkest Dungeon(R) II" (with the registered sign), so both spellings are
// tried and then every game folder in it. The appmanifest is only logged: a library copied or restored by hand has none.
function InLibrary(Lib: String): String;
var
  Common: String;
begin
  Result := '';
  if Lib = '' then Exit;
  StringChangeEx(Lib, '/', '\', True);
  Common := AddBackslash(Lib) + 'steamapps\common\';
  if not DirExists(Common) then Exit;
  if FileExists(AddBackslash(Lib) + 'steamapps\appmanifest_' + SteamApp + '.acf') then Log('Looking in the Steam library ' + Lib + ' (it lists the game)')
  else Log('Looking in the Steam library ' + Lib + ' (it does not list the game)');
  if HasGame(Common + 'Darkest Dungeon' + #$00AE + ' II') then Result := Common + 'Darkest Dungeon' + #$00AE + ' II'
  else if HasGame(Common + 'Darkest Dungeon II') then Result := Common + 'Darkest Dungeon II'
  else Result := GameUnder(Common);
end;

// The whole file as text. Steam and Epic write UTF-8 without a byte order mark, so the bytes are decoded as UTF-8 here
// (a library under a user name with accents would otherwise not be found).
function ReadUtf8(FileName: String; var Text: String): Boolean;
var
  Raw: AnsiString;
begin
  Result := LoadStringFromFile(FileName, Raw);
  if Result then Text := UTF8Decode(Raw) else Text := '';
end;

// The value of every line  "Key"   "value"  (Steam's vdf) or  "Key": "value",  (Epic's JSON), with \\ made \.
function Values(Text, Key: String): TArrayOfString;
var
  Line, V: String;
  P, Q, N: Integer;
begin
  SetArrayLength(Result, 0);
  StringChangeEx(Text, #13, '', True);
  Text := Text + #10;
  while Length(Text) > 0 do
  begin
    P := Pos(#10, Text);
    Line := Trim(Copy(Text, 1, P - 1));
    Delete(Text, 1, P);
    if Pos('"' + Key + '"', Line) <> 1 then Continue;
    Line := Copy(Line, Length(Key) + 3, Length(Line));
    Q := Pos('"', Line);
    if Q = 0 then Continue;
    Line := Copy(Line, Q + 1, Length(Line));
    Q := Pos('"', Line);
    if Q = 0 then Continue;
    V := Copy(Line, 1, Q - 1);
    StringChangeEx(V, '\\', '\', True);
    StringChangeEx(V, '\/', '/', True);
    N := GetArrayLength(Result);
    SetArrayLength(Result, N + 1);
    Result[N] := V;
  end;
end;

function SteamLibraries(Steam: String): String;
var
  Text: String;
  Libs: TArrayOfString;
  I, J: Integer;
  Files: array[0..1] of String;
begin
  Result := '';
  Files[0] := AddBackslash(Steam) + 'steamapps\libraryfolders.vdf';
  Files[1] := AddBackslash(Steam) + 'config\libraryfolders.vdf';
  for J := 0 to 1 do
    if ReadUtf8(Files[J], Text) then
    begin
      Libs := Values(Text, 'path');
      Log('Steam lists ' + IntToStr(GetArrayLength(Libs)) + ' libraries in ' + Files[J]);
      for I := 0 to GetArrayLength(Libs) - 1 do
      begin
        Result := InLibrary(Libs[I]);
        if Result <> '' then Exit;
      end;
    end;
end;

function FromEpic(): String;
var
  F: TFindRec;
  Dir, Text: String;
  Locs: TArrayOfString;
  I: Integer;
begin
  Result := '';
  Dir := ExpandConstant('{commonappdata}\Epic\EpicGamesLauncher\Data\Manifests\');
  if FindFirst(Dir + '*.item', F) then
  try
    repeat
      if ReadUtf8(Dir + F.Name, Text) then
      begin
        Locs := Values(Text, 'InstallLocation');
        for I := 0 to GetArrayLength(Locs) - 1 do
          if HasGame(Locs[I]) then begin Result := RemoveBackslashUnlessRoot(Locs[I]); Exit; end;
      end;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

// The usual places on every fixed drive: Steam libraries and Epic or plain game folders.
function OnDrives(var How: String): String;
var
  C: Integer;
  D: String;
begin
  Result := '';
  for C := Ord('C') to Ord('Z') do
  begin
    D := Chr(C) + ':\';
    if GetDriveType(D) <> DRIVE_FIXED then Continue;
    How := 'Steam library on drive ' + Chr(C);
    Result := InLibrary(D + 'SteamLibrary');                     if Result <> '' then Exit;
    Result := InLibrary(D + 'Steam');                            if Result <> '' then Exit;
    Result := InLibrary(D + 'Program Files (x86)\Steam');        if Result <> '' then Exit;
    Result := InLibrary(D + 'Program Files\Steam');              if Result <> '' then Exit;
    Result := InLibrary(D + 'Games\Steam');                      if Result <> '' then Exit;
    Result := InLibrary(D + 'Games\SteamLibrary');               if Result <> '' then Exit;
    Result := InLibrary(D + 'SteamGames');                       if Result <> '' then Exit;
    How := 'Epic or game folder on drive ' + Chr(C);
    Result := GameUnder(D + 'Epic Games');                       if Result <> '' then Exit;
    Result := GameUnder(D + 'Program Files\Epic Games');         if Result <> '' then Exit;
    Result := GameUnder(D + 'Games\Epic Games');                 if Result <> '' then Exit;
    Result := GameUnder(D + 'Games');                            if Result <> '' then Exit;
  end;
  How := '';
end;

// Where is the game? Every place is logged (Setup's log: run it with /LOG), so a miss can be explained.
function FindGame(var How: String): String;
var
  S: String;
  Raw: AnsiString;
  Roots: array[0..2] of Integer;
  I: Integer;
begin
  Result := '';
  // 1. Windows' own list of installed programs (Steam writes it to the 32-bit view; HKCU too, just in case).
  Roots[0] := HKLM32; Roots[1] := HKLM64; Roots[2] := HKCU;
  for I := 0 to 2 do
      if RegQueryStringValue(Roots[I], 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App ' + SteamApp, 'InstallLocation', S) then
      begin
        Log('Windows lists the game at ' + S);
        // Steam writes this path as UTF-8 bytes read as ANSI, so the (R) sign arrives as two wrong letters ("Â®"):
        // seen on a real PC on 2026-12-11. Turned back into the real name, it is found.
        if not HasGame(S) then
        begin
          Raw := S;
          S := UTF8Decode(Raw);
        end;
        if HasGame(S) then begin Result := RemoveBackslashUnlessRoot(S); How := 'Steam, Windows'' list of installed programs'; Exit; end;
      end;
  // 2. Steam's own folder and its list of libraries (the game can be on another drive).
  if RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', S) or RegQueryStringValue(HKLM32, 'SOFTWARE\Valve\Steam', 'InstallPath', S)
     or RegQueryStringValue(HKLM64, 'SOFTWARE\Valve\Steam', 'InstallPath', S) then
  begin
    StringChangeEx(S, '/', '\', True);
    Log('Steam is at ' + S);
    How := 'Steam library';
    Result := InLibrary(S);
    if Result = '' then Result := SteamLibraries(S);
    if Result <> '' then Exit;
  end
  else Log('Steam is not in the registry');
  // 3. Epic Games Store (Darkest Dungeon II was there first).
  How := 'Epic Games';
  Result := FromEpic();
  if Result <> '' then Exit;
  // 4. The usual folders on every fixed drive.
  Result := OnDrives(How);
end;

procedure Search();
begin
  if Searched then Exit;
  Searched := True;
  // For checking only: /nofind=1 shows the page as on a PC where nothing was found; /nofind=2 tries only the drive scan.
  if ExpandConstant('{param:nofind|0}') = '1' then Found := ''
  else if ExpandConstant('{param:nofind|0}') = '2' then Found := OnDrives(FoundHow)
  else Found := FindGame(FoundHow);
  if Found = '' then Log('The game was not found automatically') else Log('Game found at ' + Found + ' (' + FoundHow + ')');
end;

function GameFolder(Param: String): String;
begin
  Search();
  Result := Found;
  if Result = '' then Result := ExpandConstant('{commonpf32}\Steam\steamapps\common\Darkest Dungeon') + #$00AE + ' II';
end;

// The line under the heading: found by itself, chosen by hand, or not there.
procedure ShowFound(Sender: TObject);
var
  Dir: String;
begin
  if OldDirChange <> nil then OldDirChange(Sender);
  Dir := RemoveBackslashUnlessRoot(Trim(WizardForm.DirEdit.Text));
  if (Found <> '') and (CompareText(Dir, Found) = 0) then
  begin
    FoundLine.Caption := 'Found automatically (' + FoundHow + '). Check the folder below, then click Next.';
    FoundLine.Font.Color := Good;
  end
  else if HasGame(Dir) then
  begin
    FoundLine.Caption := 'Darkest Dungeon II.exe is in this folder. Click Next.';
    FoundLine.Font.Color := Good;
  end
  else if Found = '' then
  begin
    FoundLine.Caption := 'NOT found automatically. Click Browse and choose the folder with Darkest Dungeon II.exe.';
    FoundLine.Font.Color := Bad;
  end
  else
  begin
    FoundLine.Caption := 'Darkest Dungeon II.exe is NOT in this folder. Click Browse, or type the folder.';
    FoundLine.Font.Color := Bad;
  end;
end;

// The dark style paints every label in its own text colour; a label left out of the font styling keeps its own.
procedure Gold(L: TNewStaticText);
begin
  L.StyleElements := [seClient, seBorder];
  L.Font.Color := PanelGold;
end;

procedure InitializeWizard();
var
  Page: TNewNotebookPage;
  Shift: Integer;
begin
  Search();
  // The folder remembered from last time no longer has the game (it was moved or installed again elsewhere) and the
  // search found it: show the found folder. A folder given on the command line (/DIR=) is left as it is.
  if (Found <> '') and (ExpandConstant('{param:dir|}') = '') and not HasGame(RemoveBackslashUnlessRoot(Trim(WizardForm.DirEdit.Text))) then
  begin
    Log('The folder shown (' + WizardForm.DirEdit.Text + ') has no game; using the one found');
    WizardForm.DirEdit.Text := Found;
  end;
  Page := WizardForm.SelectDirPage;
  WizardForm.SelectDirBitmapImage.Visible := False;
  Heading := TNewStaticText.Create(WizardForm);
  Heading.Parent := Page;
  Heading.AutoSize := False;
  Heading.WordWrap := True;
  Heading.Left := 0;
  Heading.Top := 0;
  Heading.Width := Page.ClientWidth;
  Heading.Height := ScaleY(48);
  Heading.Font.Size := 12;
  Heading.Font.Style := [fsBold];
  Gold(Heading);
  Heading.Caption := 'Choose your Darkest Dungeon II game folder (the folder with Darkest Dungeon II.exe)';
  FoundLine := TNewStaticText.Create(WizardForm);
  FoundLine.Parent := Page;
  FoundLine.AutoSize := False;
  FoundLine.WordWrap := True;
  FoundLine.Left := 0;
  FoundLine.Top := Heading.Top + Heading.Height + ScaleY(4);
  FoundLine.Width := Page.ClientWidth;
  FoundLine.Height := ScaleY(34);
  FoundLine.Font.Style := [fsBold];
  FoundLine.StyleElements := [seClient, seBorder];
  Shift := FoundLine.Top + FoundLine.Height + ScaleY(6) - WizardForm.SelectDirLabel.Top;
  WizardForm.SelectDirLabel.Visible := False;
  Shift := Shift - (WizardForm.SelectDirBrowseLabel.Top - WizardForm.SelectDirLabel.Top);
  WizardForm.SelectDirBrowseLabel.Top := WizardForm.SelectDirBrowseLabel.Top + Shift;
  WizardForm.SelectDirBrowseLabel.Left := 0;
  WizardForm.SelectDirBrowseLabel.Width := Page.ClientWidth;
  WizardForm.DirEdit.Top := WizardForm.DirEdit.Top + Shift;
  WizardForm.DirBrowseButton.Top := WizardForm.DirBrowseButton.Top + Shift;
  OldDirChange := WizardForm.DirEdit.OnChange;
  WizardForm.DirEdit.OnChange := @ShowFound;
  Gold(WizardForm.WelcomeLabel1);
  Gold(WizardForm.FinishedHeadingLabel);
end;

procedure CurPageChanged(CurPage: Integer);
begin
  if CurPage = wpSelectDir then ShowFound(WizardForm.DirEdit);
end;

function AddLoader(): Boolean;
begin
  Result := Loader;
end;

function Marker(): String;
begin
  Result := ExpandConstant('{app}\{#Plugin}\uninstall\mod-loader-added-by-this-setup.txt');
end;

// ---- Windows Firewall --------------------------------------------------------------------------------------------

// Written once the rule is in: the game program the rule is for. Same game folder and the rule still there = nothing to do.
function FwMarker(): String;
begin
  Result := ExpandConstant('{app}\{#Plugin}\uninstall\firewall-rule-added-by-this-setup.txt');
end;

// Looking needs no administrator rights. netsh answers 0 when a rule with this name exists, 1 when none does.
function FwRuleExists(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\netsh.exe'), 'advfirewall firewall show rule name="' + FwRule + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// Changing the firewall needs administrator rights. With them already: run. Without: Windows asks once ("allow changes").
// Never called in a silent run without rights (see the callers), so the mod's own updater cannot bring up a prompt.
function AsAdmin(Params: String): Boolean;
var
  Code: Integer;
begin
  if IsAdmin then Result := Exec(ExpandConstant('{cmd}'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code)
  else Result := ShellExec('runas', ExpandConstant('{cmd}'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code);
  if not Result then Log('Windows Firewall: the command did not run (' + IntToStr(Code) + '; 1223 = permission not given)');
end;

// One inbound rule for the game's program: private (home) networks only, TCP, the mod's ports only. An old rule of the
// same name is taken out in the same step, so there is only ever one (also after the game was moved).
procedure AddFirewallRule();
var
  Game, Was: String;
  Raw: AnsiString;
begin
  Game := ExpandConstant('{app}\') + Exe;
  Was := '';
  if LoadStringFromFile(FwMarker(), Raw) then Was := Trim(UTF8Decode(Raw));
  if (CompareText(Was, Game) = 0) and FwRuleExists() then
  begin
    Log('Windows Firewall: the rule is already there');
    Exit;
  end;
  if WizardSilent() and not IsAdmin then
  begin
    Log('Windows Firewall: silent run without administrator rights, so the rule is not added (run Setup by hand to add it)');
    Exit;
  end;
  AsAdmin('/C netsh advfirewall firewall delete rule name="' + FwRule + '" >nul 2>&1 & netsh advfirewall firewall add rule name="' + FwRule + '"'
    + ' description="Lets phones on the home network open the DD2 Couch Co-op+ controller page. Added by the mod''s Setup; removing the mod removes it."'
    + ' dir=in action=allow program="' + Game + '" protocol=TCP localport=' + FwPorts + ' profile=private enable=yes');
  if FwRuleExists() then
  begin
    ForceDirectories(ExtractFileDir(FwMarker()));
    SaveStringToFile(FwMarker(), UTF8Encode(Game), False);
    Log('Windows Firewall: rule added for ' + Game + ' (private networks, TCP ' + FwPorts + ')');
  end
  else Log('Windows Firewall: the rule was not added. Phones on the home network may not reach the game until Windows is told to allow it.');
end;

// Removing the mod removes its rule. A silent removal without administrator rights leaves it and says so in the log.
procedure RemoveFirewallRule();
begin
  if not FwRuleExists() then Exit;
  if UninstallSilent() and not IsAdmin then
  begin
    Log('Windows Firewall: silent removal without administrator rights, so the rule "' + FwRule + '" stays');
    Exit;
  end;
  AsAdmin('/C netsh advfirewall firewall delete rule name="' + FwRule + '"');
  if FwRuleExists() then Log('Windows Firewall: the rule "' + FwRule + '" is still there') else Log('Windows Firewall: rule removed');
end;

function GameRunning(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), '/C tasklist /FI "IMAGENAME eq ' + Exe + '" | find /I "Darkest Dungeon"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// The mod's own updater starts this Setup as the game closes, with /SILENT /DIR=<game folder> /WAITGAME=1: wait (up to
// 2 minutes) until the game is gone. If it is still running then, PrepareToInstall stops and nothing is changed.
function InitializeSetup(): Boolean;
var
  I: Integer;
begin
  Result := True;
  if ExpandConstant('{param:waitgame|0}') <> '1' then Exit;
  for I := 1 to 120 do
  begin
    if not GameRunning() then begin Log('The game has closed (waited ' + IntToStr(I - 1) + ' s)'); Exit; end;
    Sleep(1000);
  end;
  Log('The game is still running after 2 minutes');
end;

function NextButtonClick(Page: Integer): Boolean;
begin
  Result := True;
  if (Page = wpSelectDir) and not HasGame(WizardDirValue) then
  begin
    SuppressibleMsgBox('"' + Exe + '" is not in that folder, so the mod cannot go there.' + #13#10#13#10 + 'Steam: right-click Darkest Dungeon II, Manage, Browse local files. Choose the folder that opens.' + #13#10 + 'Epic: the game''s folder under Epic Games.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Saves, Spare: String;
  Code: Integer;
begin
  Result := '';
  if not HasGame(ExpandConstant('{app}')) then
  begin
    Result := '"' + Exe + '" is not in ' + ExpandConstant('{app}') + '.';
    Exit;
  end;
  if GameRunning() then
  begin
    Result := 'Darkest Dungeon II is running. Close the game, then run this setup again.';
    Exit;
  end;
  // The mod loader goes in when the game has none, and is refreshed when an earlier setup of this mod put it there.
  Loader := FileExists(Marker()) or not (FileExists(ExpandConstant('{app}\winhttp.dll')) or DirExists(ExpandConstant('{app}\BepInEx\core')));
  Log('Mod loader added by this setup: ' + IntToStr(Ord(Loader)));
  // Not in the updater's silent runs: every update would leave another copy, and there is one from the first install.
  if WizardIsTaskSelected('saves') and not WizardSilent() then
  begin
    Saves := ExpandConstant('{userappdata}\..\LocalLow\RedHook\Darkest Dungeon II\SaveFiles');
    Spare := Saves + ' before co-op mod ' + GetDateTimeString('yyyy-mm-dd hh.nn', '-', '.');
    Code := -1;
    if DirExists(Saves) and Exec(ExpandConstant('{cmd}'), '/C xcopy "' + Saves + '" "' + Spare + '\" /E /I /Q /Y', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
      Log('Save files copied to ' + Spare)
    else
    begin
      Log('The save files could not be copied (' + IntToStr(Code) + ')');
      if SuppressibleMsgBox('Your save files were not copied. They were expected here:' + #13#10#13#10 + Saves + #13#10#13#10 + 'The mod does not change them, but a copy is safer. Install the mod anyway?', mbConfirmation, MB_YESNO, IDYES) = IDNO then
        Result := 'Nothing was installed. Copy your save files by hand, or run this setup again without that box ticked.';
    end;
  end;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if (Step = ssPostInstall) and Loader then
    SaveStringToFile(Marker(), 'This setup added the mod loader (BepInEx). Removing the mod removes the loader too, unless other mods are there.' + #13#10, False);
  if (Step = ssPostInstall) and WizardIsTaskSelected('firewall') then AddFirewallRule();
end;

function HasEntries(Dir: String): Boolean;
var
  F: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Dir) + '*', F) then
  try
    repeat
      if (F.Name <> '.') and (F.Name <> '..') then Result := True;
    until Result or not FindNext(F);
  finally
    FindClose(F);
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := not GameRunning();
  if not Result then SuppressibleMsgBox('Darkest Dungeon II is running. Close the game, then remove the mod again.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  App, Bep: String;
begin
  App := ExpandConstant('{app}');
  Bep := App + '\BepInEx';
  if Step = usUninstall then
  begin
    Loader := FileExists(Marker());
    DeleteFile(Marker());
    RemoveFirewallRule();
  end;
  if Step = usPostUninstall then
  begin
    // The mod's own settings and whatever it wrote beside itself.
    DeleteFile(Bep + '\config\ashmatonia.dd2couchcoopplus.cfg');
    DelTree(App + '\{#Plugin}', True, True, True);
    // Always: the screen share window's own browser profile, and a downloaded update that was never installed.
    DelTree(Bep + '\cache\DD2CouchCoopPlus-share-browser', True, True, True);
    DelTree(AddBackslash(GetTempDir()) + 'Dd2CouchCoopPlus-update', True, True, True);
    if not Loader then Exit;
    if HasEntries(Bep + '\plugins') or HasEntries(Bep + '\patchers') then
    begin
      Log('Other mods are there: the mod loader stays.');
      Exit;
    end;
    DeleteFile(App + '\winhttp.dll');
    DeleteFile(App + '\doorstop_config.ini');
    DeleteFile(App + '\.doorstop_version');
    DeleteFile(Bep + '\LogOutput.log');
    DeleteFile(Bep + '\config\BepInEx.cfg');
    DelTree(Bep + '\core', True, True, True);
    DelTree(Bep + '\cache', True, True, True);
    // Only if empty: anything else of the player's stays.
    RemoveDir(Bep + '\plugins');
    RemoveDir(Bep + '\patchers');
    RemoveDir(Bep + '\config');
    RemoveDir(Bep);
  end;
end;

// Helper functions for the 1.9.2 interactive and unattended installers.
function WebViewRegistered(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root,
    'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version)
    and (Version <> '') and (Version <> '0.0.0.0');
end;

function HasWebView: Boolean;
begin
  Result := WebViewRegistered(HKLM32) or WebViewRegistered(HKCU);
end;

function KnownPlayer(const Path: String): Boolean;
var
  Hash: String;
begin
  Result := False;
  if not FileExists(Path) then exit;
  Hash := GetSHA256OfFile(Path);
  Result := (CompareText(Hash, '{#PlayerHash}') = 0) or
            (CompareText(Hash, '{#LegacyPlayerHash}') = 0);
end;

procedure CheckFile(const Path, Hash: String);
begin
  if not FileExists(Path) or (CompareText(GetSHA256OfFile(Path), Hash) <> 0) then
    RaiseException(CustomMessage('Checksum') + ' ' + ExtractFileName(Path));
end;

// Stage a private copy before verifying. Setup never loads binaries from the download folder.
procedure StageFile(const SourcePath, Target: String);
begin
  if not FileCopy(SourcePath, Target, False) then RaiseException(SysErrorMessage(DLLGetLastError));
end;

procedure DownloadChecked(const Url, Name, Hash: String);
begin
  if ExpandConstant('{param:OFFLINE|0}') = '1' then RaiseException(CustomMessage('Missing') + ' ' + Name);
  DownloadPage.Clear;
  DownloadPage.Add(Url, Name, Hash);
  DownloadPage.Show;
  try
    DownloadPage.Download;
  finally
    DownloadPage.Hide;
  end;
end;

function EnsureRuntime(Desktop: Boolean; var NeedsRestart: Boolean): String;
var
  Path, Local, Prompt: String;
  Code: Integer;
  Started: Boolean;
begin
  Result := CustomMessage('Missing');
  if Desktop then Prompt := CustomMessage('Runtime') else Prompt := CustomMessage('Web');
  { Verification runs must never install or elevate system prerequisites. }
  if IsVerification then exit;
  if not Desktop and (ExpandConstant('{param:OFFLINE|0}') = '1') then exit;
  if not WizardSilent and (MsgBox(Prompt, mbConfirmation, MB_YESNO) <> IDYES) then exit;
  repeat
    try
      if Desktop then begin
        Path := ExpandConstant('{tmp}\{#DesktopFile}');
        Local := ExpandConstant('{src}\{#DesktopFile}');
        if FileExists(Local) then StageFile(Local, Path)
        else DownloadChecked('https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.34/{#DesktopFile}', '{#DesktopFile}', '{#DesktopHash}');
        CheckFile(Path, '{#DesktopHash}');
        Started := ShellExec('runas', Path, '/install /quiet /norestart', ExpandConstant('{tmp}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
      end else begin
        Path := ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe');
        if not FileExists(Path) then ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
        CheckFile(Path, '{#WebHash}');
        Started := Exec(Path, '/silent /install', ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, Code);
      end;
      if Started and (Code = 3010) then begin
        NeedsRestart := True;
        Result := CustomMessage('Restart');
        exit;
      end;
      Log(Format('Runtime installer returned %d', [Code]));
      if Desktop then begin
#ifdef Lite
        if HasDesktop8 then Result := '';
#endif
      end else if HasWebView then Result := '';
      if Result = '' then exit;
    except
      Result := GetExceptionMessage;
      Log(Result);
    end;
    if WizardSilent then exit;
  until MsgBox(Result + #13#10 + CustomMessage('Retry'), mbError, MB_RETRYCANCEL) <> IDRETRY;
end;

procedure PreparePlayer;
var
  Folder, Archive, Local: String;
begin
  if KnownPlayer(ExpandConstant('{app}\release\libmpv-2.dll')) then begin
    Log('Player: reuse verified installation');
    exit;
  end;
  Folder := ExpandConstant('{tmp}\player');
  ForceDirectories(Folder);
  Archive := ExpandConstant('{tmp}\mpv.7z');
#ifdef Smart
  Log('Player: embedded archive');
  if not FileExists(Archive) then ExtractTemporaryFile('mpv.7z');
#else
  Local := ExpandConstant('{src}\mpv.7z');
  if not FileExists(Local) then Local := ExpandConstant('{src}\{#PlayerArchive}');
  if FileExists(Local) then begin
    Log('Player: local archive');
    StageFile(Local, Archive);
  end else if FileExists(ExpandConstant('{src}\libmpv-2.dll')) then begin
    Log('Player: local DLL');
    StageFile(ExpandConstant('{src}\libmpv-2.dll'), Folder + '\libmpv-2.dll');
    if not KnownPlayer(Folder + '\libmpv-2.dll') then RaiseException(CustomMessage('Checksum'));
    PlayerReady := True;
    exit;
  end else begin
    Log('Player: upstream archive');
    DownloadChecked('https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/{#PlayerArchive}', 'mpv.7z', '{#ArchiveHash}');
  end;
#endif
  CheckFile(Archive, '{#ArchiveHash}');
  ExtractArchive(Archive, Folder, '', False, nil);
  CheckFile(Folder + '\libmpv-2.dll', '{#PlayerHash}');
  PlayerReady := True;
end;

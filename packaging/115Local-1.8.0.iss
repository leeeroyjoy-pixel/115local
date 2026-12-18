#define Product "115 Local"
#define AppVersion "1.8.0"
[Setup]
AppId={{D08C1817-AB38-49AE-9920-AE53E378D6C2}
AppName={#Product}
AppVersion={#AppVersion}
VersionInfoVersion=1.8.0.0
AppPublisher=leeeroyjoy-pixel
AppPublisherURL=https://github.com/leeeroyjoy-pixel/115local
AppSupportURL=https://github.com/leeeroyjoy-pixel/115local/issues
DefaultDirName={localappdata}\Programs\115Local
DefaultGroupName=115 Local
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=no
UsePreviousTasks=no
Uninstallable=not IsVerification
CreateUninstallRegKey=not IsVerification
UninstallDisplayIcon={app}\release\115Local.exe
WizardStyle=modern
SetupIconFile=..\src\app.ico
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
MinVersion=10.0.17763
Compression=lzma2/normal
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=115Local-1.8.0-win-x64-Setup
CloseApplications=no
RestartApplications=no
ArchiveExtraction=full

[Languages]
Name: "zh"; MessagesFile: "{#CompilerFiles}\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
zh.Player=安装内置播放组件 libmpv（从 GitHub 下载约 31 MB，需联网）
en.Player=Install the libmpv player component (31 MB download from GitHub)
zh.PlayerFailed=播放组件下载或校验失败。是否跳过组件，继续安装主程序？可以稍后重新运行安装包补装。
en.PlayerFailed=Could not download or verify the player. Continue without it? Run Setup again later to add playback.
zh.InitFailed=片库初始化失败，请查看安装目录下的 logs\client.log。
en.InitFailed=Library initialization failed. Check logs\client.log under the installation directory.
zh.Running=请退出此目录中正在运行的 115 Local 后重试。
en.Running=Please close 115 Local in the installation directory before continuing.

[Tasks]
Name: "player"; Description: "{cm:Player}"; GroupDescription: "{#Product}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}\release"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{tmp}\player\libmpv-2.dll"; DestDir: "{app}\release"; Flags: external ignoreversion; Check: InstallPlayer; ExternalSize: 125829120
Source: "..\使用说明.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\Wiki说明.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\云端整理说明.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\云下载说明.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "release.md"; DestDir: "{app}"; DestName: "安装说明.md"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\115 Local"; Filename: "{app}\release\115Local.exe"; WorkingDir: "{app}\release"; Check: not IsVerification
Name: "{userdesktop}\115 Local"; Filename: "{app}\release\115Local.exe"; WorkingDir: "{app}\release"; Tasks: desktopicon; Check: not IsVerification

[Run]
Filename: "{app}\release\115Local.exe"; Description: "{cm:LaunchProgram,115 Local}"; Flags: nowait postinstall skipifsilent; Check: CanLaunch

[Code]
var
  DownloadPage: TDownloadWizardPage;
  PlayerReady, LibraryReady: Boolean;

function IsVerification: Boolean;
begin
  Result := ExpandConstant('{param:VERIFYSETUP|0}') = '1';
end;

function InstallPlayer: Boolean;
begin
  Result := PlayerReady;
end;

function CanLaunch: Boolean;
begin
  Result := LibraryReady and not IsVerification;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), nil);
  DownloadPage.ShowBaseNameInsteadOfUrl := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  AppExe, TempFolder: String;
begin
  Result := '';
  PlayerReady := False;
  AppExe := ExpandConstant('{app}\release\115Local.exe');
  if not IsVerification and FileExists(AppExe) and CheckForMutexes('Local\View115LocalDesktop') then begin
    Result := CustomMessage('Running');
    exit;
  end;
  if not WizardIsTaskSelected('player') then exit;
  TempFolder := ExpandConstant('{tmp}\player');
  DownloadPage.Clear;
  DownloadPage.Add('https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261210/mpv-dev-x86_64-20261210-git-afd386480c.7z', 'mpv.7z', '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      ForceDirectories(TempFolder);
      ExtractArchive(ExpandConstant('{tmp}\mpv.7z'), TempFolder, '', False, nil);
      if not FileExists(TempFolder + '\libmpv-2.dll') then RaiseException('libmpv-2.dll missing');
      PlayerReady := True;
    except
      Result := GetExceptionMessage;
      Log(Result);
      if not DownloadPage.AbortedByUser then
        if SuppressibleMsgBox(CustomMessage('PlayerFailed'), mbConfirmation, MB_YESNO, IDNO) = IDYES then Result := '';
    end;
  finally
    DownloadPage.Hide;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  LibraryReady := FileExists(ExpandConstant('{app}\data\library.db')) and
    FileExists(ExpandConstant('{app}\data\wiki14\catalog.db')) and
    FileExists(ExpandConstant('{app}\data\wiki14\wiki.db'));
  if not LibraryReady then begin
    if Exec(ExpandConstant('{app}\release\115Local.exe'), '--init-empty',
      ExpandConstant('{app}\release'), SW_HIDE, ewWaitUntilTerminated, Code) then
      LibraryReady := Code = 0;
  end;
  if not LibraryReady then RaiseException(CustomMessage('InitFailed'));
end;

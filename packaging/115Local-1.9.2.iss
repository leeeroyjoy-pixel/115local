#define Product "115 Local"
#define AppVersion "1.9.2"
#ifdef Smart
#define Lite
#endif
#define PlayerArchive "mpv-dev-x86_64-20261210-git-afd386480c.7z"
#define ArchiveHash "9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5"
#define PlayerHash "0cdea144d82472c0fa7b74e6184d30cbea123d2bcad9f4f8dec9bded4fccb62a"
#define LegacyPlayerHash "75e7023694f91a67a3ccdb376b7c3339703001d6b8fed8fa90c698835f0454ff"
#define DesktopFile "windowsdesktop-runtime-8.0.34-win-x64.exe"
#define DesktopHash "37aa8a02acc1973ddd7e3de993a02007ccef26b48fa35b09d087fa8ab4602795"
[Setup]
AppId={{D08C1817-AB38-49AE-9920-AE53E378D6C2}
AppName={#Product}
AppVersion={#AppVersion}
VersionInfoVersion=1.9.2.0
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
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=..\dist
#ifdef Smart
OutputBaseFilename=115Local-1.9.2-win-x64-Smart-Setup
#elif defined(Lite)
OutputBaseFilename=115Local-1.9.2-win-x64-Lite-Setup
#else
OutputBaseFilename=115Local-1.9.2-win-x64-Setup
#endif
CloseApplications=no
RestartApplications=no
ArchiveExtraction=full
ExtraDiskSpaceRequired=536870912

[Languages]
Name: "zh"; MessagesFile: "{#CompilerFiles}\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
zh.Standard=此目录已安装标准版。请用标准版升级，或选择其他目录安装。
en.Standard=Use the standard installer to upgrade this installation or choose a different directory.
zh.Runtime=缺少 .NET 8 桌面运行时 (x64)。将从微软下载并安装，可能需要管理员权限。是否继续？
en.Runtime=.NET 8 Desktop Runtime (x64) is required. Download and install it from Microsoft? This may require administrator privileges.
zh.Web=缺少 WebView2 运行时。是否使用微软安装程序联网补装？
en.Web=WebView2 Runtime is required. Download and install it using the Microsoft installer?
zh.Missing=所需运行时尚未安装。请检查网络或手动安装后重试。
en.Missing=A required runtime is missing. Check your connection or install it manually and retry.
zh.Restart=请先重启 Windows，再重新运行安装程序。
en.Restart=Restart Windows before running Setup again.
zh.Retry=安装失败。请检查网络或使用离线组件后重试。
en.Retry=Installation failed. Check your connection or use the offline component and retry.
zh.Checksum=组件校验失败，已停止使用该文件。
en.Checksum=Component checksum mismatch. This file will not be used.
#ifdef Smart
zh.Player=安装内置播放器（已包含，无需联网）
en.Player=Install the bundled player (no download)
#else
zh.Player=安装内置播放器（优先本地 mpv.7z，否则从 GitHub 下载约 31 MB）
en.Player=Install the player (local mpv.7z first, otherwise 31 MB from GitHub)
#endif
#ifdef Smart
zh.PlayerFailed=内置播放器解压失败。请检查磁盘空间和安装包完整性。可重试，或选择“忽略”先安装主程序。
en.PlayerFailed=Could not extract the bundled player. Check available space and installer integrity. Retry or ignore to install without playback.
#else
zh.PlayerFailed=播放器未安装。请将正确的 mpv.7z 放在安装程序旁后重试，或使用含播放器的智能版。选择“忽略”可先安装主程序，稍后重跑安装包补装。
en.PlayerFailed=Player unavailable. Place a verified mpv.7z beside Setup and retry, or use the Smart installer. Ignore to continue without the player and install it later.
#endif
zh.InitFailed=片库初始化失败，请查看安装目录下的 logs\client.log。
en.InitFailed=Library initialization failed. Check logs\client.log under the installation directory.
zh.Running=请退出此目录中正在运行的 115 Local 后重试。
en.Running=Please close 115 Local in the installation directory before continuing.

[Tasks]
Name: "player"; Description: "{cm:Player}"; GroupDescription: "{#Product}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "base\catalog.pack"; Flags: dontcopy nocompression solidbreak
Source: "base\wiki.pack"; Flags: dontcopy nocompression
; These files are extracted only when needed. Never execute an adjacent EXE directly.
Source: "{#CompilerFiles}\MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy solidbreak
#ifdef Smart
Source: "{#CompilerFiles}\mpv.7z"; Flags: dontcopy nocompression
#endif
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

#ifdef Lite
function HasDesktop8: Boolean;
var
  Versions: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Versions) then
    for I := 0 to GetArrayLength(Versions)-1 do
      if (Pos('8.0.', Versions[I]) = 1) and (Pos('-', Versions[I]) = 0) then begin
        Result := True;
        exit;
      end;
end;
#endif

#include "prerequisites.iss"


function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Choice: Integer;
begin
  Result := '';
  PlayerReady := False;
  if not IsVerification and FileExists(ExpandConstant('{app}\release\115Local.exe')) and
      CheckForMutexes('Local\View115LocalDesktop') then begin
    Result := CustomMessage('Running');
    exit;
  end;
#ifdef Lite
  if FileExists(ExpandConstant('{app}\release\coreclr.dll')) then begin
    Result := CustomMessage('Standard');
    exit;
  end;
#endif
#ifdef Lite
  if not HasDesktop8 then begin
    Result := EnsureRuntime(True, NeedsRestart);
    if Result <> '' then exit;
  end else Log('Dependency: desktop present');
#endif
  if not HasWebView then begin
    Result := EnsureRuntime(False, NeedsRestart);
    if Result <> '' then exit;
  end else Log('Dependency: WebView2 present');
  if not WizardIsTaskSelected('player') then exit;
  repeat
    try
      PreparePlayer;
      Result := '';
      exit;
    except
      Result := GetExceptionMessage;
      Log(Result);
      if WizardSilent then exit;
      Choice := MsgBox(Result + #13#10 + CustomMessage('PlayerFailed'), mbError, MB_ABORTRETRYIGNORE);
      if Choice = IDIGNORE then Result := '';
    end;
  until Choice <> IDRETRY;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  ExtractTemporaryFile('catalog.pack');
  ExtractTemporaryFile('wiki.pack');
  LibraryReady := Exec(ExpandConstant('{app}\release\115Local.exe'),
    ExpandConstant('--install-base "{tmp}"'), ExpandConstant('{app}\release'),
    SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if not LibraryReady then RaiseException(CustomMessage('InitFailed'));
end;

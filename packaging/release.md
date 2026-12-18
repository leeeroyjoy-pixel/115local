## 115 Local 1.7.1 for Windows x64

请下载 **115Local-1.7.1-win-x64-Setup.exe**。对应的 .sha256 文件可用于核对下载内容。

- 云端整理支持一次扫描、跨类别勾选和逐类确认。每类执行成功后，自动更新其他清单。
- 随机多宫格，可从全部影片或当前筛选中同时播放 4、6 或 8 部不同作品。固定喜欢的格子后按 R 更换其他影片。
- 安装到当前用户目录，包含 .NET 8 桌面运行库。首次安装创建空片库，不含个人数据或预置影片目录。
- 需要 Microsoft Edge WebView2 运行时。缺少时请安装 [Microsoft WebView2 Evergreen](https://developer.microsoft.com/microsoft-edge/webview2/)。
- 安装向导默认勾选播放器，会联网从 [mpv Windows 构建项目](https://github.com/shinchiro/mpv-winbuild-cmake/releases/tag/20261210) 下载约 31 MB 的 x64 组件并验证 SHA-256。也可取消勾选或在下载失败时跳过，之后重跑安装程序补装。没有该组件时无法内置播放。
- 启动后在左下角扫码登录 115，点击「同步片库」。打开 Wiki 的「更新中心」按需更新作品资料。标签默认跟随系统语言。
- 云端整理先展示清单，需明确核对并确认才会写入 115。重装和卸载保留当前安装目录里的片库、授权和本地记录。已有便携版可继续使用原目录，新安装不会自动迁移其资料。
- 安装程序未做代码签名。请从本仓库下载，使用 PowerShell 的 `Get-FileHash .\115Local-1.7.1-win-x64-Setup.exe -Algorithm SHA256` 核对校验值。

# 115 Local

Windows x64 个人影音库客户端。用 115 账号同步网盘文件，按电影墙浏览作品，核对 Wiki 的拥有状态，管理云下载和云端整理。

## 影片喜好与悬停控制（1.8.0）

单片播放时可在底栏标记「喜欢」或「不喜欢」，再点一次取消。标记按作品保存在本机，与收藏相互独立。在「全部作品 → 筛选 → 观看状态」可按喜好找片。

多宫格的控制条默认隐藏。鼠标移到影片上可标记或操作该格，移到播放区顶部可切换布局或换一批。移开后自动收起。

## Wiki 一键云下载（1.8.0）

在 Wiki 海报或表格页设置筛选和排序，点击「一键云下载」即可跨页提交最多 100 条有效链接。默认使用上次批量提交的目录，首次使用时查找根目录下的 `/云下载`。点击即提交，可能消耗 115 配额。详见 [Wiki 使用说明](Wiki说明.md)。

## 连续整理（1.7.1）

扫描一次后可在多个类别勾选候选项，逐类核对执行。核验成功后自动更新各类建议，保留未变化的勾选。清洗文件名后可以直接继续检查完全重复内容。

## 随机多宫格（1.7.0）

在电影墙点击「随机多宫格」，选择全部影片或当前筛选。可切换 2×2、3×2、4×2 布局。各格独立暂停、拖动进度、切换声音、固定与换片。「换一批」只更换未固定的作品，多宫格不改动单片播放进度。

## 下载安装

**[下载 Windows x64 安装包 1.8.0](https://github.com/leeeroyjoy-pixel/115local/releases/download/v1.8.0/115Local-1.8.0-win-x64-Setup.exe)** · [发布说明与 SHA-256](https://github.com/leeeroyjoy-pixel/115local/releases/tag/v1.8.0)

安装包已包含 .NET 8，首次启动前自动创建空片库。安装向导默认联网下载并校验可选的 libmpv 播放组件，可稍后重跑安装包补装。需安装 Microsoft Edge WebView2 运行时。安装程序未做代码签名。

打开程序后在左下角登录 115，点击「同步片库」，再到 Wiki 的「更新中心」按需获取作品资料。安装版和已有便携版使用各自的片库，卸载不会删除安装目录中的个人数据。

## 功能

- **电影墙** 支持影片封面、演员跳转、分片连播、播放进度、收藏和手动匹配。
- **Wiki** 可浏览作品和演员，区分已拥有、未拥有和待核对。类型标签可多选，译名默认跟随 Windows 显示语言。
- **云下载** 可将链接暂存到本机，核对后批量提交到 115。
- **云端整理** 按目录只读扫描，使用本地规则生成清单。可查重、按分片比对版本、清洗文件名、归档和核对疑似广告。写入前需要勾选并确认具体计划。回收操作不清空回收站。

## 从源码启动

使用 Windows x64、.NET 8 SDK、PowerShell 7 和 WebView2 运行时。构建时需要能够从 NuGet 还原依赖。播放器另需自行提供兼容的 Windows x64 `libmpv-2.dll`，放在 `release` 目录内，与 `115Local.exe` 相邻。

在仓库根目录使用 PowerShell 运行以下命令。

```powershell
.\build.ps1
$init = Start-Process .\release\115Local.exe -ArgumentList '--init-empty' -Wait -PassThru -WindowStyle Hidden
$init.ExitCode
```

首次初始化返回 0 表示已创建并验证空片库。已有数据时返回 2 并跳过，其他错误可查看 `logs/client.log`。初始化仅需执行一次。双击 `release\115Local.exe` 打开客户端，选择「115 登录」扫码，再点击「同步片库」。新片库不含作品资料，可在 Wiki 的「更新中心」选取月份导入。

保留项目根目录和 `release` 的目录层级。程序会在 `release` 的上一级读写本地数据。历史资料导入脚本位于 `tools`，日常运行无需 Python、MCP 或 115-Desktop。

## 验证

如需自行打包，使用 PowerShell 7 运行 `.\packaging\build-installer.ps1 -TestDesktop`。构建会下载并校验便携编译器，创建隔离的测试安装，检查空片库、桌面界面、离线播放和重装。安装包和校验文件输出至 `dist/`。

在空片库初始化完成后，可运行两个无需真实网盘写入的测试。

```powershell
foreach ($flag in '--tidy-test','--offline-feed-test') {
    $process = Start-Process .\release\115Local.exe -ArgumentList $flag -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode) { throw "Failed $flag" }
}
```

完整的 `tests/smoke.ps1` 依赖已填充的测试片库、特定分片样例和播放器。其 `-Online` 选项需要已授权的 115 账号。

## 数据与隐私

仓库不附带用户登录信息、网盘清单、影片、参考数据库、封面缓存、任务、日志或第三方播放器二进制文件。登录会话使用 Windows 当前用户的 DPAPI 保护。程序可沿用本机当前用户已有的 115 授权。同步网盘、播放、在线资料更新和云下载会访问对应网络服务。使用前请核实当前登录账号以及所选文件的范围。

请将 `data/`、`cache/`、`logs/`、`backups/` 和本地构建产物保留在版本控制之外。仅处理有权访问的文件和资源。

## 使用指南

[客户端使用说明](使用说明.md) · [Wiki](Wiki说明.md) · [云下载](云下载说明.md) · [云端整理](云端整理说明.md)

# Codex Quota Tray 交接说明

更新日期：2026-08-27

## 1. 项目概览

这是一个 .NET 8 WinForms 托盘程序，在 Windows 任务栏右侧直接显示 Codex 主额度的剩余百分比。程序通过本机 Codex `app-server` 读取账号额度和使用历史，不会发起模型对话，因此正常刷新不会消耗模型 token。

当前项目面向 `win-x64`。本地 `dist` 目录不纳入 Git，当前发布版本为：

- `dist\CodexQuota-net8-x64-v1.1.exe`：v1.1 框架依赖版，需要安装 .NET 8 Windows Desktop Runtime。

v1.1 已包含 Plus 的 5 小时和周额度曲线切换、双窗口独立采样以及 Pro 的单周额度适配。历史构建保存在本地 `artifacts` 目录。后续未经用户明确要求发布，不要覆盖当前版本。

## 2. 当前功能

- 托盘图标显示剩余额度整数；绿色、橙色、红色随额度变化；三位数 `100` 会自适应字号，确保三个数字完整显示。
- 自动按 app-server 返回的额度窗口适配套餐：Plus 以 5 小时额度作为托盘和主卡数据，并在下方显示周额度摘要；Pro 只有周额度时保持原单窗口紧凑布局，不预留空白。
- 默认每分钟刷新，可设置为 30 秒、1 分钟、5 分钟或 10 分钟。
- 自动刷新失败后等待 2 秒、5 秒重试两次；仍失败则等下一周期，不显示失败提示。
- 手动刷新会显示正在刷新、成功或失败状态，刷新图标会旋转。
- 单实例运行；重复启动只唤起已有实例。
- 详情卡弹出时使用 160ms 淡入和 8px 上移动画；隐藏仍立即完成。
- 支持白天、夜间和跟随系统主题。
- 支持自定义背景图，以及白天主题的白色蒙层和夜间主题的黑色蒙层。
- Windows 支持时使用原生 DWM 圆角，不支持时使用 WinForms Region 回退。
- 支持 Codex `account/usage/read` Token 日用量曲线；缺失日期补零。
- 支持每次本地采样的额度使用曲线，范围包括今日 9:00–20:00、1/6/24 小时、7/30 天。
- Plus 同时保存 5 小时和周额度样本，可在右键菜单的“额度使用曲线 → 额度窗口”中切换；选择会持久化。Pro 只有周额度时隐藏该子菜单并固定显示周曲线，且不会覆盖用户原有的 Plus 偏好。
- 曲线窗口只影响历史查询和图表标题；托盘图标、主卡大数字和主进度条始终继续跟随 app-server 的主窗口。
- 额度使用曲线右上角显示所选范围内的累计使用百分比；额度重置导致曲线回落时，按“重置前增量 + 新窗口已使用”继续累计。
- 可设置充值日期，并按一个自然月计算本地“预计到期”日期；未设置时不显示。
- 支持通过 Codex app-server 启动 ChatGPT 登录；仍需本机存在 Codex CLI 或官方编辑器插件携带的 Codex 运行组件。
- 首次运行默认开启开机启动，可从右键菜单关闭。

## 3. 关键用户决定

- 不使用 Superpowers；后续开发也不要启用或生成 Superpowers 流程文件。
- 只显示主额度，不显示 Spark。
- 自动刷新失败必须静默，不能弹窗或托盘提醒。
- 手动刷新必须明确显示成功或失败。
- 订阅到期只显示日期，不显示小时。
- Token 图表默认不显示“今日消耗”汇总值。
- Token 历史缺失日期必须补零，不能直接跨日连线。
- UI 自测保持简化；不要为了测试启动多个托盘实例。
- 更新正在运行的 EXE 前，通过托盘“退出”优雅关闭，不要强制结束进程。

## 4. 数据来源和隐私

Codex app-server 方法：

- `account/rateLimits/read`：Codex 主额度窗口及可选的次额度窗口；不读取 Spark。
- `account/usage/read`：Token 使用历史。
- `account/read`：生成稳定的本地账号标识，用于隔离额度采样历史。
- `account/login/start` / `account/login/cancel`：手动登录流程。

项目文件夹不包含 Codex 登录凭据。登录状态由 Codex 自己管理，复制项目文件夹不会复制账号。

本机设置和数据位于：

- 注册表：`HKCU\Software\CodexQuota`
- 背景图：`%LocalAppData%\CodexQuota\background.png`
- 本地额度采样：`%LocalAppData%\CodexQuota\quota-history.jsonl`

这些内容不会随项目文件夹迁移。当前目录已做明显密钥和凭据文件扫描，未发现 `.env`、证书、私钥或硬编码 API Key。

## 5. 主要代码位置

- `src\CodexQuota\Program.cs`：依赖装配和程序入口。
- `src\CodexQuota\UI\TrayApplicationContext.cs`：托盘菜单、刷新、登录、主题、图表和窗口显示流程。
- `src\CodexQuota\UI\DetailsForm.cs`：额度卡片布局、自定义背景和动态内容。
- `src\CodexQuota\UI\QuotaWindowSummaryControl.cs`：Plus 周额度摘要卡片。
- `src\CodexQuota\UI\BackgroundSettingsForm.cs`：背景图和蒙层设置。
- `src\CodexQuota\UI\HistoryChartControl.cs`：Token/额度曲线绘制。
- `src\CodexQuota\Codex\CodexAppServerClient.cs`：app-server JSON 行协议和账号接口。
- `src\CodexQuota\Domain\QuotaParser.cs`：Plus/Pro 主次额度窗口解析及稀疏通知合并。
- `src\CodexQuota\Codex\CodexCommandResolver.cs`：查找 CLI 或官方插件内的 Codex 可执行文件。
- `src\CodexQuota\Refresh\RefreshCoordinator.cs`：两次重试策略。
- `src\CodexQuota\SystemIntegration\AppSettingsService.cs`：右键菜单设置持久化。
- `src\CodexQuota\SystemIntegration\QuotaHistoryWindowSelector.cs`：按窗口时长解析 5 小时/周额度的有效曲线选择和菜单可用状态。
- `src\CodexQuota\SystemIntegration\QuotaHistoryService.cs`：本地额度曲线采样。

## 6. 卡片外观实现说明

当前卡片外观继续沿用已确认的旧版实现：

1. `DetailsCardBackground` 绘制自定义背景图与主题蒙层。
2. `RoundedStatCard` 使用半透明填充绘制两个统计卡片。
3. `DetailsCardChrome` 优先启用系统原生圆角；调用失败时由 `DetailsForm` 设置圆角 Region。
4. 当前版本没有卡片材质切换、玻璃强度窗口、屏幕采样或图表玻璃绘制。

## 7. 构建与测试

需要 .NET 8 SDK。

运行全部测试：

```powershell
dotnet test .\CodexQuota.sln -c Release -p:NuGetAudit=false
```

截至本次修改共有 154 项测试，全部通过。推荐的简化验证入口：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify.ps1
```

生成便携版：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

注意：`publish.ps1` 会清空 `dist` 后只生成便携版。当前 `dist` 中是 .NET 8 依赖版，在明确要求改为便携版前不要运行该脚本。若以后要重新生成依赖版，运行：

```powershell
dotnet publish .\src\CodexQuota\CodexQuota.csproj `
  -c Release -r win-x64 --self-contained false `
  -p:Version=1.1.0 `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=false `
  -p:EnableCompressionInSingleFile=false `
  -p:NuGetAudit=false `
  -o .\dist-net8
```

发布时同步更新版本参数和文件名，例如将 `dist-net8\CodexQuota.exe` 命名为 `dist\CodexQuota-net8-x64-v1.1.exe`。不要在正在运行程序时覆盖对应 EXE。

依赖版运行环境安装命令：

```powershell
winget install Microsoft.DotNet.DesktopRuntime.8
```

## 8. 已知限制

- 预计到期是充值日期加一个自然月的本地估算，不是 OpenAI 返回的真实订阅到期时间。
- `account/usage/read` 返回什么粒度就只能展示什么粒度；目前没有可靠的官方逐小时 Token 消耗桶。
- 当前版本没有玻璃材质或背景模糊功能。
- 框架依赖版必须安装 x64 .NET 8 Windows Desktop Runtime。
- 额度范围累计值以范围内第一条本地采样为基线。5 小时和周额度历史按窗口时长隔离，旧版未记录窗口时长的采样按周额度兼容。v1.0 在 Plus 下只采样 5 小时主窗口，周额度曲线从运行 v1.1 后逐步积累。历史数据没有额度周期 ID，采样值下降会按额度重置处理。若两次采样之间发生重置，且新窗口使用率已经追平或超过上次采样值，仅凭现有百分比序列无法识别这次重置。

## 9. 迁移到另一台电脑

1. 克隆 `https://github.com/J-X-lab/codex-quota-tray.git`，或复制本地项目文件夹。
2. 从 GitHub 克隆后，按第 7 节构建程序。已有本地发布版时可直接使用。
3. 当前 `dist` 版本需先安装 Desktop Runtime。
4. 确保已安装并登录 Codex CLI，或安装官方 Codex VS Code/Cursor 插件。
5. 如果仍未登录，使用托盘右键菜单“账号登录…”。
6. 第一次运行只启动一个 EXE；不要同时启动便携版和依赖版。
7. 右键选择“背景图设置…”可更换图片并调整主题蒙层。

交给新 Codex 时，可直接说：

> 请先完整阅读根目录 AGENTS.md、HANDOFF.md 和 README.md，再检查当前代码与测试。保持现有用户决定和单实例约束，在此基础上继续优化。

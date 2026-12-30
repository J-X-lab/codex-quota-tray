# Codex Quota Tray 交接说明

更新日期：2026-12-30

## 1. 项目概览

这是一个 .NET 8 WinForms 托盘程序，在 Windows 任务栏右侧显示当前服务的剩余额度百分比。通过 Codex `app-server` 读取 Codex 额度和使用历史，或通过 `agy usage --json` 查询 Antigravity 的 Gemini 编程额度。正常刷新不发起模型对话。

当前项目面向 `win-x64`。本地 `dist` 目录不纳入 Git，当前发布版本为：

- `dist\CodexQuota-net8-x64-v1.1.exe`：v1.1 框架依赖版，需要安装 .NET 8 Windows Desktop Runtime。

v1.1 已包含 Plus 的 5 小时和周额度曲线切换、双窗口独立采样以及 Pro 的单周额度适配。历史构建保存在本地 `artifacts` 目录。后续未经用户明确要求发布，不要覆盖当前版本。

当前预览版为 **v2.0 Preview 20**，修复了额度短暂归零导致的重复重置线和区间用量虚高。预览与正式程序共享单实例、注册表、背景、登录态和历史文件。预览程序不修改 Windows 启动项。通过托盘菜单“外观 → 原版面板”可恢复原有封面和额度样式，“外观 → 经典布局”可恢复旧版布局。使用方式与快捷键见 README。

## 2. 当前功能

- 右键菜单“外观”中的 `PanelTheme` 与 `ThemeMode` 独立，默认 `Original`，沿用原背景和额度样式。其余三种主题使用 400 × 684 的设计尺寸，随显示器缩放并适配工作区。共用现有图表数据、时间范围、锁点和本机日期/模型筛选。刻度表盘和柱状图共用同一索引。
- 雾岭和潮汐由 `PanelLandscape` 及对应子类绘制。当前源码用 `LandscapeLight` 将 `DashboardState.Now` 换算成北京时间，逐分钟更新天空、日月和水面倒影。轨迹采用固定时段，太阳约 06:00–18:00，月亮跨午夜。雾岭标题和读数按所在位置的天色选择字色，界面深浅色仍由用户控制。
- `ScenePaused` 只暂停雾、鸟、浪和灯塔等连续动效。隐藏面板后停表，重新打开时由 `UpdatePanel` 提供当前时间。山体轮廓、松林、海岸线和纹理复用，切换主题、明暗、缩放或销毁窗口时释放场景资源。

- 默认和经典布局都只在托盘右键菜单“额度来源”中切换 Codex 和 Gemini。主界面标题只显示当前服务，不提供切换按钮。设置项 `QuotaProvider` 缺省为 Codex。只有当前服务定时查询，切换时取消上一轮等待、清除主卡和账号状态。
- Gemini 用 Antigravity CLI 1.5.22 及以上版本的 `usage --json` 读取 Gemini 模型组。主额度优先显示 5 小时，只有周额度时直接显示周额度。不要通过额度窗口推断付费套餐。
- Gemini 面板包含额度概览和本机分析，分别对应 Ctrl+1 和 Ctrl+2。隐藏 Codex 登录与账号统计。经典布局可看额度曲线和本机日用量。图表的开关、窗口和范围分别保存，Gemini 使用带 `Gemini` 前缀的键。
- Codex 默认面板分为额度概览、账号统计、本机分析。支持固定、深浅主题、悬停/锁定读数、键盘切页和逐点查看、模型筛选和辅助功能按钮。开启动画时，概览与两个分析页在默认布局下固定标签和底栏位置。
- 重置券数量取服务端 `availableCount`，有效明细用于计算最早到期时间。同一账号在券数未变且暂缺明细时保留上次确认的未过期时间。有新明细时以新明细为准，切换账号、券数变化或到期后不沿用旧时间。没有真实积分或券时隐藏对应行。只读展示，不消费券。
- 额度概览左侧显示可用比例，右侧分三行显示额度名称、倒计时和重置时间。主卡不显示已用比例或用量进度比较，历史曲线仍可查看已用比例。
- 默认布局的“外观 → 额度样式”用 `QuotaStyle` 保存动效圆环（默认）、原版圆环或水位数字。面板和背景图预览共用 `QuotaGauge`。动效圆环的流光逆时针移动，原版圆环静止。概览可见且允许动画时，1% 至 99% 的水位数字持续波动。波纹与额度升降独立计时，读数稳定时复用字形与纹理，只刷新水面附近。背景设置预览静态显示。经典布局保留原有显示方式。
- 维护账号、连接代际：断线重建时拒绝旧回调，切换账号清空旧视图，核对账号标识后采样。官方桌面组件可能在初始化后发出一次 `account/updated`；当前会丢弃失效结果并立即重新同步一次，不占用普通重试预算。

- 托盘图标显示剩余额度整数；绿色、橙色、红色随额度变化；三位数 `100` 会自适应字号，确保三个数字完整显示。
- 自动按 app-server 返回的额度窗口适配套餐：Plus 以 5 小时额度作为托盘和主卡数据，并在下方显示周额度摘要；Pro 只有周额度时保持原单窗口紧凑布局，不预留空白。
- 默认每分钟刷新，可设置为 30 秒、1 分钟、5 分钟或 10 分钟。
- 自动刷新失败后等待 2 秒、5 秒重试两次；仍失败则等下一周期，不显示失败提示。
- 手动刷新会显示正在刷新、成功或失败状态，刷新图标会旋转。
- 单实例运行；重复启动只唤起已有实例。
- 详情卡弹出时使用 160ms 淡入和 8px 上移动画；隐藏仍立即完成。
- 支持白天、夜间和跟随系统主题。
- 默认面板右上角的日夜开关沿用原主题设置。鼠标悬停或键盘聚焦时在后台准备另一张默认封面，切换时用两张缓存画面做 520 毫秒的圆形过渡。开关静止时不触发动画重绘，隐藏面板时释放备用封面。禁用动画或启用高对比度时直接切换。只有键盘聚焦时显示焦点框。
- 新版顶部封面使用 `src\CodexQuota\Assets\` 下的嵌入资源。白天为 `Sunrise-Mountains.png`（晨光山景，深色文字），夜间为 `Sunset-Mountains.png`（落日山景，浅色文字）。面板与设置预览响应主题变化，位置与暗度共用。自选图沿用深色蒙层，缺失或损坏时回退到已选内置场景，不把内置图写入用户目录。经典布局没有自选图时保留纯色背景。
- Preview 15 用 `CoverScene` 记录静态封面、动态山景或“动态海景 · 鲸与灯塔”。缺少新设置时沿用旧 `DynamicCover` 开关。旧版默认优先显示已有图片。新版用 `UseCustomCover` 记录是否启用图片副本，切换内置场景保留副本。动态场景共用 `ShowTextShadow`，缺省开启。两种动态场景按北京时间更新日照，深浅主题共用同一帧。额度概览和设置预览由 `ValleyScene.Shade` 按每行文字的实际宽度绘制径向渐变，重叠处有暗度上限。渐变与文字一起缓存，不随海景动画逐帧重算。
- 山景由 `ValleyScene` 合成。海景由 `PaperTideScene` 以 GDI+ 绘制，按分钟和单、双窗口尺寸缓存纸层。额度概览在缓存的文字和图表下方合成海景，沿用面板动画计时器。切走页面、禁用动画或打开背景设置时使用静帧，面板隐藏后停表并释放纸层。
- 新版顶部封面在“外观 → 背景图设置…”中统一选择静态山景、动态山景、动态海景、自选图片和文字阴影。可拖动、方向键微调、滚轮或滑块缩放（100–300%）、恢复居中。设置预览和实际面板共用裁剪计算。经典版保留全卡背景。自选图共用，封面暗度 `DashboardCoverDarkness` 首次沿用旧 `BackgroundOverlayPercent`，修改后独立保存。
- 新版 Token 柱悬停时高亮该列并在标题栏显示日期或时间段和简写值，单击锁定显示精确整数；额度读数放在横轴。切换时间范围或账号会清除相应锁点，刷新时尽量保留原时间。
- Windows 支持时使用原生 DWM 圆角，不支持时使用 WinForms Region 回退。
- 支持 Codex `account/usage/read` Token 日用量曲线；缺失日期补零。
- 支持每次本地采样的额度使用曲线，范围包括今日、1/6/24 小时、7/30 天。原有 `Today9To20` 设置自动按“今日”读取。
- 额度概览与本机分析的“今日”共用北京时间（UTC+8）00:00 至今的范围。本机今日按整点分组，7/30 天按北京时间自然日分组。账号日用量只有服务端日期，沿用原日期。
- 本机分析的 7/30 天视图锁定某日后，顶部数字、Token 明细和模型列表按该日联动。复用 `ModelUsage.ByBucket` 计算当日排序和占比，保留完整期间的柱状图，悬停仅预览读数。刷新按北京时间的日期保持选择，切换到没有所选模型记录的日期时清除模型筛选。
- Plus 同时保存 5 小时和周额度样本，可在图表顶部切换（经典布局：托盘右键“概览图表 → 额度窗口”）；选择会持久化。Pro 只有周额度时隐藏该子菜单并固定显示周曲线，且不会覆盖用户原有的 Plus 偏好。
- 曲线窗口只影响历史查询和图表标题；托盘图标、主卡大数字和主进度条始终继续跟随 app-server 的主窗口。
- 额度使用曲线右上角显示所选范围内的累计使用百分比。额度重置时按“重置前增量 + 新窗口已使用”继续累计。绘制时将挤在一起的重置标记合并为浅灰虚线，同一周期内的小幅下修也会断开绿线。悬停读数、重置次数和累计用量不受绘制简化影响。
- `QuotaHistoryTrends` 在累计和绘图前过滤短暂的异常零值，原始采样文件保持不变。重置时间相同或均缺失时，只过滤前后 3 分钟内读数相同且外侧另有相同读数的单个零值。若零值临时推迟了重置时间，要求首次零值距前一条采样不超过 3 分钟，并在首次零值后 3 分钟内回到原来仍有效的重置时间，前后非零读数相差不超过 2 个百分点。连续零值仅在每次重置时间都继续推迟时才适用。保留已确认的新周期和末尾尚未恢复的零值。左边界之前的读数只作判断依据，不参与累计。
- 面板不再重复托盘设置菜单；两种布局均可用刷新按钮、F5 或 Ctrl+R 手动刷新。
- 支持通过 Codex app-server 启动 ChatGPT 登录；运行组件按 PATH CLI、注册的 Windows Codex 桌面版、官方编辑器插件的顺序查找。
- 正式版首次运行默认开启开机启动，可从右键菜单关闭；预览版跳过注册及设置入口。
- 托盘“设置”中有两个手动更新入口。“检查更新…”匿名查询打包时指定的公开 GitHub Releases；“从 GitHub 源码更新…”使用本机 Git 权限克隆默认分支并在独立目录编译。更新只作用于当前单文件 EXE。私有源码可搭配公开发布包仓库，详见 README。
- 检查发布版本和下载附件分别对临时网络故障最多重试两次，间隔为 1 秒和 2 秒。只有官方公开附件地址与仓库、版本标签及文件名完全匹配时才使用直链，否则仍按资产 ID 请求 GitHub API。下载重试时清空本次临时文件并重新计算摘要，校验通过后才移交更新程序。取消、限流、权限错误和校验失败均不触发自动重试。源码更新流程独立。

## 3. 关键用户决定

- 不使用 Superpowers；后续开发也不要启用或生成 Superpowers 流程文件。
- Codex 只显示主额度，不显示 Spark。Gemini 不混入 Antigravity 的第三方模型额度。
- 自动刷新失败必须静默，不能弹窗或托盘提醒。
- 手动刷新必须明确显示成功或失败。
- 两种布局均已移除预计到期和充值日期设置；不读写旧日期，不影响重置券的真实到期时间。
- Token 图表默认不显示“今日消耗”汇总值。
- Token 历史缺失日期必须补零，不能直接跨日连线。
- UI 自测保持简化；不要为了测试启动多个托盘实例。
- 更新正在运行的 EXE 前，通过托盘“退出”优雅关闭，不要强制结束进程。

## 4. 数据来源和隐私

Codex app-server 方法：

- `account/rateLimits/read`：Codex 主额度窗口及可选的次额度窗口；不读取 Spark。
- `account/usage/read`：Token 日统计、峰值、累计和连续天数。后台默认 30 分钟一次，失败后 5 分钟再试，手动刷新同时请求。 单独核对账号失败时不标记日用量过期。核对中收到的日用量刷新请求会在核对结束后执行。日统计同步失败时，底栏提示沿用上次数据。
- `account/read`：生成稳定的本地账号标识，用于隔离额度采样历史。
- `account/login/start` / `account/login/cancel`：手动登录流程。

项目文件夹不包含 Codex 登录凭据。登录状态由 Codex 自己管理，复制项目文件夹不会复制账号。

Gemini 的扩展数据来源如下。

- `Analytics/AntigravityTranscript.cs` 在本机 agy 的 `brain/<id>/.system_generated/logs` 下优先选 `transcript.jsonl`，其次选 `transcript_full.jsonl`。按会话、步骤和时间的摘要去重，只统计含用量的已完成模型响应和上下文压缩。新输入、缓存读写与输出各计一次。缓存或推理明细缺失时保留缺失状态。跨设备日统计不可用，不向 Codex 查询或推算。
- `UI/TrayGeminiUsage.cs` 和本机分析页共用一个串行、增量、有扫描上限的本机读取器。概览按北京时间取到今天的 7/30/90 天。本机分析按天筛选与 Codex 复用同一套联动逻辑。本机页面的刷新不触发额度请求。收起面板、切页、切换服务或关闭对应图表时取消相关读取。
- `UI/TrayGeminiCredits.cs` 控制可选的只读 `agy -p /credits --output-format json`。默认关，只有默认布局的 Gemini 概览可见且有额度时才发起查询，独立于额度轮询，结果缓存 15 分钟。区分真实零余额、未提供和查询失败。不要切换 `useG1Credits` 或执行充值。
- `AntigravityStatusLine` 通过可选的 `--agy-statusline` 参数接收最多 64 KiB 的标准输入，直接退出，不启动第二个托盘。托盘仅在用户选择时复制配置，不改写 agy 设置。注册表 `GeminiStatusLine` 只保留账号摘要、套餐、窗口、上下文比例和时间。与最近 15 分钟的状态栏有效窗口逐个核对重置时间和剩余比例后，才按账号摘要持久化采样。未匹配时只在内存中采样，切换服务、退出或重新登录时清空。

本机设置和数据位于：

- 注册表：`HKCU\Software\CodexQuota`
- 自选背景图副本：`%LocalAppData%\CodexQuota\background.png`
- Codex 额度采样：`%LocalAppData%\CodexQuota\quota-history.jsonl`
- 已识别账号的 Gemini 额度采样：`%LocalAppData%\CodexQuota\gemini-quota-history.jsonl`

这些内容不会随项目文件夹迁移。不要上传会话文件、注册表、真实账号截图或本机历史。

本机分析只在打开该页后读取本地 `CODEX_HOME\sessions` 或 `%USERPROFILE%\.codex\sessions` 的 rollout。解析顶层 `token_usage_record` 的响应增量，缓存去重摘要、时间、模型、计数；不持久化本机分析缓存。旧式 `token_count` 不能直接累计。受限扫描最多 2,048 份文件、75,000 条响应、96 MiB/文件、384 MiB/轮，达到上限或发现不完整记录会提示。页面可见时约每分钟更新；切走或收起会取消读取。

## 5. 主要代码位置

- `src\CodexQuota\Program.cs`：依赖装配和程序入口。
- `src\CodexQuota\Antigravity\` 负责运行官方用量命令、解析 `command.data.groups[].buckets[]` 和归类错误。`UI\TrayProviders.cs` 负责切换服务、调度和刷新反馈。不要记录 CLI 原始输出、账号验证链接或登录凭据。
- `src\CodexQuota\UI\Tray*.cs`：托盘外壳，异步刷新、账号代际、登录、采样、主题和窗口显示流程。
- `src\CodexQuota\UI\Dashboard\`：面板状态、布局与命中区、分层绘制、动画和无障碍；页面只在打开详情时创建。
- `src\CodexQuota\Analytics\`：本机受限增量读取、分桶、去重和模型明细。
- `src\CodexQuota\UI\DetailsForm.cs`：额度卡片布局、自定义背景和动态内容。
- `src\CodexQuota\UI\QuotaWindowSummaryControl.cs`：Plus 周额度摘要卡片。
- `src\CodexQuota\UI\BackgroundSettingsForm.cs` / `BackgroundScenePicker.cs` / `BackgroundPreviewPanel.cs` 负责场景切换、阴影、预览、位置、暗度和经典背景设置。确认保存时，`AppSettingsService.SaveCover` 先保存场景偏好，再调用 `SaveBackground`，后者失败时回滚偏好。新版按原图焦点和缩放保存 `DashboardCoverPlacement`，旧配置默认居中。拖动只改草稿，单独调位置不重写图片；更换图片或恢复默认时从居中开始。新版“恢复默认”和经典版“清除图片”都在保存后才删除共享的自选图副本。
- `src\CodexQuota\UI\Dashboard\CoverCrop.cs` / `DashboardCover.cs`：按卡片尺寸、预览可见区与图片焦点换算，缩放以光标为锚点，卡片内容不跟随图片移动。
- `src\CodexQuota\UI\HistoryChartControl.cs`：Token/额度曲线绘制。
- `src\CodexQuota\Codex\CodexAppServerClient.cs`：app-server JSON 行协议和账号接口。
- `src\CodexQuota\Domain\QuotaParser.cs`：Plus/Pro 主次额度窗口解析及稀疏通知合并。
- `src\CodexQuota\Codex\CodexCommandResolver.cs`：查找 CLI 或官方插件内的 Codex 可执行文件。
- `src\CodexQuota\Refresh\RefreshCoordinator.cs`：两次重试策略。
- `src\CodexQuota\SystemIntegration\AppSettingsService.cs`：右键菜单设置持久化。
- `src\CodexQuota\UI\GitHubUpdateForm.cs` 和 `SystemIntegration\GitHubUpdate.cs`、`GitHubReleases.cs`、`UpdateInstaller.cs`：确认更新、隔离打包或下载校验、备份及重启。备份进程以专用参数启动，只执行替换逻辑，不创建托盘。它与原程序握手后等待“退出”完成，再替换并启动新版本。
- `src\CodexQuota\SystemIntegration\QuotaHistoryWindowSelector.cs`：按窗口时长解析 5 小时/周额度的有效曲线选择和菜单可用状态。
- `src\CodexQuota\SystemIntegration\QuotaHistoryService.cs`：本地额度曲线采样。

## 6. 卡片外观实现说明

新版使用 .NET 8 WinForms、PerMonitorV2 和缓存位图，静态内容与光标/刷新动效分层。图表查询在后台计算，完整样本先累计，再按显示预算提取至多 640 点；锁点会优先保留选中的原始时间。悬停不重建整张底图，窗口隐藏时停止面板计时器。原生圆角与 Region 回退只选一种，不需要 WebView 或额外 UI 运行时。

经典布局继续沿用已确认的旧版实现：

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

当前源码已通过 Release 全量 619 项测试。额度曲线覆盖今日和 6 小时的重置虚线、短暂归零后的区间用量与范围边界。面板主题覆盖菜单、偏好保存、固定窗口尺寸、刻度表盘联动和 80%、100%、125%、150%、200% 缩放。雾岭和潮汐覆盖北京时间换算、跨午夜轨迹、暂停与重开、深浅色独立和海面倒影。Gemini 周额度、双窗口、服务切换、会话用量、积分和状态栏使用模拟数据验证，真实付费账号尚未验证。更新测试使用模拟 Git、HTTP 返回和隔离文件。托盘使用内存替身，涉及焦点的 WinForms 测试在 Desktop 集合内串行执行，不要在同一桌面并行跑多份测试进程。单实例用例需要正常的 Windows 命名管道权限。

```powershell
# 生成 v2.0 预览单文件，已有同名预览时拒绝覆盖
powershell -ExecutionPolicy Bypass -File .\scripts\preview.ps1

# 带可移植符号的覆盖率（使用独立输出）
dotnet test .\CodexQuota.sln -c Release -p:NuGetAudit=false -p:DebugType=portable -p:SelfContained=true -p:PublishSingleFile=false -p:RuntimeIdentifier=win-x64 --collect:"XPlat Code Coverage" --artifacts-path artifacts/coverage-v2 --results-directory artifacts/reports-v2 -m:1 -nr:false -warnaserror
```

可选检查：为当前测试进程设置 `QUOTA_TEST_PREVIEWS` 到项目 `artifacts\v2-previews-5` 后，执行筛选 `FullyQualifiedName~DashboardRenderTests|FullyQualifiedName~DashboardCoverTests|FullyQualifiedName~BackgroundSettingsFormTests|FullyQualifiedName~CoverEditorTests` 可生成模拟数据 PNG。将 `CODEX_QUOTA_HISTORY_BENCHMARK` 设为 `1` 并筛选 `FullyQualifiedName~QuotaHistoryPerformanceTests` 可运行 86,400 条合成记录测试；配合 `--logger "console;verbosity=detailed"` 查看计时。计时不作为断言。

`scripts\verify.ps1` 是自包含验证版入口，会重建 `artifacts\verify`。正式便携版脚本 `scripts\publish.ps1` **会清空 dist**，没有明确发布要求不得运行。源码已进入 v2，不要通过覆盖版本号伪造 v1.1。正式发布时按当次要求选择框架依赖版或便携版，先确认用户已通过托盘菜单优雅退出。

依赖版运行环境安装命令：

```powershell
winget install Microsoft.DotNet.DesktopRuntime.8
```

## 8. 已知限制

- `account/usage/read` 返回什么粒度就只能展示什么粒度；目前没有可靠的官方逐小时 Token 消耗桶。
- 当前版本没有玻璃材质或背景模糊功能。
- 框架依赖版必须安装 x64 .NET 8 Windows Desktop Runtime。
- 额度范围累计值以范围内第一条本地采样为基线。5 小时和周额度历史按窗口时长隔离，旧版未记录窗口时长的采样按周额度兼容。v1.0 在 Plus 下只采样 5 小时主窗口，周额度曲线从运行 v1.1 后逐步积累。v2 在新样本中附带窗口重置时间；同一未过期周期内 1–2 个百分点的向下修正不当作重置。旧记录或长时间停机导致的信息缺口无法还原，区间值不是官方计费明细。

## 9. 迁移到另一台电脑

1. 克隆 `https://github.com/J-X-lab/codex-quota-tray.git`，或复制本地项目文件夹。
2. 从 GitHub 克隆后，按第 7 节构建程序。已有本地发布版时可直接使用。
3. 当前 `dist` 版本需先安装 Desktop Runtime。
4. 使用 Codex 时，确保已安装并登录 Codex CLI、Windows Codex 桌面版或官方 Codex VS Code/Cursor 插件。也可使用托盘右键菜单“账号登录…”。
5. 使用 Gemini 时，安装 Antigravity CLI，运行 `agy` 登录并通过 `agy usage` 确认账号状态，右键托盘选择“额度来源 → Gemini”。
6. 第一次运行只启动一个 EXE；不要同时启动便携版和依赖版。
7. 右键托盘图标选择“外观 → 背景图设置…”可更换图片、在预览上拖动和缩放封面，或调节暗度和经典蒙层。

交给新 Codex 时，可直接说：

> 请先完整阅读根目录 AGENTS.md、HANDOFF.md 和 README.md，再检查当前代码与测试。保持现有用户决定和单实例约束，在此基础上继续优化。

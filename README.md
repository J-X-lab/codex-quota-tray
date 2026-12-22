# Codex Quota Tray

一个轻量的 Windows 托盘工具，实时显示 Codex 主额度的剩余百分比。

在另一台电脑继续开发时，请先阅读 `AGENTS.md` 和 `HANDOFF.md`。

## 功能

- 托盘图标直接显示剩余额度，例如 `96`。
- 剩余大于 20% 时为绿色，6%–20% 为橙色，0%–5% 为红色。
- 每分钟自动刷新；失败时分别等待 2 秒、5 秒重试两次，再等到下一分钟。
- 自动刷新失败不会弹窗或显示错误，并保留上次成功的数据。
- 手动刷新会在详情卡中显示“正在刷新…”，随后显示成功或失败结果 3 秒。
- 首次运行默认启用开机自动启动，可从右键菜单关闭。
- 只显示 Codex 主额度，不显示 Spark 或其他额度桶。
- Plus 用户同时适配 5 小时和周额度：托盘及主卡跟随 5 小时额度，下方显示周额度摘要；Pro 用户只有周额度时保持单窗口布局。
- Plus 用户可从右键菜单在 5 小时和周额度两条使用曲线之间切换，选择会持久化；Pro 用户固定显示周额度曲线。曲线选择不会改变托盘图标或主卡额度。
- 单实例运行；再次启动会唤起现有程序的详情卡。
- 详情卡弹出时使用短暂淡入和轻微上移动画，隐藏仍立即完成。
- 可在右键菜单设置最近一次充值日期，并在详情卡显示一个自然月后的预计到期日期。
- 支持自定义卡片背景图，并可调节白天主题的白色蒙层或夜间主题的黑色蒙层。
- Windows 支持时使用原生圆角；不可用时自动使用 WinForms 圆角区域回退。
- “额度使用”曲线右上角显示当前所选时间范围内的累计使用百分比；范围内额度重置时继续累计。

## 前置条件

需要在 Windows 上安装并登录 Codex CLI，或者安装带有 Codex 运行组件的官方 VS Code/Cursor 插件。v1.1 框架依赖版需要 x64 .NET 8 Windows Desktop Runtime。

额度读取通过本机 `codex app-server` 的 `account/rateLimits/read` 完成，不会发起模型对话，因此不会消耗模型 token。应用不读取或保存 Codex 登录凭据。

## 使用

已有 v1.1 框架依赖版时，直接运行 `CodexQuota-net8-x64-v1.1.exe`。从 GitHub 克隆的仓库只包含源码、文档、测试和脚本，请先按下方[开发与发布](#开发与发布)的说明构建。

- 左键托盘图标：显示或隐藏额度详情。
- 右键 → `立即刷新`：手动读取最新额度。
- 右键 → `设置充值日期…`：选择、保存或清除最近一次充值日期。
- 右键 → `背景图设置…`：设置背景图和主题蒙层浓度。
- 右键 → `额度使用曲线` → `额度窗口`：同时有两个额度窗口时，可切换 5 小时或周额度曲线。
- 右键 → `开机自动启动`：切换随 Windows 启动。
- 右键 → `退出`：关闭程序及其专用 app-server 子进程。

Windows 可能会把新托盘图标收进任务栏右侧的隐藏图标区域，可在系统设置中将它固定显示。

充值日期以 `yyyy-MM-dd` 格式保存在当前用户的
`HKCU\Software\CodexQuota\RechargeDate`，不会上传。详情卡按充值日期加一个自然月显示
`预计到期`；未设置或清除后不显示该行。由于 Codex app-server 不提供真实订阅到期时间，
该日期仅为本地估算，请以实际账单平台为准。

## 开发与发布

需要 .NET 8 SDK：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\verify.ps1
```

这是推荐的日常自测入口：它会运行 Release 全量测试，并把单文件验证版本生成到
`artifacts\verify\CodexQuota.exe`。该流程不会启动托盘程序，也不会改动正在使用的
`dist`，因此不会留下测试图标。

如需 v1.1 框架依赖版，可在项目根目录执行以下命令。生成的程序位于 `dist-net8\CodexQuota.exe`。

```powershell
dotnet publish .\src\CodexQuota\CodexQuota.csproj -c Release -r win-x64 --self-contained false -p:Version=1.1.0 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:EnableCompressionInSingleFile=false -o .\dist-net8
```

需要生成自包含便携版时运行：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

发布脚本会清空并重建 `dist`，生成 `dist\CodexQuota.exe`。当前发布版本是
`dist\CodexQuota-net8-x64-v1.1.exe`。请先备份该目录中需要保留的文件，并通过托盘菜单退出正在运行的程序。

# 开发与验证

## 工具链

| 工具 | 当前口径 |
| --- | --- |
| Godot | Windows Godot 4.6.3 .NET。引擎报告 `4.6.3.stable.mono.official.7d41c59c4`，项目使用 `Godot.NET.Sdk/4.6.3`。 |
| .NET | 游戏和测试均面向 `net8.0`。交接机器安装了 SDK 8.0.401 和 10.0.300，本次 `dotnet` 命令选用 10.0.300。仓库没有 `global.json` 固定 SDK。 |
| 编辑器 | Godot 项目管理器打开根目录的 `project.godot`，按 F5 启动。用 Rider 编辑 C# 时打开 `StockPrototype.sln`。 |
| Git | 本地版本控制。分支及工作区以运行时查询为准，阶段基准见 [项目状态](PROJECT_STATUS.md)。 |

## 构建与启动

在项目根目录执行。修改第一行以匹配本机 Godot .NET 安装位置。

```powershell
$stockGodot = 'D:\godot\Godot_v4.6.3-stable_mono_win64\Godot_v4.6.3-stable_mono_win64_console.exe'
$stockGodotPackages = Join-Path (Split-Path -Parent $stockGodot) 'GodotSharp\Tools\nupkgs'
dotnet build .\StockPrototype.sln -m:1 --disable-build-servers --source $stockGodotPackages -p:NuGetAudit=false
& $stockGodot --path .
```

这里显式使用引擎随附的 NuGet 包复现本机离线构建。常规已配置的 NuGet 环境可直接运行 `dotnet build .\StockPrototype.sln`。修改游戏、人类、人生配置或词表后，Godot 开发运行会在下次进程启动时重新加载。独立测试和模拟读取内嵌配置，导出回退使用缺失文件对应的内嵌副本。验证内嵌数据前先重新构建。

## 验证入口

先构建解决方案。下列场景命令把日志写到 `.godot/`。自然结算运行至死亡，默认最长 270 秒正式交易，另有 3 秒倒计时。两种模式分别覆盖直接重开、返回主界面并创建新挑战。

```powershell
& $stockGodot --headless --path . --log-file .godot/startup.log --quit-after 15
dotnet run --no-build --project .\Source\Tests\StockPrototype.Tests.csproj
dotnet run --no-build --project .\Source\Tests\StockPrototype.Tests.csproj -- --life-stats
dotnet run --no-build --project .\Source\Tests\StockPrototype.Tests.csproj -- --life-trace 149
& $stockGodot --headless --path . --log-file .godot/flow-smoke.log --max-fps 60 --script res://Source/Tests/flow_smoke.gd
& $stockGodot --headless --path . --log-file .godot/chart-smoke.log --script res://Source/Tests/chart_smoke.gd
& $stockGodot --headless --path . --log-file .godot/pause-smoke.log --max-fps 60 --script res://Source/Tests/pause_smoke.gd
& $stockGodot --headless --path . --log-file .godot/natural-restart.log --max-fps 30 --script res://Source/Tests/godot_smoke.gd
& $stockGodot --headless --path . --log-file .godot/natural-home.log --max-fps 15 --script res://Source/Tests/godot_smoke.gd -- --home
```

| 入口 | 适合验证的改动 |
| --- | --- |
| [Program.cs](../Source/Tests/Program.cs) | 用假时钟和固定行情核对账户、逐笔出价、时钟边界、暂停和结算。独立检查候选种子复现、刷新约束和配置锁定。 |
| [LifeChecks.cs](../Source/Tests/LifeChecks.cs) | 核对年龄积分、寿命边界、价值锚点、事件权重与持续效果、确定性和两种终止估值。 |
| [LifeStatistics.cs](../Source/Tests/LifeStatistics.cs) | `--life-stats` 复现实验表格，`--life-trace` 输出指定种子的人类配置与完整人生历史 JSON。 |
| [flow_smoke.gd](../Source/Tests/flow_smoke.gd) | 用根视口事件检查主菜单、四张卡片的最小窗口布局、刷新和选择、放弃挑战、确认保护、准备和结算清理。最后点击退出按钮，核对 `FLOW_SMOKE PASS` 和应用退出日志。 |
| [chart_smoke.gd](../Source/Tests/chart_smoke.gd) | 采用固定报价验证主图横纵轴、未来留白和均价指示器，以及侧栏横轴从零随报价延伸、高亮裁剪和成交标记。 |
| [pause_smoke.gd](../Source/Tests/pause_smoke.gd) | 用根视口鼠标及键盘事件验证模态遮挡、ESC、焦点、冻结、提前结算和重开。 |
| [godot_smoke.gd](../Source/Tests/godot_smoke.gd) | 用控件信号走完实时时钟、自然结算和重开。参数 `--home` 从结算页返回首页再开局。 |

现有测试使用部分默认参数作为期望值。调整默认玩法和报价节奏时，同时检查断言是要保护原规则还是应更新为新需求。测试退出码和通过标记须一起核对。交互测试遇到脚本错误时，先修复加载或断言问题再判断业务结果。

### 桌面验收

涉及实际显示、鼠标或窗口变化时，在 Godot 的游戏窗口检查对应场景。

1. 从主菜单开始游戏，刷新并选择人类，检查高亮、确认按钮和交易准备页。点击开始交易后观察 3 秒倒计时和人类开盘初值。用鼠标买卖，确认按钮状态、均价、双图标记和账户变化一致。
2. 调整窗口尺寸，检查主图、侧栏、订单按钮和结算页。默认最小窗口为 900 × 640。确保主要操作可点击，刻度、成本和最新报价可读。
3. 在倒计时和盘中分别试暂停及继续，确认遮罩拦截背景点击，ESC 行为符合预期。主动结束后核对结算理由、已公开价格和权益。
4. 检查事件列表和图上的菱形标记，在死亡结算页核对原持仓、最后市价、零估值与现金。检查重新开始和返回主界面。记录实际窗口尺寸及输入方式。

## 排查顺序

- Godot 启动失败时先确认执行的是 .NET 版，项目已构建且 `--path` 指向根目录。在受限 Windows 环境中优先用可写的 `--log-file` 获得启动日志。
- 项目入口加载失败时核对 `project.godot`、场景 `ext_resource`、脚本 `res://` 路径，以及对应 `.uid` 是否随资源移动。测试项目还通过相对路径链接核心源码。
- 业务疑难先查调试日志中的阶段、种子、成交时间和报价索引。有确定的种子与时钟边界时优先在独立测试里复现。
- 配置或文案失败时查看启动页具体路径和字段。词表中 `%s`、`%d`、`%.2f` 等占位符需保留类型及顺序。GDScript 读取跨语言字典后，复杂表达式和数值结果可显式标注类型。
- 初次运行编辑器可能在工作区产生可追踪的 Godot UID，或重写项目设置。运行后检查实际差异，与当前任务的文件范围核对。

更多已验证的排查经验见 [经验记录](LESSONS_LEARNED.md)。

## Git 操作

使用 `git status --short --branch` 确认实际分支和已有改动，用 `git diff` 或 `git diff --cached` 核对本任务范围。提交授权来自当前用户任务，提交后检查最新提交和工作区。普通读取可用时，仍可能因 `.git/index.lock` 权限无法暂存或提交，此时按当前会话的审批机制申请明确的本地操作。

当前仓库存在 `main` 与 `codex` 分支。是否采用固定分支策略、何时合并和推送由用户确认。生成目录和本机工程配置按 [忽略规则](../.gitignore) 处理。根目录中其他开发者的工作区变化与本次任务分开核对。

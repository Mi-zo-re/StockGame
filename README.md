# 交易一刻

一个 Windows 上的 Godot 单标的模拟交易原型。每局从 ¥1,000.00、零持仓开始，倒计时 3 秒后开放 180 秒交易。默认每 0.5 秒更新一次报价，每笔买卖 1 份，最多持有 12 份。到时以最后报价结算现金和持仓市值。

## 启动和操作

1. 在 Godot **4.6.3 .NET** 项目管理器中导入 `D:\stock\project.godot`。项目面向 .NET 8，当前机器已安装所需引擎和 SDK。
2. 打开项目并按 **F5**。用 Rider 编辑 C# 时可打开 `StockPrototype.sln`。
3. 点击 **开始交易**。倒计时结束后，点击 **买入 1 份** 或 **卖出 1 份**。左图查看当前附近的走势与持仓成本，右上小图查看整局已公开行情。
4. 倒计时或交易中可点击左上角暂停按钮或按 **ESC**。在暂停菜单中选择 **继续游戏**（也可再按 **ESC**），或选择 **结束游戏**，直接进入本局结算。
5. 结算页显示结束原因、实际交易时长以及已经公开的行情和买卖标记。**账户明细** 展示现金收支和最终持仓，**成交记录** 展示每笔成交，悬停可查看交易前后的账户变化。点击 **重新开始** 进入新一局，或点击 **返回主界面**。

也可在 PowerShell 中启动。设定 `$godot` 为本机 Godot .NET 的控制台可执行文件路径。

```powershell
$godot = 'D:\godot\Godot_v4.6.3-stable_mono_win64\Godot_v4.6.3-stable_mono_win64_console.exe'
dotnet build .\StockPrototype.sln
& $godot --path .
```

本次离线构建使用了引擎随附的 NuGet 包。需要复现离线构建时可使用以下命令。

```powershell
$godotPackages = Join-Path (Split-Path -Parent $godot) 'GodotSharp\Tools\nupkgs'
dotnet build .\StockPrototype.sln -m:1 --disable-build-servers --source $godotPackages -p:NuGetAudit=false
```

## 目录和数据流

| 路径 | 职责 |
| --- | --- |
| `project.godot`、`StockPrototype.csproj`、`StockPrototype.sln` | 项目根目录中的 Godot 和 .NET 入口。 |
| `Config/game.json` | 交易规则、行情生成、图表和界面样式的集中配置。 |
| `Localization/zh-CN.json` | 默认简体中文词表，集中维护按钮、提示、图表和结算文案。 |
| `Source/Scenes/` | Godot 场景，`Main.tscn` 连接 C# 控制器与 GDScript 页面。 |
| `Source/Core/GameConfig.cs` | 定义并校验资金、价格精度、数量、持仓上限和时间参数。 |
| `Source/Core/GameSession.cs` | 管理 Ready、Countdown、Trading、Paused 和 Settlement，统一处理到时结算与主动结束。 |
| `Source/Core/Market.cs` | 按种子生成行情，按时间公开连续的已到达行情点。 |
| `Source/Core/TradingAccount.cs` | 执行交易校验，使用 `decimal` 计算金额和移动加权平均成本，生成不可变成交记录。 |
| `Source/Scripts/GameController.cs` | 将 Godot 的单调时钟接到 C# 核心。状态、行情、计时显示或成交变化时发出 `ViewChanged` 信号。 |
| `Source/Views/` | GDScript 开始、交易及结算页面，使用原生 Control 绘制价格曲线与成交标记。 |
| `Source/Tests/` | 独立 .NET 断言测试和 Godot 实时流程测试。 |
| `Art/` | 美术资源目录，可放置图片、图标、纹理和字体。 |

玩家输入经 GDScript 转发到 C#。每次交易先同步会话时间和应公开的报价，再检查状态、现金和仓位。自然结束时先应用最终价，提前结束按暂停时的最后公开报价估值。GDScript 使用 Godot 字典读取界面快照，只有图表坐标使用浮点数，货币展示由 C# 格式化。结算快照保存已公开行情和成交记录，新局会清空当前的市场和账户数据。

`GameSession` 接受可替换的时钟与行情生成函数。核心测试可用假时钟推进到任意时间，用预设行情精确计算预期结果。编辑器调试运行在输出面板记录本局随机种子、阶段切换、成交信息和订单拒绝情况。

## P0.4 暂停与提前结算

`GameSession` 在暂停时记录来源阶段和单调时钟的当前读数。恢复时把开盘时间基准顺延实际暂停的时长，倒计时、交易时钟和下一笔报价都沿用原来的余量。图表继续使用同一个会话时钟，暂停时保留横轴位置、纵轴绘制中心和持仓成本指示器。

`Source/Scenes/PauseMenu.tscn` 提供覆盖交易页的居中菜单，初始焦点设在 **继续游戏**。主场景只在交易页可见时处理 Input Map 的 `pause_game` 动作，消费 ESC 的按下及自动重复事件，控制器决定本次状态切换是否有效。背景订单按钮在暂停时禁用，交易核心也会拒绝直接提交的请求。

自然到时和主动结束共用结算快照。快照记录 `EndReason`、`ActualTradingDuration` 和 `ConfiguredTradingDuration`。提前结束后，结算图以实际交易时长为横轴终点，纵轴取已公开报价。倒计时中结束时，图表只绘制时间零点的初始价。

以下命令使用视口注入的鼠标和键盘输入，覆盖倒计时及盘中暂停、按键自动重复、鼠标遮罩、提前结算、重开和返回首页。

```powershell
& $godot --headless --path . --log-file .godot/pause-smoke.log --max-fps 60 --script res://Source/Tests/pause_smoke.gd
```

## P0.3 实时图观察窗口

入口仍为 `Source/Scenes/Main.tscn`。`TradingView` 用 Godot 容器将交易页下半部按约 70∶30 划为主图和侧栏。侧栏上方约 30% 的高度用于全局行情图，账户明细、买卖按钮和最近成交仍在下方。容器优先满足控件最小尺寸。结算页继续显示大尺寸的整局曲线、成交标记和完整成交清单。

- **横轴跟随**。设 `W` 为跨度、`S` 为初始比例、`F` 为跟随比例、`t` 为已过交易秒数。窗口左端为 `max(-W × S, t - W × F)`，右端为左端加 `W`。默认开盘窗口为 −6～24 秒，现价点从左侧 20% 自由移动，18 秒到达 80% 后开始跟随。跟随阶段保留过去 24 秒和未来 6 秒，时间轴使用绝对交易秒数。
- **纵轴死区**。开局以初始报价为逻辑中心。每笔正式公开的报价按原顺序进入展示模型。报价位于中心 ±5 元内时，中心保持原位，含两端边界。默认 `MinimumFollow` 只移动超出的幅度，`Recenter` 在突破时直接把报价作为新中心。纵轴按绘制中心 ±20 元取值，现价点及其横向参考线使用真实报价投影。
- **绘制与成本指示器**。时间和价格按实际可视范围线性投影，价格越高越靠上。折线按窗口边界裁剪，最近生效的报价延续到 NOW。开盘前和 NOW 右侧没有价格数据。空仓隐藏成本指示器；C# 以 `decimal` 比较真实均价和绘制窗口，边界值显示虚线，越界显示对应方向的箭头与实际均价。颜色取原有未实现盈亏的符号。
- **全局行情图**。横轴固定为本局起止时间，纵轴按已公开行情缩放。绿色 ▲ 表示买入，红色 ▼ 表示卖出。高亮是实时窗口和本局时间范围的交集，自由延伸阶段保持静止。控制器复用同一份公开行情快照，平滑打开时另传递纵轴绘制状态。结算后实时图冻结，结算页继续绘制完整行情与成交记录。

### JSON 配置

编辑 `Config/game.json` 后，重新运行游戏即可加载新值。开发运行优先读取项目文件，构建也会把游戏配置和本地化词表嵌入程序集，供未携带外部 JSON 的导出版本使用。计时字段以秒为单位，颜色用十六进制字符串填写。

| 区段 | 可调内容 |
| --- | --- |
| `game` | 初始资金、开盘价、最低价、报价精度、单笔份数、持仓上限、倒计时、单局交易时长和报价间隔。 |
| `game.market` | 趋势的千分比上下界、单段趋势的整秒范围、噪声的峰峰值，以及趋势和噪声使用的基准间隔。默认噪声峰峰值 `0.033`，即基准间隔内约 ±1.65%。 |
| `chart` | 观察窗口、跟随方式、刻度间隔和成本提示开关。 |
| `ui` | 配色、字体、字号、窗口最小尺寸、页面布局、遮罩和图表绘制样式。 |

界面文案请在 `Localization/zh-CN.json` 中修改。现有键名供界面查找文本，`%s`、`%d` 等参数占位符需保留原有类型和顺序。保存后重新运行游戏即可查看新文案。

常用图表字段位于 `chart` 区段。

| 参数 | 默认值 | 用途 |
| --- | --- | --- |
| `horizontal_visible_duration` | 30 秒 | 固定横轴跨度 |
| `horizontal_initial_position_ratio` / `horizontal_follow_position_ratio` | 0.20 / 0.80 | 现价点的初始位置和跟随阈值 |
| `vertical_visible_range` / `vertical_dead_zone_range` | 20 元 / 5 元 | 纵轴显示及死区的半跨度 |
| `vertical_follow_mode` | `MinimumFollow` | 突破时按最小距离移动，可配置为 `Recenter` |
| `enable_vertical_smoothing` / `vertical_smoothing_duration` | `false` / 0.15 秒 | 可选的绘制中心插值，报价跳出绘制范围时立即对齐逻辑中心 |
| `show_dead_zone_debug` | `false` | 显示跟随参考线、死区边界与当前视窗范围 |
| `trading_chart_time_grid_interval` / `trading_chart_price_grid_interval` | 5 秒 / 10 元 | 相邻主要刻度的间距 |
| `overview_chart_height_ratio` | 0.30 | 全局图的侧栏高度分配比例 |
| `show_position_cost_label` | `true` | 显示真实成本金额 |
| `show_position_return_rate` | `false` | 在成本标签附加持仓浮动收益率 |
| `show_overview_viewport_indicator` | `true` | 在全局图标出实时窗口 |

### P0.3 修改文件

| 路径 | 变更 |
| --- | --- |
| `Source/Scripts/ChartSettings.cs`、`Source/Scripts/GameController.cs` | 集中配置、复用已公开行情快照并传递绘制状态。 |
| `Source/Scripts/TradingPriceViewport.cs`、`Source/Scripts/TradingPriceViewport.cs.uid` | 纵轴死区、两种跟随模式、可选平滑和实际绘制范围的成本判断。 |
| `Source/Views/main.gd`、`Source/Views/trading_view.gd` | 连接可选纵轴动画与现有页面刷新流程。 |
| `Source/Views/price_chart.gd`、`Source/Views/trading_chart.gd` | 固定跨度的时间窗、现价参考线、实际纵轴投影及调试显示。 |
| `Source/Tests/chart_smoke.gd`、`Source/Tests/godot_smoke.gd` | 时间阈值、投影、颜色、全局高亮与长局回归。 |
| `Source/Tests/Program.cs`、`Source/Tests/StockPrototype.Tests.csproj` | 纵轴死区、逐笔补点、成本边界和平滑测试。 |
| `README.md` | 算法、配置和验证记录。 |

## P0.3 已执行验证

| 验证 | 结果 |
| --- | --- |
| `dotnet build .\StockPrototype.sln` | 构建成功，0 个警告、0 个错误。本次构建使用本机 Godot 附带的离线 NuGet 包。 |
| .NET 核心与图表模型测试 | 22/22 通过，覆盖两种跟随模式、低帧率按序补报价、平滑插值、跳价和成本边界。 |
| Godot 图表测试 | 70 项断言通过，覆盖 20% 至 80% 的横向移动、死区内投影、裁剪、未来留白、成本线颜色与箭头、全局高亮和成交标记。 |
| Godot 无界面流程，限帧 30 FPS | 通过，耗时 183.041 秒。验证直接重新开始。 |
| Godot 无界面流程，限帧 15 FPS | 通过，耗时 183.087 秒。验证返回主界面后开始新局。 |
| Godot 编辑器桌面实测 | 在 1134×731 和 926×596 的视口中核对开盘位置、跟随前后刻度、真实现价参考线、侧栏高亮和成交标记。买入显示成本线，清仓后成本线消失。 |

两轮 Godot 测试均通过实际场景的按钮信号走完流程，覆盖盘中双图、最小窗口下的下单按钮、完整结算图与 361 个行情点，以及重开后清除数据和成本指示器。

```powershell
dotnet run --no-build --project .\Source\Tests\StockPrototype.Tests.csproj
& $godot --headless --path . --script res://Source/Tests/chart_smoke.gd
& $godot --headless --path . --max-fps 30 --script res://Source/Tests/godot_smoke.gd
& $godot --headless --path . --max-fps 15 --script res://Source/Tests/godot_smoke.gd -- --home
```

请先构建解决方案再运行上述测试。每轮 Godot 流程测试约需 183 秒，成功时输出 `GODOT_SMOKE PASS`。

## P0 边界与已知限制

- 采用本地生成的模拟行情和按市值结算。运行时无需外部服务、网络或第三方插件。
- 时间相近的成交标记可能重叠。结算页 **成交记录** 保留每笔成交及其明细。
- 侧栏小图的刻度保持精简。后续可选优化是在重叠成交处显示合并笔数，并保留成交记录中的逐笔明细。
- 当前范围之外包括人类数据、人生事件、混沌价值、死亡机制、多标的、神性干涉、做空、杠杆、手续费、滑点、跨轮次资金继承、破产判定、Roguelike 构筑、存档、正式美术和音频。

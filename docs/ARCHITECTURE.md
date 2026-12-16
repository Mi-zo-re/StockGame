# 项目架构

## 技术栈与目录

项目入口是根目录的 [project.godot](../project.godot)，主场景是 [Main.tscn](../Source/Scenes/Main.tscn)。项目使用 Godot 4.6.3 .NET、GL Compatibility、目标框架 `net8.0`、C# 和 GDScript。原型在本地生成模拟数据，游戏运行依赖本机引擎和项目资源。

| 路径 | 职责 |
| --- | --- |
| [Source/Core](../Source/Core) | 与 Godot 解耦的挑战流程、候选人类生成、人生行情、交易会话、账户和结算。 |
| [Source/Scripts](../Source/Scripts) | Godot 上层流程和单轮控制器、图表设置和纵轴跟随模型。 |
| [Source/Scenes](../Source/Scenes) | 主场景及其两个控制器节点，另有暂停菜单场景。 |
| [Source/Views](../Source/Views) | 应用主菜单、人类筛选、候选卡片、单轮交易页面及共享主题和图表。 |
| [Source/Tests](../Source/Tests) | 独立 .NET 验证程序和 Godot 场景测试。 |
| [Config/game.json](../Config/game.json) | 游戏规则、交易图表与共享界面样式，含兼容固定行情的配置。 |
| [Config/human.json](../Config/human.json) | 人类候选生成参数和筛选页专用布局。 |
| [Config/life.json](../Config/life.json) | 年龄时钟、价格和寿命边界、年龄趋势、事件池、事件面板与调试开关。 |
| [Localization/zh-CN.json](../Localization/zh-CN.json) | 简体中文界面文案。 |
| [Art](../Art) | 项目美术资源目录，阶段基准中仅有占位文件。 |

## 模块边界与数据流

| 模块 | 职责与边界 |
| --- | --- |
| [GameFlow](../Source/Core/GameFlow.cs) 与 [GameFlowController](../Source/Scripts/GameFlowController.cs) | 持有 Run、候选池、当前选择和确认后的 Round 配置。Godot 控制器协调会话创建与释放，以 `FlowChanged` 和 `GetFlowView` 提供上层展示快照。 |
| [HumanProfile 与 HumanGenerator](../Source/Core/HumanProfile.cs) | 存储不可变的人类初始配置。生成器读取同一 Run 的种子，在进入筛选和刷新时推进随机序列与编号。 |
| [GameSession](../Source/Core/GameSession.cs) | 持有本局状态、注入的时钟、生成器、账户和市场。每次订单同步行情后再校验。自然结束和主动结束共用结算入口。 |
| [HumanSimulator](../Source/Core/HumanSimulator.cs) | 实现公开报价接口，持有单轮动态年龄、价值、潜能、效果和历史。输入确认的人类配置与绝对交易时间。 |
| [IRoundMarket](../Source/Core/Market.cs) | 单轮会话使用的最新正价、报价索引及历史接口。固定行情实现用于兼容独立业务调用方和既有回归检查。 |
| [TradingAccount](../Source/Core/TradingAccount.cs) | 校验持仓和现金，以 `decimal` 维护余额、移动加权平均成本、已实现盈亏和逐笔成交。当前权益为现金加按市值计算的持仓。 |
| [GameController](../Source/Scripts/GameController.cs) | 将 Godot 单调时间接到核心，转交界面请求，处理纵轴状态和报价缓存，通过 `ViewChanged` 通知视图刷新。 |
| [main.gd](../Source/Views/main.gd) 与各页面 | 根据上层阶段和会话状态切页。主菜单、筛选、准备与结算复用同一场景和主题。`GetConfig` 读取一次启动设置，`GetView` 和 `GetChart` 用于交易页面。仅交易背景可见时处理 `pause_game`，按键重复不触发状态切换。 |
| [TradingPriceViewport](../Source/Scripts/TradingPriceViewport.cs) 与图表 | C# 用 `decimal` 计算纵轴中心和成本相对边界的位置。GDScript 负责横轴、坐标投影、裁剪、网格、折线和事件与成交标记。 |

请求从 Godot 输入经 GDScript 送到控制器和核心。控制器提供显示金额字符串、数值坐标、当前阶段以及报价与成交的视图数据。跨语言接口使用 Godot 字典、信号和数值向量，字段名和类型由调用两端共同维护。图表坐标允许转换为浮点数，交易和结算继续采用核心的精确金额。

倒计时公开已确认人类的 `InitialValue`。倒计时归零时创建人生模拟器，默认每 0.5 秒按需计算一笔。每个持价区间以旧报价积分消耗潜能。到达报价点且仍存活时才检查适龄事件、更新价值并公开新价格。每 2.25 秒对应一岁。模拟年龄、效果和事件共用排除暂停的交易时钟。算法、字段和复现实验见 [P1.1 人生模拟](P1.1_SIMULATION.md)。

## 应用、挑战与轮次

```mermaid
stateDiagram-v2
    [*] --> MainMenu
    MainMenu --> HumanSelection: 开始游戏
    HumanSelection --> MainMenu: 放弃挑战
    HumanSelection --> HumanSelection: 选择或免费刷新
    HumanSelection --> RoundActive: 确认人类
    RoundActive --> MainMenu: 结算后返回
    MainMenu --> [*]: 退出游戏
```

应用从启动到退出持有一个 `Main.tscn`。新页面以 GDScript 控件加入主场景，候选刷新复用现有卡片和信号。C# 用 Run 和 Round 是否存在推导上层阶段，GDScript 使用快照更新可见性、选中边框和焦点。

`RunContext` 保存唯一的 `RunId`、`RunSeed`、同一挑战的初始资金和从 1 开始的 `RoundIndex`。开始游戏时生成一池候选。免费刷新沿用同一生成器及序号，保留 Run 配置并清除选择。相同配置、种子和生成次数产生相同的人类数据。`HumanId` 由生成种子及序号组成，序号贯穿同一 Run 的所有候选池。确认时重新核对选中编号，锁定 `HumanProfile` 的独立副本并释放候选池。筛选时返回会放弃 Run。

`RoundContext` 保存已选 `HumanProfile` 和派生交易配置。单轮控制器创建处于 `Ready` 的会话，持有本轮账户、时钟、图表状态和结算。点击重新开始本轮时，以同一人类配置从倒计时重新建立模拟，并恢复配置初始资金和空仓。结算后返回主界面会释放会话、Round、Run 和人类，清空图表并将焦点移到开始游戏按钮。当前轮次编号为 1。

| 人类字段 | P1.1 用途 |
| --- | --- |
| `HumanId`、`Name` | 当前候选身份校验和界面显示用临时标识。 |
| `InitialValue` | 作为既有 `GameConfig.InitialPrice` 输入及图表的初始观察中心。 |
| `HumanSeed` | 分别派生报价噪声、事件调度、事件抽取的三个随机流。 |
| `BaseFloorValue`、`BaseCeilingValue`、`BaseAverageValue` | 基础均价乘年龄趋势后，在基础地板价和最高价之间夹取，得到基础锚点。 |
| `TotalChaosPotential` | 初始化有限潜能预算。生成时校验是否足以支持最低寿命与系统安全最高价的组合。 |

## 单局状态与结算

```mermaid
stateDiagram-v2
    [*] --> Ready: 确认人类并准备
    Ready --> Countdown: 开始交易
    Countdown --> Trading: 倒计时归零
    Countdown --> Paused: 暂停
    Trading --> Paused: 暂停
    Paused --> Countdown: 恢复倒计时
    Paused --> Trading: 恢复交易
    Paused --> Settlement: 主动结束
    Trading --> Settlement: 因果耗竭或自然寿终
    Settlement --> [*]: 释放轮次并返回主界面
    Settlement --> Countdown: 重新开始
```

控制器从 Godot 的单调时钟读取时间。会话以预定开盘时刻计算倒计时和交易进度。暂停先同步至请求时刻，若此时已经死亡就完成结算。有效暂停保留来源阶段和暂停时刻，恢复时顺延开盘时间基准，因此事件、效果、潜能和下一笔报价均从原逻辑时刻继续。暂停菜单继续接收输入，背景订单受控件和核心双重限制。

核心只在交易状态接收成交。下单前先同步时钟，死亡与同一时点的交易或事件相遇时优先结算。主动结束使用暂停时最后公开的价格。因果耗竭或自然寿终时，账户以零估值持仓，最终权益等于现金。结算快照保留持仓数量、失效损失、最后一个有效价、结束年龄和实际时长，成交记录保持真实成交。倒计时提前结束时实际时长为零，图表只绘制初始报价。

## 图表行为

- 主图的横轴跨度为 `W`，初始位置比例为 `S`，跟随比例为 `F`。经过 `t` 秒时左端为 `max(-W × S, t - W × F)`，右端加 `W`。默认窗口从 −6 到 24 秒，18 秒后现价点位于 80% 处，显示过去 24 秒和未来 6 秒。报价间隔内，上一笔报价水平延续到 NOW，未来区域留白。
- 纵轴以观察中心为基准，两侧各显示 ¥20。默认死区为中心上下各 ¥5，报价持平或处于死区内时中心保持。突破后 `MinimumFollow` 只移动超出部分，`Recenter` 可移动到新报价。可选平滑默认关闭。
- 空仓隐藏均价。均价在绘制范围内时显示虚线，恰好在边界也包含在内。越界显示相应方向的箭头，颜色取未实现盈亏符号。主图和右侧小图使用相同的公开序列，均绘制买卖箭头。
- 右侧小图从 0 秒开始，横轴终点是最新公开报价时间，纵轴用已公开价格的高低点计算。每次新报价都按扩展后的范围重画已有走势。主图观察窗口高亮只显示它与已公开区间的交集。报价之间的成交标记会在横轴延伸到实际成交时刻后显示。事件标记使用发生时刻和公开价值。结算图的横轴到实际结束时刻，死亡时把最后有效价延续到死亡时点并画出归零。归零点仅用于结算图和终止估值。

## 配置与本地化

游戏本身的设置和共享参数由 `Config/game.json` 维护。计时字段单位为秒，趋势边界为千分比，`noise_peak_to_peak` 表示波动峰峰值。独立功能各自使用 `Config/` 下的配置文件，临时硬编码可就地维护。

`Config/human.json` 维护候选与筛选专用参数，`Config/life.json` 维护正式生命周期模拟。事件定义使用本地化键，名称和说明仍由语言词表维护。启动时优先从各自的项目文件读取，导出版本缺少相应文件时使用该文件的程序集内嵌副本。读取或校验失败时显示对应文件路径。

词表以稳定键供 `UI.text` 查找。项目目前接入默认简体中文一种语言。现有编辑方式是修改 JSON 后重启游戏。将来引入语言选择或切换时，可复用现有词表键与界面绑定。该扩展属于候选方案。

## 当前局限

界面数据契约主要通过 GDScript 调用和冒烟测试验证。配置变更也可能影响测试固定的默认值。图表中的成交标记按真实时间和价格绘制，时间和价格相近时可能重叠，结算明细仍保留逐笔成交。当前支持范围和待验证项见 [项目状态](PROJECT_STATUS.md)。

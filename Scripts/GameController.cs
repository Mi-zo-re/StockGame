using System.Globalization;
using Godot;
using StockPrototype.Core;
using StockPrototype.Presentation;
using ViewData = Godot.Collections.Dictionary;

/// <summary>连接 Godot 场景与交易核心，接收界面指令并提供可由 GDScript 读取的视图数据。</summary>
public partial class GameController : Node
{
    /// <summary>当前阶段、最新报价、成交数或显示秒数变化时通知界面重新读取数据。</summary>
    [Signal] public delegate void ViewChangedEventHandler();

    private readonly GameSession _session = new(GameConfig.Default, MonotonicTime);
    private readonly TradingPriceViewport _priceViewport = new(
        GameConfig.Default.InitialPrice, ChartSettings.VerticalVisibleRange, ChartSettings.VerticalDeadZoneRange,
        ChartSettings.VerticalFollowMode, ChartSettings.EnableVerticalSmoothing ? ChartSettings.VerticalSmoothingDuration : TimeSpan.Zero);
    // 复用当前公开报价快照，供纵轴逐笔消费和两个图表共用。
    private IReadOnlyList<PricePoint> _chartPrices = Array.Empty<PricePoint>();
    private (GameState State, int Index, int Trades, int Seconds) _lastView = (GameState.Ready, -1, 0, 0);

    /// <summary>在 Godot 的每帧回调中推进会话，并在可见数据变化时发送通知。</summary>
    /// <param name="delta">Godot 提供的帧间隔，单位为秒。交易时间由会话读取单调时钟。</param>
    public override void _Process(double delta)
    {
        _session.Advance();
        PublishChanges();
    }

    /// <summary>从等待或结算阶段用新随机种子开局，复位图表纵轴，并通知界面进入倒计时。</summary>
    public void StartRound()
    {
        if (_session.State is not (GameState.Ready or GameState.Settlement))
            return;

        int seed = Random.Shared.Next();
        if (_session.Start(seed))
        {
            _priceViewport.Reset(_session.Config.InitialPrice);
            Log($"round started seed={seed}");
            PublishChanges();
        }
    }

    /// <summary>请求从结算页回到主界面，成功时通知界面清理上一局的显示。</summary>
    public void ReturnHome()
    {
        if (_session.ReturnToReady())
        {
            _priceViewport.Reset(_session.Config.InitialPrice);
            PublishChanges();
        }
    }

    /// <summary>按单笔配置份数尝试买入。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Buy() => Execute(TradeSide.Buy);
    /// <summary>按单笔配置份数尝试卖出。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Sell() => Execute(TradeSide.Sell);

    /// <summary>提供开始页、交易页和价格图表共用的展示配置。</summary>
    /// <returns>Godot 字典，包含账户、时间与报价展示设置，以及 <c>chart</c> 图表配置。时间单位为秒。</returns>
    public ViewData GetConfig() => new()
    {
        ["capital"] = Money(_session.Config.InitialCapital),
        ["initial_price"] = Money(_session.Config.InitialPrice),
        ["max_position"] = _session.Config.MaxPosition,
        ["order_quantity"] = _session.Config.TradeQuantity,
        ["trading_duration"] = _session.Config.TradingDuration.TotalSeconds,
        ["price_interval"] = _session.Config.PriceUpdateInterval.TotalSeconds,
        ["price_decimals"] = _session.Config.PriceDecimalPlaces,
        ["chart"] = new ViewData
        {
            ["horizontal_duration"] = ChartSettings.HorizontalVisibleDuration,
            ["initial_position_ratio"] = ChartSettings.HorizontalInitialPositionRatio,
            ["follow_position_ratio"] = ChartSettings.HorizontalFollowPositionRatio,
            ["price_range"] = (double)ChartSettings.VerticalVisibleRange,
            ["dead_zone_range"] = (double)ChartSettings.VerticalDeadZoneRange,
            ["enable_vertical_smoothing"] = ChartSettings.EnableVerticalSmoothing,
            ["show_dead_zone_debug"] = ChartSettings.ShowDeadZoneDebug,
            ["time_grid_interval"] = ChartSettings.TradingChartTimeGridInterval,
            ["price_grid_interval"] = ChartSettings.TradingChartPriceGridInterval,
            ["overview_height_ratio"] = ChartSettings.OverviewChartHeightRatio,
            ["show_cost_label"] = ChartSettings.ShowPositionCostLabel,
            ["show_return_rate"] = ChartSettings.ShowPositionReturnRate,
            ["show_overview_viewport"] = ChartSettings.ShowOverviewViewportIndicator
        }
    };

    /// <summary>读取会话时钟，用于逐帧滚动图表且沿用最近一次行情快照。</summary>
    /// <returns>已过交易秒数，倒计时期间为零，结算后停在交易时长。</returns>
    public double GetTradingElapsed() => _session.TradingElapsed.TotalSeconds;

    /// <summary>为启用平滑的界面逐帧提供当前纵轴绘制状态。</summary>
    /// <returns><c>X</c> 为绘制中心价，<c>Y</c> 为逻辑中心价，<c>Z</c> 为持仓均价区间方向。方向为 1、0、-1 时分别表示高于、位于或低于绘制范围。</returns>
    public Vector3 GetChartVerticalState() => ChartVerticalState(_session.Account.AverageCost);

    /// <summary>读取当前页面所需的阶段、时钟、账户、结果与按钮可用状态。</summary>
    /// <returns>Godot 字典，包含格式化账户金额、按钮可用状态、交易秒数和绘图数据。结算时账户数据来自冻结快照。</returns>
    /// <remarks><c>market_price_value</c> 及 <c>average_cost_value</c> 用于坐标投影。<c>chart_vertical_state</c> 的分量定义与 <see cref="GetChartVerticalState"/> 相同。</remarks>
    public ViewData GetView()
    {
        // 账户金额在 C# 中计算并格式化，GDScript 直接显示字符串。
        var account = _session.Settlement?.Account ?? _session.Account;
        return new()
        {
            ["state"] = _session.State.ToString(),
            ["seconds"] = DisplaySeconds(),
            ["trading_elapsed"] = GetTradingElapsed(),
            ["market_index"] = _session.MarketIndex,
            ["can_buy"] = _session.CanTrade(TradeSide.Buy),
            ["can_sell"] = _session.CanTrade(TradeSide.Sell),
            ["cash"] = Money(account.Cash),
            ["position"] = account.PositionCount,
            ["max_position"] = account.MaxPosition,
            ["average_cost"] = Money(account.AverageCost),
            ["average_cost_value"] = (double)account.AverageCost,
            ["market_price"] = Money(account.MarketPrice),
            ["market_price_value"] = (double)account.MarketPrice,
            ["chart_vertical_state"] = ChartVerticalState(account.AverageCost),
            ["position_return_rate"] = PositionReturnRate(account),
            ["position_value"] = Money(account.PositionValue),
            ["initial_capital"] = Money(account.InitialCapital),
            ["equity"] = Money(account.TotalEquity),
            ["realized"] = SignedMoney(account.RealizedPnL),
            ["realized_sign"] = Math.Sign(account.RealizedPnL),
            ["unrealized"] = SignedMoney(account.UnrealizedPnL),
            ["unrealized_sign"] = Math.Sign(account.UnrealizedPnL),
            ["pnl"] = SignedMoney(account.TotalPnL),
            ["pnl_sign"] = Math.Sign(account.TotalPnL),
            ["return_rate"] = account.ReturnRate.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "%",
            ["total_buy"] = Money(account.TotalBuyAmount),
            ["total_sell"] = Money(account.TotalSellAmount),
            ["buy_count"] = account.BuyCount,
            ["sell_count"] = account.SellCount,
            ["trade_count"] = account.BuyCount + account.SellCount
        };
    }

    /// <summary>准备图表和成交清单共用的数据，盘中只包含已公开的行情。</summary>
    /// <returns>Godot 字典。<c>points</c> 为以交易秒数和报价为坐标的向量序列，<c>trades</c> 为包含定位信息与展示文本的逐笔成交字典数组。</returns>
    public ViewData GetChart()
    {
        // 盘中只读取已公开报价。结算使用冻结的数据，只有坐标字段转换为浮点数。
        var trades = _session.Settlement?.Trades ?? _session.Trades;
        var chartPoints = new Vector2[_chartPrices.Count];
        for (int i = 0; i < _chartPrices.Count; i++)
            chartPoints[i] = new((float)_chartPrices[i].Time.TotalSeconds, (float)_chartPrices[i].Price);

        var chartTrades = new Godot.Collections.Array<ViewData>();
        foreach (var trade in trades)
        {
            chartTrades.Add(new()
            {
                ["id"] = trade.Id,
                ["time"] = trade.Time.TotalSeconds,
                ["market_index"] = trade.MarketIndex,
                ["side"] = trade.Side.ToString(),
                ["quantity"] = trade.Quantity,
                ["price"] = (double)trade.Price,
                ["price_text"] = Money(trade.Price),
                ["amount"] = Money(trade.Amount),
                ["cash_before"] = Money(trade.CashBefore),
                ["cash_after"] = Money(trade.CashAfter),
                ["position_before"] = trade.PositionBefore,
                ["position_after"] = trade.PositionAfter,
                ["realized"] = SignedMoney(trade.RealizedPnL)
            });
        }

        return new() { ["points"] = chartPoints, ["trades"] = chartTrades };
    }

    /// <summary>尝试成交、记录调试结果，并将报价、阶段或成交变化传给界面。</summary>
    /// <param name="side">按钮请求的买卖方向。</param>
    private void Execute(TradeSide side)
    {
        var order = _session.TryTrade(side);
        if (order is { } trade)
            Log($"#{trade.Id} {side} qty={trade.Quantity} price={Money(trade.Price)} t={trade.Time.TotalSeconds:F3}s index={trade.MarketIndex}");
        else
            Log($"{side} rejected state={_session.State} index={_session.MarketIndex}");
        PublishChanges();
    }

    /// <summary>同步报价缓存与纵轴观察窗口，并在阶段、报价索引、成交数或显示秒数变化时通知界面。</summary>
    /// <remarks>纵轴先消费公开报价再发送信号。报价索引保持原值时，平滑动画仍可沿同一会话时钟推进。</remarks>
    private void PublishChanges()
    {
        // 时钟每帧推进，界面只在阶段、报价、成交数或显示秒数变化时刷新。
        var stamp = (_session.State, _session.MarketIndex, _session.Trades.Count, DisplaySeconds());
        if (stamp.MarketIndex != _lastView.Index)
            _chartPrices = _session.Settlement?.Prices ?? _session.PublishedPrices;
        _priceViewport.Advance(_chartPrices, _session.TradingElapsed);
        if (stamp == _lastView)
            return;

        if (stamp.State != _lastView.State)
            Log($"state={stamp.State} t={_session.TradingElapsed.TotalSeconds:F3}s");
        _lastView = stamp;
        EmitSignal(SignalName.ViewChanged);
    }

    /// <summary>打包图表的纵轴坐标与精确的成本区间比较结果。</summary>
    /// <param name="averageCost">账户快照中的原始持仓均价。</param>
    /// <returns>供界面绘制的向量，<c>X</c> 和 <c>Y</c> 是以元计的中心价，<c>Z</c> 是用 <see cref="decimal"/> 判定后的成本区间方向。</returns>
    private Vector3 ChartVerticalState(decimal averageCost) => new((float)_priceViewport.RenderCenterPrice,
        (float)_priceViewport.LogicalCenterPrice, _priceViewport.CostRangeSide(averageCost));

    /// <summary>根据当前阶段求界面时钟使用的秒数。</summary>
    /// <returns>向上取整的倒计时或交易剩余秒数。主界面和结算阶段返回零。</returns>
    private int DisplaySeconds() => _session.State switch
    {
        GameState.Countdown => (int)Math.Ceiling(_session.CountdownRemaining.TotalSeconds),
        GameState.Trading => (int)Math.Ceiling((_session.Config.TradingDuration - _session.TradingElapsed).TotalSeconds),
        _ => 0
    };

    /// <summary>按原始成本与报价生成可选的持仓收益率文本。</summary>
    /// <param name="account">提供当前报价和持仓均价的账户快照。</param>
    /// <returns>带百分号的收益率。选项关闭、空仓或成本无效时为空字符串。</returns>
    private static string PositionReturnRate(AccountSnapshot account)
    {
        if (!ChartSettings.ShowPositionReturnRate || account.PositionCount == 0 || account.AverageCost <= 0m)
            return string.Empty;

        decimal percent = (account.MarketPrice - account.AverageCost) / account.AverageCost * 100m;
        return percent.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>按配置精度格式化账户金额，使用稳定的小数分隔符。</summary>
    /// <param name="value">要展示的金额，单位为元。</param>
    /// <returns>固定小数位的金额文本，由界面添加货币符号。</returns>
    private string Money(decimal value) => value.ToString($"F{_session.Config.PriceDecimalPlaces}", CultureInfo.InvariantCulture);
    /// <summary>格式化盈亏文本，正值补上加号，负值保留减号。</summary>
    /// <param name="value">要展示的盈亏金额，单位为元。</param>
    /// <returns>固定小数位的带符号盈亏文本。零值不带符号。</returns>
    private string SignedMoney(decimal value) => value > 0m ? "+" + Money(value) : Money(value);
    /// <summary>把 Godot 的单调时间从微秒转换为 .NET 时间间隔。</summary>
    /// <returns>引擎启动后经过的时间，同一运行中可用于比较和计算差值。</returns>
    private static TimeSpan MonotonicTime() => TimeSpan.FromTicks((long)Time.GetTicksUsec() * 10L);

    /// <summary>将交易诊断消息写到 Godot 调试输出，仅在调试版本中启用。</summary>
    /// <param name="message">要记录的开局、阶段、成交或拒单信息。</param>
    private static void Log(string message)
    {
        if (OS.IsDebugBuild())
            GD.Print($"[Trading] {message}");
    }
}

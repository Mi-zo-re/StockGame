using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using StockPrototype.Core;
using StockPrototype.Presentation;
using ViewData = Godot.Collections.Dictionary;

/// <summary>连接 Godot 场景与交易核心，接收界面指令并提供可由 GDScript 读取的视图数据。</summary>
public partial class GameController : Node
{
    /// <summary>当前阶段、最新报价、成交数或显示秒数变化时通知界面重新读取数据。</summary>
    [Signal] public delegate void ViewChangedEventHandler();

    private const string ConfigPath = "res://Config/game.json";
    private const string LocalizationPath = "res://Localization/zh-CN.json";
    private static readonly Regex TextFormat = new(@"%(?:\.\d+)?[dfs%]|%", RegexOptions.CultureInvariant);
    private GameSession _session = null!;
    private TradingPriceViewport _priceViewport = null!;
    private ChartSettings _chartSettings = null!;
    private ViewData _uiSettings = null!;
    private ViewData _translations = null!;
    private string _configurationError = string.Empty;
    // 复用当前公开报价快照，供纵轴逐笔消费和两个图表共用。
    private IReadOnlyList<PricePoint> _chartPrices = Array.Empty<PricePoint>();
    private (GameState State, int Index, int Trades, int Seconds) _lastView = (GameState.Ready, -1, 0, 0);

    /// <summary>启动时分别加载游戏配置和本地化文案，并创建会话和图表模型。</summary>
    public override void _Ready()
    {
        string sourcePath = ConfigPath;
        try
        {
            string bundledJson = ConfigurationJson.ReadBundled();
            using var bundled = JsonDocument.Parse(bundledJson);
            using var config = ReadProjectJson(sourcePath, bundledJson);
            var root = config.RootElement;
            var game = ConfigurationJson.Read<GameConfig>(root.GetProperty("game"));
            var chart = ConfigurationJson.Read<ChartSettings>(root.GetProperty("chart"));
            var ui = root.GetProperty("ui");
            chart.Validate();
            ValidateUiSettings(ui, bundled.RootElement.GetProperty("ui"));
            _uiSettings = Godot.Json.ParseString(ui.GetRawText()).AsGodotDictionary();
            _session = new(game, MonotonicTime);
            _priceViewport = new(game.InitialPrice, chart.VerticalVisibleRange, chart.VerticalDeadZoneRange,
                chart.VerticalFollowMode, chart.EnableVerticalSmoothing ? chart.VerticalSmoothingDuration : TimeSpan.Zero);
            _chartSettings = chart;

            sourcePath = LocalizationPath;
            string bundledText = ConfigurationJson.ReadBundled("StockPrototype.zh-CN.json");
            using var expectedText = JsonDocument.Parse(bundledText);
            using var translations = ReadProjectJson(sourcePath, bundledText);
            ValidateTranslations(translations.RootElement, expectedText.RootElement);
            _translations = Godot.Json.ParseString(translations.RootElement.GetRawText()).AsGodotDictionary();
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException
            or ArgumentException or InvalidDataException or OverflowException)
        {
            _configurationError = $"{sourcePath}\n{error.Message}";
            GD.PushError(_configurationError);
            SetProcess(false);
        }
    }

    /// <summary>打开项目中的 JSON。导出版本缺少外部文件时使用随程序集打包的副本。</summary>
    /// <param name="path">项目资源路径。</param>
    /// <param name="bundledJson">与项目文件对应的内嵌 JSON 文本。</param>
    /// <returns>已解析的 JSON 文档，由调用方负责释放。</returns>
    /// <exception cref="InvalidDataException">文件不存在或无法读取。</exception>
    /// <exception cref="JsonException">文件内容不是有效的 JSON。</exception>
    private static JsonDocument ReadProjectJson(string path, string bundledJson)
    {
        if (!Godot.FileAccess.FileExists(path) && !OS.HasFeature("editor"))
            return JsonDocument.Parse(bundledJson);

        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new InvalidDataException($"Cannot open JSON file: {Godot.FileAccess.GetOpenError()}.");
        return JsonDocument.Parse(file.GetAsText());
    }

    /// <summary>检查翻译包含所有需要的文案，并保留格式占位符的类型和顺序。</summary>
    /// <param name="translations">正在加载的本地化文件内容。</param>
    /// <param name="expected">内嵌本地化文件提供的必需键及占位符格式。</param>
    /// <exception cref="JsonException">翻译缺少必需文案，或占位符格式不兼容。</exception>
    private static void ValidateTranslations(JsonElement translations, JsonElement expected)
    {
        ValidateJsonShape(translations, expected, "localization");
        foreach (var entry in expected.EnumerateObject())
        {
            var expectedTokens = TextFormat.Matches(entry.Value.GetString()!).Select(match => match.Value).ToArray();
            if (expectedTokens.Length == 0)
                continue;

            var actualTokens = TextFormat.Matches(translations.GetProperty(entry.Name).GetString()!)
                .Select(match => match.Value).Where(token => token != "%%");
            if (!actualTokens.SequenceEqual(expectedTokens))
                throw new JsonException($"localization.{entry.Name} must keep its format placeholders in order.");
        }
    }

    /// <summary>检查界面设置的类型、颜色及图表绘制依赖的正数参数。</summary>
    /// <param name="ui">正在加载的界面设置。</param>
    /// <param name="expected">内嵌配置中的界面区段，提供必需字段和类型。</param>
    /// <exception cref="JsonException">界面设置缺字段、格式错误，或无法用于绘图。</exception>
    private static void ValidateUiSettings(JsonElement ui, JsonElement expected)
    {
        ValidateJsonShape(ui, expected, "ui");
        foreach (var color in ui.GetProperty("palette").EnumerateObject())
        {
            if (!Color.HtmlIsValid(color.Value.GetString()))
                throw new JsonException($"ui.palette.{color.Name} must be a valid hexadecimal color.");
        }

        var layout = ui.GetProperty("layout");
        if (layout.GetProperty("countdown_overlay_rgb").GetArrayLength() != 3)
            throw new JsonException("ui.layout.countdown_overlay_rgb must have three channels.");
        if (layout.GetProperty("trading_chart_width_ratio").GetDouble() is <= 0 or >= 1)
            throw new JsonException("ui.layout.trading_chart_width_ratio must be between zero and one.");

        var charts = ui.GetProperty("charts");
        if (charts.GetProperty("minimum_price_padding_ticks").GetDouble() <= 0
            || charts.GetProperty("cost_dash_length").GetDouble() <= 0)
            throw new JsonException("Chart price padding and cost dash length must be positive.");
        foreach (string profile in new[] { "compact", "regular" })
        {
            var style = charts.GetProperty(profile);
            if (!style.GetProperty("time_divisions").TryGetInt32(out int timeDivisions) || timeDivisions < 1
                || !style.GetProperty("price_divisions").TryGetInt32(out int priceDivisions) || priceDivisions < 1)
                throw new JsonException($"ui.charts.{profile} divisions must be positive integers.");
        }
    }

    /// <summary>递归核对 JSON 文件的必需字段和字段类型。</summary>
    /// <param name="settings">正在加载的配置区段。</param>
    /// <param name="expected">内嵌配置中的同一区段，提供必需字段和类型。</param>
    /// <param name="path">错误信息中使用的字段路径。</param>
    /// <exception cref="JsonException">有必需字段缺失，或字段与配置格式不符。</exception>
    private static void ValidateJsonShape(JsonElement settings, JsonElement expected, string path)
    {
        if (settings.ValueKind != expected.ValueKind)
            throw new JsonException($"{path} must be {expected.ValueKind}.");
        if (expected.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in expected.EnumerateObject())
            {
                if (!settings.TryGetProperty(field.Name, out var actual))
                    throw new JsonException($"Missing setting: {path}.{field.Name}.");
                ValidateJsonShape(actual, field.Value, $"{path}.{field.Name}");
            }
        }
        else if (expected.ValueKind == JsonValueKind.Array)
        {
            if (settings.GetArrayLength() == 0)
                throw new JsonException($"{path} must contain at least one value.");
            foreach (var item in settings.EnumerateArray())
                ValidateJsonShape(item, expected[0], path);
        }
        else if (settings.ValueKind == JsonValueKind.Number && !double.IsFinite(settings.GetDouble()))
            throw new JsonException($"{path} must be a finite number.");
    }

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

    /// <summary>将鼠标或键盘的暂停请求转给会话，并立即同步暂停或同时到达的自然结算。</summary>
    public void RequestPause()
    {
        _session.RequestPause();
        PublishChanges();
    }

    /// <summary>尝试恢复暂停前的阶段，成功后通知界面关闭暂停菜单并更新按钮。</summary>
    public void RequestResume()
    {
        if (_session.RequestResume())
            PublishChanges();
    }

    /// <summary>尝试在暂停时主动结束本局，成功后通知界面显示冻结的结算结果。</summary>
    public void RequestEndGame()
    {
        if (_session.RequestEndGame())
            PublishChanges();
    }

    /// <summary>按单笔配置份数尝试买入。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Buy() => Execute(TradeSide.Buy);
    /// <summary>按单笔配置份数尝试卖出。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Sell() => Execute(TradeSide.Sell);

    /// <summary>提供开始页、交易页和价格图表共用的展示配置。</summary>
    /// <returns>Godot 字典，包含账户、时钟、图表、界面样式和本地化文案。读取失败时返回 <c>error</c> 字段。时间单位为秒。</returns>
    public ViewData GetConfig() => _configurationError.Length != 0 ? new() { ["error"] = _configurationError } : new()
    {
        ["capital"] = Money(_session.Config.InitialCapital),
        ["initial_price"] = Money(_session.Config.InitialPrice),
        ["max_position"] = _session.Config.MaxPosition,
        ["order_quantity"] = _session.Config.TradeQuantity,
        ["trading_duration"] = _session.Config.TradingDuration.TotalSeconds,
        ["price_interval"] = _session.Config.PriceUpdateInterval.TotalSeconds,
        ["price_decimals"] = _session.Config.PriceDecimalPlaces,
        ["ui"] = _uiSettings,
        ["localization"] = _translations,
        ["chart"] = new ViewData
        {
            ["horizontal_duration"] = _chartSettings.HorizontalVisibleDuration,
            ["initial_position_ratio"] = _chartSettings.HorizontalInitialPositionRatio,
            ["follow_position_ratio"] = _chartSettings.HorizontalFollowPositionRatio,
            ["price_range"] = (double)_chartSettings.VerticalVisibleRange,
            ["dead_zone_range"] = (double)_chartSettings.VerticalDeadZoneRange,
            ["enable_vertical_smoothing"] = _chartSettings.EnableVerticalSmoothing,
            ["show_dead_zone_debug"] = _chartSettings.ShowDeadZoneDebug,
            ["time_grid_interval"] = _chartSettings.TradingChartTimeGridInterval,
            ["price_grid_interval"] = _chartSettings.TradingChartPriceGridInterval,
            ["overview_height_ratio"] = _chartSettings.OverviewChartHeightRatio,
            ["show_cost_label"] = _chartSettings.ShowPositionCostLabel,
            ["show_return_rate"] = _chartSettings.ShowPositionReturnRate,
            ["show_overview_viewport"] = _chartSettings.ShowOverviewViewportIndicator
        }
    };

    /// <summary>读取会话时钟，用于逐帧滚动图表且沿用最近一次行情快照。</summary>
    /// <returns>排除暂停的已过交易秒数，倒计时期间为零，结算后停在实际结束时刻。</returns>
    public double GetTradingElapsed() => _session.TradingElapsed.TotalSeconds;

    /// <summary>为启用平滑的界面逐帧提供当前纵轴绘制状态。</summary>
    /// <returns><c>X</c> 为绘制中心价，<c>Y</c> 为逻辑中心价，<c>Z</c> 为持仓均价区间方向。方向为 1、0、-1 时分别表示高于、位于或低于绘制范围。</returns>
    public Vector3 GetChartVerticalState() => ChartVerticalState(_session.Account.AverageCost);

    /// <summary>读取当前页面所需的阶段、时钟、账户、结果与按钮可用状态。</summary>
    /// <returns>Godot 字典，包含格式化账户金额、按钮可用状态、交易秒数和绘图数据。结算时账户数据来自冻结快照。</returns>
    /// <remarks><c>previous_state</c> 仅暂停时有值。<c>end_reason</c> 和 <c>actual_trading_duration</c> 在结算时提供结束原因与实际交易秒数。<c>configured_trading_duration</c> 为原定秒数。<c>market_price_value</c> 和 <c>average_cost_value</c> 用于坐标投影。<c>chart_vertical_state</c> 的分量定义与 <see cref="GetChartVerticalState"/> 相同。</remarks>
    public ViewData GetView()
    {
        // 账户金额在 C# 中计算并格式化，GDScript 直接显示字符串。
        var settlement = _session.Settlement;
        var account = settlement?.Account ?? _session.Account;
        return new()
        {
            ["state"] = _session.State.ToString(),
            ["previous_state"] = _session.PreviousState?.ToString() ?? string.Empty,
            ["seconds"] = DisplaySeconds(),
            ["trading_elapsed"] = GetTradingElapsed(),
            ["end_reason"] = settlement?.EndReason.ToString() ?? string.Empty,
            ["actual_trading_duration"] = settlement?.ActualTradingDuration.TotalSeconds ?? 0.0,
            ["configured_trading_duration"] = (settlement?.ConfiguredTradingDuration ?? _session.Config.TradingDuration).TotalSeconds,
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
        bool settlementChanged = stamp.State != _lastView.State
            && (stamp.State == GameState.Settlement || _lastView.State == GameState.Settlement);
        if (stamp.MarketIndex != _lastView.Index || settlementChanged)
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
    /// <returns>向上取整的倒计时或交易剩余秒数，暂停期间沿用暂停前的阶段。主界面和结算阶段返回零。</returns>
    private int DisplaySeconds() => (_session.PreviousState ?? _session.State) switch
    {
        GameState.Countdown => (int)Math.Ceiling(_session.CountdownRemaining.TotalSeconds),
        GameState.Trading => (int)Math.Ceiling((_session.Config.TradingDuration - _session.TradingElapsed).TotalSeconds),
        _ => 0
    };

    /// <summary>按原始成本与报价生成可选的持仓收益率文本。</summary>
    /// <param name="account">提供当前报价和持仓均价的账户快照。</param>
    /// <returns>带百分号的收益率。选项关闭、空仓或成本无效时为空字符串。</returns>
    private string PositionReturnRate(AccountSnapshot account)
    {
        if (!_chartSettings.ShowPositionReturnRate || account.PositionCount == 0 || account.AverageCost <= 0m)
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

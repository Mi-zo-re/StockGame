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
    private const string HumanConfigPath = "res://Config/human.json";
    private const string LifeConfigPath = "res://Config/life.json";
    private const string LocalizationPath = "res://Localization/zh-CN.json";
    private static readonly Regex TextFormat = new(@"%(?:\.\d+)?[dfs%]|%", RegexOptions.CultureInvariant);
    private GameSession? _session;
    private int _marketSeed;
    private TradingPriceViewport _priceViewport = null!;
    private ChartSettings _chartSettings = null!;
    private ViewData _uiSettings = null!;
    private ViewData _humanUiSettings = null!;
    private LifeSimulationConfig _lifeSettings = null!;
    private double _lifeLogHeight;
    private ViewData _translations = null!;
    private string _configurationError = string.Empty;
    // 盘中缓存公开报价，结算时切换到含终止点的结算快照。
    private IReadOnlyList<PricePoint> _chartPrices = Array.Empty<PricePoint>();
    private (GameState State, int Index, int Trades, int Seconds) _lastView = (GameState.Ready, -1, 0, 0);

    /// <summary>供上层流程使用的已校验默认交易配置。启动配置读取失败时为空。</summary>
    internal GameConfig? GameSettings { get; private set; }
    /// <summary>供上层流程生成候选池的设置。全部启动配置与词表校验通过后可用。</summary>
    internal HumanGenerationSettings HumanSettings { get; private set; } = null!;

    /// <summary>启动时加载游戏、人类、人生和文案配置。确认人类前保持空闲。</summary>
    /// <remarks>先加载基础交易配置，再校验候选与人生约束，最后校验文案键。全部成功后才向上层公开配置。</remarks>
    public override void _Ready()
    {
        SetProcess(false);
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
            game.Validate();
            chart.Validate();
            ValidateUiSettings(ui, bundled.RootElement.GetProperty("ui"));
            _uiSettings = Godot.Json.ParseString(ui.GetRawText()).AsGodotDictionary();
            _priceViewport = new(game.InitialPrice, chart.VerticalVisibleRange, chart.VerticalDeadZoneRange,
                chart.VerticalFollowMode, chart.EnableVerticalSmoothing ? chart.VerticalSmoothingDuration : TimeSpan.Zero);
            _chartSettings = chart;

            sourcePath = HumanConfigPath;
            using var humanConfig = ReadProjectJson(sourcePath, ConfigurationJson.ReadBundled(ConfigurationJson.HumanResourceName));
            var human = humanConfig.RootElement;
            var humans = ConfigurationJson.Read<HumanGenerationSettings>(human.GetProperty("generation"));
            humans.Validate(game);
            var humanUi = human.GetProperty("ui");
            if (!humanUi.GetProperty("card_columns").TryGetInt32(out int columns) || columns <= 0
                || !humanUi.GetProperty("portrait_height").TryGetDouble(out double height) || !double.IsFinite(height) || height <= 0)
                throw new JsonException("ui.card_columns must be a positive integer and ui.portrait_height a finite positive number.");
            _humanUiSettings = new() { ["card_columns"] = columns, ["portrait_height"] = height };

            // 人生配置同时检查候选初值和最低潜能是否满足存活价格与最低寿命限制。
            sourcePath = LifeConfigPath;
            using var lifeConfig = ReadProjectJson(sourcePath, ConfigurationJson.ReadBundled(ConfigurationJson.LifeResourceName));
            _lifeSettings = ConfigurationJson.Read<LifeSimulationConfig>(lifeConfig.RootElement);
            _lifeSettings.Validate(game, humans);
            _lifeLogHeight = lifeConfig.RootElement.GetProperty("ui").GetProperty("live_event_log_height").GetDouble();
            if (!double.IsFinite(_lifeLogHeight) || _lifeLogHeight <= 0)
                throw new JsonException("ui.live_event_log_height must be finite and positive.");

            sourcePath = LocalizationPath;
            string bundledText = ConfigurationJson.ReadBundled("StockPrototype.zh-CN.json");
            using var expectedText = JsonDocument.Parse(bundledText);
            using var translations = ReadProjectJson(sourcePath, bundledText);
            ValidateTranslations(translations.RootElement, expectedText.RootElement);
            _translations = Godot.Json.ParseString(translations.RootElement.GetRawText()).AsGodotDictionary();
            foreach (var lifeEvent in _lifeSettings.EventPool)
                if (!_translations.ContainsKey(lifeEvent.EventName) || !_translations.ContainsKey(lifeEvent.Description))
                    throw new JsonException($"Missing localization for life event {lifeEvent.EventId}.");
            GameSettings = game;
            HumanSettings = humans;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException
            or ArgumentException or InvalidDataException or OverflowException)
        {
            _configurationError = $"{sourcePath}\n{error.Message}";
            GD.PushError(_configurationError);
        }
    }

    /// <summary>优先打开项目 JSON。导出版本只有缺少外部文件时才读取内嵌副本。</summary>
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
        _session!.Advance();
        PublishChanges();
    }

    /// <summary>按上层流程锁定的配置创建 Ready 会话及观察窗口，等待玩家开始倒计时。</summary>
    /// <param name="round">已确认且尚未开始交易的轮次。</param>
    internal void PrepareRound(RoundContext round)
    {
        _session = new(round.TradingConfig, MonotonicTime, round.Human, _lifeSettings);
        _marketSeed = round.Human.HumanSeed;
        _priceViewport.Reset(round.TradingConfig.InitialPrice);
    }

    /// <summary>开始已确认且处于准备状态的交易。</summary>
    public void StartRound() => StartTrading(GameState.Ready);

    /// <summary>从结算页以同一轮配置和种子重开交易，恢复初始资金及空仓。</summary>
    public void RestartRound() => StartTrading(GameState.Settlement);

    /// <summary>从所需单轮状态启动倒计时，重置观察窗口并通知界面。</summary>
    /// <param name="requiredState">本次操作必须处于的单轮状态。</param>
    private void StartTrading(GameState requiredState)
    {
        if (_session is not { } session || session.State != requiredState || !session.Start(_marketSeed))
            return;

        _priceViewport.Reset(session.Config.InitialPrice);
        SetProcess(true);
        Log($"round started seed={_marketSeed} initial_price={Money(session.Config.InitialPrice)}");
        PublishChanges();
    }

    /// <summary>上层流程退出结算时释放账户、行情与结算数据，关闭单轮处理。</summary>
    /// <returns>释放已结算的会话时为真。其他阶段保持原样。</returns>
    internal bool ReleaseSettledRound()
    {
        if (_session?.State != GameState.Settlement)
            return false;

        SetProcess(false);
        _session = null;
        _marketSeed = 0;
        _chartPrices = Array.Empty<PricePoint>();
        _lastView = (GameState.Ready, -1, 0, 0);
        _priceViewport.Reset(GameSettings!.InitialPrice);
        return true;
    }

    /// <summary>将鼠标或键盘的暂停请求转给会话，并立即同步暂停或同时到达的自然结算。</summary>
    public void RequestPause()
    {
        if (_session is null)
            return;

        _session.RequestPause();
        PublishChanges();
    }

    /// <summary>尝试恢复暂停前的阶段，成功后通知界面关闭暂停菜单并更新按钮。</summary>
    public void RequestResume()
    {
        if (_session?.RequestResume() == true)
            PublishChanges();
    }

    /// <summary>尝试在暂停时主动结束本局，成功后通知界面显示冻结的结算结果。</summary>
    public void RequestEndGame()
    {
        if (_session?.RequestEndGame() == true)
            PublishChanges();
    }

    /// <summary>按单笔配置份数尝试买入。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Buy() => Execute(TradeSide.Buy);
    /// <summary>按单笔配置份数尝试卖出。界面通过变更信号和账户数据获得成交结果。</summary>
    public void Sell() => Execute(TradeSide.Sell);

    /// <summary>提供开始页、交易页和价格图表共用的展示配置。</summary>
    /// <returns>Godot 字典，包含账户、时钟、图表、共享界面样式、人类筛选布局和本地化文案。读取失败时返回 <c>error</c> 字段。时间单位为秒。</returns>
    /// <remarks><c>trading_duration</c> 是最高寿命折算的参考秒数。主图据此预留标签宽度，全局图使用公开报价时间。</remarks>
    public ViewData GetConfig() => _configurationError.Length != 0 ? new() { ["error"] = _configurationError } : new()
    {
        ["capital"] = Money(GameSettings!.InitialCapital),
        ["initial_price"] = Money(GameSettings.InitialPrice),
        ["max_position"] = GameSettings.MaxPosition,
        ["order_quantity"] = GameSettings.TradeQuantity,
        ["trading_duration"] = _lifeSettings.ReferenceDuration.TotalSeconds,
        ["price_interval"] = _lifeSettings.PriceUpdateInterval.TotalSeconds,
        ["life_log_height"] = _lifeLogHeight,
        ["price_decimals"] = GameSettings.PriceDecimalPlaces,
        ["ui"] = _uiSettings,
        ["human_ui"] = _humanUiSettings,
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
    public double GetTradingElapsed() => _session?.TradingElapsed.TotalSeconds ?? 0.0;

    /// <summary>为启用平滑的界面逐帧提供当前纵轴绘制状态。</summary>
    /// <returns><c>X</c> 为绘制中心价，<c>Y</c> 为逻辑中心价，<c>Z</c> 为持仓均价区间方向。方向为 1、0、-1 时分别表示高于、位于或低于绘制范围。</returns>
    public Vector3 GetChartVerticalState() => _session is { } session ? ChartVerticalState(session.Account.AverageCost) : Vector3.Zero;

    /// <summary>读取当前页面所需的阶段、时钟、账户、结果与按钮可用状态。</summary>
    /// <returns>Godot 字典，包含格式化账户金额、按钮可用状态、交易秒数和绘图数据。结算时使用冻结快照，当前无轮次时返回空字典。</returns>
    /// <remarks>年龄与实际均价来自同一人生时钟。结算时 <c>market_price</c> 为终止估值，<c>last_market_price</c> 为最后有效市场价。调试数据仅在启用时填充。</remarks>
    public ViewData GetView()
    {
        if (_session is null)
            return new();

        // 账户金额在 C# 中计算并格式化，GDScript 直接显示字符串。
        var settlement = _session.Settlement;
        var account = settlement?.Account ?? _session.Account;
        var life = _session.Life?.State;
        return new()
        {
            ["state"] = _session.State.ToString(),
            ["previous_state"] = _session.PreviousState?.ToString() ?? string.Empty,
            ["seconds"] = DisplaySeconds(),
            ["trading_elapsed"] = GetTradingElapsed(),
            ["end_reason"] = settlement?.EndReason.ToString() ?? string.Empty,
            ["actual_trading_duration"] = settlement?.ActualTradingDuration.TotalSeconds ?? 0.0,
            ["configured_trading_duration"] = _session.ReferenceDuration.TotalSeconds,
            ["life_age"] = (double)(settlement?.LifeAge ?? life?.Age ?? 0m),
            ["life_average"] = life?.HistoricalAverageValue is { } average ? Money(average) : string.Empty,
            ["last_market_price"] = Money(settlement?.LastMarketPrice ?? account.MarketPrice),
            ["is_death"] = settlement?.EndReason is GameEndReason.CausalExhaustion or GameEndReason.NaturalLifespanLimit,
            ["life_debug"] = _lifeSettings.DebugMode && _session.Life is { } simulator ? LifeDebug(simulator) : new ViewData(),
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
    /// <returns>Godot 字典。<c>points</c> 为报价坐标，<c>trades</c> 和 <c>events</c> 分别用于绘制标记及显示历史。</returns>
    /// <remarks>事件与成交按实际交易秒数定位，事件使用触发后公开的价格，事件文案由 GDScript 根据词表键解析。</remarks>
    public ViewData GetChart()
    {
        // 盘中只读取已公开报价。结算使用冻结的数据，只有坐标字段转换为浮点数。
        var trades = _session?.Settlement?.Trades ?? _session?.Trades ?? Array.Empty<TradeRecord>();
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

        var events = new Godot.Collections.Array<ViewData>();
        if (_session?.Life is { } life)
            foreach (var entry in life.Events)
                events.Add(new()
                {
                    ["time"] = entry.Time.TotalSeconds,
                    ["age"] = (double)entry.Age,
                    ["price"] = (double)entry.Price,
                    ["price_text"] = Money(entry.Price),
                    ["name"] = entry.Definition.EventName,
                    ["description"] = entry.Definition.Description
                });
        return new() { ["points"] = chartPoints, ["trades"] = chartTrades, ["events"] = events };
    }

    /// <summary>导出仅供开发验收的当前人生参数。</summary>
    /// <param name="simulator">当前已推进的人生模拟，提供初始配置及动态状态。</param>
    /// <returns>含锚点、潜能、仍生效事件及按当前报价估算余寿的调试快照。</returns>
    private ViewData LifeDebug(HumanSimulator simulator)
    {
        var state = simulator.State;
        var effects = new Godot.Collections.Array<string>();
        foreach (var effect in state.ActiveEffects)
            effects.Add(effect.Source.EventName);

        return new()
        {
            ["seed"] = _marketSeed,
            ["price"] = Money(state.CurrentChaosValue),
            ["base_average"] = Money(simulator.Profile.BaseAverageValue),
            ["base_anchor"] = Money(state.BaseValueAnchor),
            ["anchor"] = Money(state.CurrentValueAnchor),
            ["budget"] = Money(state.RemainingChaosPotential + state.ConsumedChaosPotential),
            ["remaining"] = Money(state.RemainingChaosPotential),
            ["consumed"] = Money(state.ConsumedChaosPotential),
            ["volatility"] = Money(state.CurrentVolatility),
            ["conditional_years"] = (double)(state.RemainingChaosPotential / state.CurrentChaosValue),
            ["effects"] = effects
        };
    }

    /// <summary>尝试成交、记录调试结果，并将报价、阶段或成交变化传给界面。</summary>
    /// <param name="side">按钮请求的买卖方向。</param>
    private void Execute(TradeSide side)
    {
        if (_session is null)
            return;

        var order = _session.TryTrade(side);
        if (order is { } trade)
            Log($"#{trade.Id} {side} qty={trade.Quantity} price={Money(trade.Price)} t={trade.Time.TotalSeconds:F3}s index={trade.MarketIndex}");
        else
            Log($"{side} rejected state={_session.State} index={_session.MarketIndex}");
        PublishChanges();
    }

    /// <summary>同步报价缓存与纵轴观察窗口，并在阶段、报价索引、成交数或显示秒数变化时通知界面。</summary>
    /// <remarks>先同步公开报价并推进纵轴，再在结束时换成结算图数据，最后发出视图更新信号。纵轴平滑沿会话时钟推进。</remarks>
    private void PublishChanges()
    {
        var session = _session!;
        // 时钟每帧推进，界面只在阶段、报价、成交数或显示秒数变化时刷新。
        var stamp = (session.State, session.MarketIndex, session.Trades.Count, DisplaySeconds());
        // 已冻结的结算缓存可能含零价终止点，重复请求直接沿用现有快照。
        if (stamp.State == GameState.Settlement && stamp == _lastView)
            return;

        bool settlementChanged = stamp.State != _lastView.State
            && (stamp.State == GameState.Settlement || _lastView.State == GameState.Settlement);
        if (stamp.MarketIndex != _lastView.Index || settlementChanged)
            _chartPrices = session.PublishedPrices;
        // 纵轴跟随只消费真实公开报价，结算归零点随后放入展示缓存。
        _priceViewport.Advance(_chartPrices, session.TradingElapsed);
        if (stamp == _lastView)
            return;

        if (stamp.State != _lastView.State)
            Log($"state={stamp.State} t={session.TradingElapsed.TotalSeconds:F3}s");
        if (stamp.State == GameState.Settlement)
        {
            SetProcess(false);
            var result = session.Settlement!;
            _chartPrices = result.Prices;
            Log($"settled reason={result.EndReason} age={result.LifeAge:F3} last={Money(result.LastMarketPrice)} final={Money(result.Account.MarketPrice)}");
        }
        _lastView = stamp;
        EmitSignal(SignalName.ViewChanged);
    }

    /// <summary>打包图表的纵轴坐标与精确的成本区间比较结果。</summary>
    /// <param name="averageCost">账户快照中的原始持仓均价。</param>
    /// <returns>供界面绘制的向量，<c>X</c> 和 <c>Y</c> 是以元计的中心价，<c>Z</c> 是用 <see cref="decimal"/> 判定后的成本区间方向。</returns>
    private Vector3 ChartVerticalState(decimal averageCost) => new((float)_priceViewport.RenderCenterPrice,
        (float)_priceViewport.LogicalCenterPrice, _priceViewport.CostRangeSide(averageCost));

    /// <summary>根据当前阶段求界面时钟使用的秒数。</summary>
    /// <returns>倒计时向上取整，交易时间向下取整。暂停沿用暂停前的阶段，其他阶段返回零。</returns>
    private int DisplaySeconds() => (_session!.PreviousState ?? _session.State) switch
    {
        GameState.Countdown => (int)Math.Ceiling(_session.CountdownRemaining.TotalSeconds),
        GameState.Trading => (int)Math.Floor(_session.TradingElapsed.TotalSeconds),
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
    internal string Money(decimal value) => value.ToString($"F{GameSettings!.PriceDecimalPlaces}", CultureInfo.InvariantCulture);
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

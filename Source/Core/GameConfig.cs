using System.Text.Json;

namespace StockPrototype.Core;

/// <summary>定义单局交易的参数和原型默认值，可用 <c>with</c> 创建自定义配置。</summary>
public sealed record GameConfig
{
    private static readonly Lazy<GameConfig> Bundled = new(ReadBundled);

    /// <summary>从项目随程序集打包的 JSON 读取默认值，供没有 Godot 文件系统的调用方使用。</summary>
    public static GameConfig Default => Bundled.Value;

    /// <summary>每局开始时的现金余额，单位为元。</summary>
    public required decimal InitialCapital { get; init; }
    /// <summary>开盘时刻每份资产的报价，单位为元。</summary>
    public required decimal InitialPrice { get; init; }
    /// <summary>账户最多可同时持有的资产份数。</summary>
    public required int MaxPosition { get; init; }
    /// <summary>单次买入或卖出的资产份数。</summary>
    public required int TradeQuantity { get; init; }
    /// <summary>行情准备完成到开盘之间的倒计时长度。</summary>
    public required TimeSpan CountdownDuration { get; init; }
    /// <summary>开盘到结算之间的交易时长。</summary>
    public required TimeSpan TradingDuration { get; init; }
    /// <summary>相邻常规报价之间的时间间隔。尾段可缩短至结算时刻。</summary>
    public required TimeSpan PriceUpdateInterval { get; init; }
    /// <summary>行情允许的每份资产最低报价，单位为元。</summary>
    public required decimal MinimumPrice { get; init; }
    /// <summary>公开报价与界面金额使用的小数位数。</summary>
    public required int PriceDecimalPlaces { get; init; }
    /// <summary>模拟行情的趋势区间、波动幅度及计量间隔。</summary>
    public required MarketSettings Market { get; init; }
    /// <summary>原型固定为零的单笔手续费，成交金额直接计入现金收支。</summary>
    public decimal TransactionFee => 0m;

    /// <summary>检查资金、价格精度、交易份数和时间参数是否可用于初始化一局。</summary>
    /// <exception cref="ArgumentOutOfRangeException">至少一项配置超出有效范围，或多个参数互相冲突。</exception>
    public void Validate()
    {
        if (InitialCapital <= 0m || MinimumPrice <= 0m || InitialPrice < MinimumPrice)
            throw new ArgumentOutOfRangeException(nameof(GameConfig), "Invalid capital or price bounds.");
        if (TradeQuantity <= 0 || TradeQuantity > MaxPosition)
            throw new ArgumentOutOfRangeException(nameof(GameConfig), "Invalid quantity or position limit.");
        if (CountdownDuration <= TimeSpan.Zero || TradingDuration <= TimeSpan.Zero || PriceUpdateInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(GameConfig), "Durations and the price interval must be positive.");
        if (PriceDecimalPlaces is < 0 or > 8 || decimal.Round(MinimumPrice, PriceDecimalPlaces) != MinimumPrice
            || decimal.Round(InitialPrice, PriceDecimalPlaces) != InitialPrice)
            throw new ArgumentOutOfRangeException(nameof(GameConfig), "Prices must fit the configured decimal precision.");
        ArgumentNullException.ThrowIfNull(Market);
        Market.Validate();
    }

    /// <summary>从内嵌 JSON 反序列化交易区段。</summary>
    /// <returns>供独立业务调用方使用的默认交易配置。</returns>
    private static GameConfig ReadBundled()
    {
        using var document = JsonDocument.Parse(ConfigurationJson.ReadBundled());
        return ConfigurationJson.Read<GameConfig>(document.RootElement.GetProperty("game"));
    }
}

/// <summary>定义预生成行情使用的趋势取值、持续时间和逐笔波动幅度。</summary>
public sealed record MarketSettings
{
    /// <summary>趋势取值的下界，以千分比计，包含边界。</summary>
    public required int MinTrendPermille { get; init; }
    /// <summary>趋势取值的上界，以千分比计，包含边界。</summary>
    public required int MaxTrendPermille { get; init; }
    /// <summary>单段趋势最短持续时间，以整秒计，包含边界。</summary>
    public required int MinTrendSeconds { get; init; }
    /// <summary>单段趋势最长持续时间，以整秒计，包含边界。</summary>
    public required int MaxTrendSeconds { get; init; }
    /// <summary>噪声从最低到最高的总幅度，以比例计，并以零为中心。</summary>
    public required decimal NoisePeakToPeak { get; init; }
    /// <summary>生成器中趋势与噪声比例对应的基准时长。</summary>
    public required TimeSpan ReferenceInterval { get; init; }

    /// <summary>检查各边界的顺序，以及生成器所需的正时长。</summary>
    /// <exception cref="ArgumentOutOfRangeException">边界、噪声或时长无效。</exception>
    internal void Validate()
    {
        if (MinTrendPermille > MaxTrendPermille || MaxTrendPermille == int.MaxValue
            || MinTrendSeconds <= 0 || MinTrendSeconds > MaxTrendSeconds || MaxTrendSeconds == int.MaxValue
            || NoisePeakToPeak < 0 || ReferenceInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(MarketSettings), "Invalid market trend or volatility settings.");
    }
}

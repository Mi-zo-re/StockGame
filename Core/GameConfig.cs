namespace StockPrototype.Core;

/// <summary>定义单局交易的参数和原型默认值，可用 <c>with</c> 创建自定义配置。</summary>
public sealed record GameConfig
{
    /// <summary>正式游戏使用的共享默认配置。</summary>
    public static GameConfig Default { get; } = new();

    /// <summary>每局开始时的现金余额，单位为元。</summary>
    public decimal InitialCapital { get; init; } = 1000.00m;
    /// <summary>开盘时刻每份资产的报价，单位为元。</summary>
    public decimal InitialPrice { get; init; } = 50.00m;
    /// <summary>账户最多可同时持有的资产份数。</summary>
    public int MaxPosition { get; init; } = 12;
    /// <summary>单次买入或卖出的资产份数。</summary>
    public int TradeQuantity { get; init; } = 1;
    /// <summary>行情准备完成到开盘之间的倒计时长度。</summary>
    public TimeSpan CountdownDuration { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>开盘到结算之间的交易时长。</summary>
    public TimeSpan TradingDuration { get; init; } = TimeSpan.FromSeconds(180);
    /// <summary>相邻常规报价之间的时间间隔。尾段可缩短至结算时刻。</summary>
    public TimeSpan PriceUpdateInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    /// <summary>行情允许的每份资产最低报价，单位为元。</summary>
    public decimal MinimumPrice { get; init; } = 1.00m;
    /// <summary>公开报价与界面金额使用的小数位数。</summary>
    public int PriceDecimalPlaces { get; init; } = 2;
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
    }
}

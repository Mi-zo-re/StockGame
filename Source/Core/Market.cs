namespace StockPrototype.Core;

/// <summary>时间序列中的一笔单份资产报价。</summary>
/// <param name="Time">自开盘起经过的时间，开盘报价为零。</param>
/// <param name="Price">已按配置精度舍入的单份报价，单位为元。</param>
public readonly record struct PricePoint(TimeSpan Time, decimal Price);

/// <summary>单轮交易读取的公开行情。由行情来源自行决定如何生成及推进。</summary>
internal interface IRoundMarket
{
    /// <summary>最近正价的零基索引。</summary>
    int Index { get; }
    /// <summary>最近公开的可交易报价。</summary>
    decimal Price { get; }
    /// <summary>截至最近报价的公开行情副本。</summary>
    IReadOnlyList<PricePoint> Published { get; }
    /// <summary>推进至指定绝对交易时间，按逻辑顺序公开已到期报价。</summary>
    /// <param name="elapsed">自开盘起经过的游戏时间。</param>
    void Advance(TimeSpan elapsed);
}

/// <summary>生成旧固定时长模式的完整报价序列，供兼容调用方及交易回归测试使用。</summary>
public static class PriceGenerator
{
    /// <summary>根据交易配置和随机种子生成可重现的完整行情。</summary>
    /// <param name="config">提供初始价、价格精度、最低价、报价间隔及截止时间。</param>
    /// <param name="seed">随机种子。相同配置与种子会生成相同的序列。</param>
    /// <returns>按时间升序排列的只读报价序列，包含开盘和结算时刻。</returns>
    /// <exception cref="ArgumentOutOfRangeException">交易配置超出有效范围。</exception>
    public static IReadOnlyList<PricePoint> Generate(GameConfig config, int seed)
    {
        config.Validate();
        var settings = config.Market;
        var random = new Random(seed);
        var points = new List<PricePoint> { new(TimeSpan.Zero, config.InitialPrice) };
        decimal price = config.InitialPrice;
        decimal trend = 0m;
        var time = TimeSpan.Zero;
        var trendEnd = TimeSpan.Zero;

        while (time < config.TradingDuration)
        {
            var remaining = config.TradingDuration - time;
            // 最后一段允许短于更新间隔，使最终报价恰好落在结算时刻。
            var step = remaining < config.PriceUpdateInterval ? remaining : config.PriceUpdateInterval;
            if (time >= trendEnd)
            {
                trend = random.Next(settings.MinTrendPermille, settings.MaxTrendPermille + 1) / 1000m;
                trendEnd = time + TimeSpan.FromSeconds(random.Next(settings.MinTrendSeconds, settings.MaxTrendSeconds + 1));
            }

            // 按基准时长缩放趋势与噪声。内部保留未舍入的价格，微小波动可以积累到后续报价。
            decimal noise = ((decimal)random.NextDouble() - 0.5m) * settings.NoisePeakToPeak;
            decimal intervalRatio = (decimal)step.Ticks / settings.ReferenceInterval.Ticks;
            price = Math.Max(config.MinimumPrice, price * (1m + (trend + noise) * intervalRatio));
            time += step;
            points.Add(new(time, decimal.Round(price, config.PriceDecimalPlaces, MidpointRounding.AwayFromZero)));
        }

        return points.AsReadOnly();
    }
}

/// <summary>持有已生成的行情序列，并随交易时间推进逐步公开报价。</summary>
internal sealed class MarketSimulator : IRoundMarket
{
    private readonly PricePoint[] _points;

    /// <summary>复制并校验本局行情，公开第一条开盘报价。</summary>
    /// <param name="config">用于校验开盘价、交易时长及报价精度和下限的配置。</param>
    /// <param name="prices">完整的报价序列，时间戳应严格递增。</param>
    /// <exception cref="ArgumentException">序列缺少有效的开盘或截止报价，或包含无效的时间戳或价格。</exception>
    public MarketSimulator(GameConfig config, IReadOnlyList<PricePoint> prices)
    {
        _points = prices.ToArray();
        if (_points.Length < 2 || _points[0] != new PricePoint(TimeSpan.Zero, config.InitialPrice)
            || _points[^1].Time != config.TradingDuration)
            throw new ArgumentException("The market must start at the initial price and span the trading duration.", nameof(prices));

        for (int i = 1; i < _points.Length; i++)
        {
            var point = _points[i];
            if (point.Time <= _points[i - 1].Time || point.Price < config.MinimumPrice
                || decimal.Round(point.Price, config.PriceDecimalPlaces) != point.Price)
                throw new ArgumentException("The market requires increasing timestamps and valid prices.", nameof(prices));
        }
    }

    /// <summary>最近公开报价在完整序列中的零基索引。</summary>
    public int Index { get; private set; }
    /// <summary>最近公开的单份资产报价，供成交和估值使用。</summary>
    public decimal Price => _points[Index].Price;
    /// <summary>截至当前索引的只读行情副本，供界面和结算快照使用。</summary>
    public IReadOnlyList<PricePoint> Published => Array.AsReadOnly(_points[..(Index + 1)]);

    /// <summary>前进至给定时间点，公开此前尚未公开的所有到时行情。</summary>
    /// <param name="elapsed">自开盘起经过的时间。比当前报价更早的时间不会回退索引。</param>
    public void Advance(TimeSpan elapsed)
    {
        // 一帧可以跨过多个报价时间点，循环一直推进到最近一笔到期报价。
        while (Index + 1 < _points.Length && _points[Index + 1].Time <= elapsed)
            Index++;
    }
}

namespace StockPrototype.Core;

/// <summary>已生成的人类初始配置，独立于每次交易的行情和账户。</summary>
/// <param name="HumanId">由生成种子和生成序号组成的人类编号。</param>
/// <param name="Name">供界面显示的临时标识。</param>
/// <param name="InitialValue">以元计的开盘输入价格。</param>
/// <param name="BaseFloorValue">以元计的基础价值锚点下限。</param>
/// <param name="BaseCeilingValue">以元计的基础价值锚点上限。</param>
/// <param name="BaseAverageValue">以元计的长期基础价值，先乘年龄趋势倍率再夹取锚点。</param>
/// <param name="TotalChaosPotential">出生时的有限潜能预算，按价值乘经过的年龄消耗。</param>
/// <param name="HumanSeed">派生行情噪声、事件调度和事件抽取随机流的种子。</param>
internal sealed record HumanProfile(string HumanId, string Name, decimal InitialValue,
    decimal BaseFloorValue, decimal BaseCeilingValue, decimal BaseAverageValue, int TotalChaosPotential, int HumanSeed);

/// <summary>定义每池候选数量及实验属性的闭区间。</summary>
internal sealed record HumanGenerationSettings
{
    /// <summary>每次进入筛选或刷新时生成的人数。</summary>
    public required int CandidateCount { get; init; }
    /// <summary>地板价生成下界，交易最低价更高时采用交易最低价。</summary>
    public required decimal MinFloorValue { get; init; }
    /// <summary>地板价生成上界。</summary>
    public required decimal MaxFloorValue { get; init; }
    /// <summary>初始价值生成下界。</summary>
    public required decimal MinInitialValue { get; init; }
    /// <summary>初始价值生成上界。</summary>
    public required decimal MaxInitialValue { get; init; }
    /// <summary>最高价生成下界。</summary>
    public required decimal MinCeilingValue { get; init; }
    /// <summary>最高价生成上界。</summary>
    public required decimal MaxCeilingValue { get; init; }
    /// <summary>混沌潜能总量生成下界。</summary>
    public required int MinChaosPotential { get; init; }
    /// <summary>混沌潜能总量生成上界。</summary>
    public required int MaxChaosPotential { get; init; }

    /// <summary>检查生成区间、数量及价格精度与有效交易配置兼容。</summary>
    /// <param name="game">已校验的交易配置，提供最低价及小数位数。</param>
    /// <remarks>最低寿命的预算约束由 <see cref="LifeSimulationConfig.Validate"/> 结合人生价格上限检查。</remarks>
    /// <exception cref="ArgumentOutOfRangeException">候选数量、潜能范围、价格范围或精度无效。</exception>
    public void Validate(GameConfig game)
    {
        if (CandidateCount <= 0 || MinChaosPotential <= 0 || MaxChaosPotential < MinChaosPotential)
            throw new ArgumentOutOfRangeException(nameof(HumanGenerationSettings), "Candidate count and chaos potential bounds must be positive.");
        if (MinFloorValue < 0m || Math.Max(MinFloorValue, game.MinimumPrice) > MaxFloorValue
            || MaxFloorValue >= MinInitialValue || MinInitialValue > MaxInitialValue
            || MaxInitialValue >= MinCeilingValue || MinCeilingValue > MaxCeilingValue)
            throw new ArgumentOutOfRangeException(nameof(HumanGenerationSettings), "Expected ordered floor, initial and ceiling ranges above the market minimum.");

        foreach (decimal bound in new[] { MinFloorValue, MaxFloorValue, MinInitialValue, MaxInitialValue, MinCeilingValue, MaxCeilingValue })
            if (decimal.Round(bound, game.PriceDecimalPlaces) != bound)
                throw new ArgumentOutOfRangeException(nameof(HumanGenerationSettings), "Human value bounds must fit the configured price precision.");
    }
}

/// <summary>使用单个可复现的随机序列生成同一 Run 的候选池，每次生成推进序列和编号。</summary>
/// <param name="settings">已校验的候选生成配置。</param>
/// <param name="game">提供系统最低价及价格精度的交易配置。</param>
/// <param name="seed">Run 的生成种子，用于随机抽样和候选编号。</param>
internal sealed class HumanGenerator(HumanGenerationSettings settings, GameConfig game, int seed)
{
    private readonly Random _random = new(seed);
    private long _generated;

    /// <summary>按指定人数生成一个新候选池。调用者须先校验生成设置和交易配置。</summary>
    /// <param name="count">要生成的正整数人数。</param>
    /// <returns>独立只读候选列表。后续刷新不会修改已有候选。</returns>
    /// <exception cref="ArgumentOutOfRangeException">人数小于一。</exception>
    public IReadOnlyList<HumanProfile> Generate(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var candidates = new HumanProfile[count];
        decimal tick = 1m;
        for (int i = 0; i < game.PriceDecimalPlaces; i++)
            tick /= 10m;

        for (int i = 0; i < count; i++)
        {
            decimal floor = PriceBetween(Math.Max(settings.MinFloorValue, game.MinimumPrice), settings.MaxFloorValue);
            decimal ceiling = PriceBetween(settings.MinCeilingValue, settings.MaxCeilingValue);
            decimal initial = PriceBetween(settings.MinInitialValue, settings.MaxInitialValue);
            // 两侧各留一个报价单位，保证舍入后的基础均价仍位于基础区间内部。
            decimal average = PriceBetween(floor + tick, ceiling - tick);
            int chaos = (int)_random.NextInt64(settings.MinChaosPotential, (long)settings.MaxChaosPotential + 1);
            string name = FormattableString.Invariant($"H-{++_generated:D4}");
            string id = FormattableString.Invariant($"{seed:X8}-{name}");
            candidates[i] = new(id, name, initial, floor, ceiling, average, chaos, _random.Next());
        }

        return Array.AsReadOnly(candidates);
    }

    /// <summary>在指定价格区间内取样，并按交易精度舍入。</summary>
    /// <param name="minimum">可表示的价格下界。</param>
    /// <param name="maximum">可表示且大于等于下界的价格上界。</param>
    /// <returns>落入区间的十进制价格。</returns>
    private decimal PriceBetween(decimal minimum, decimal maximum) =>
        decimal.Round(minimum + (maximum - minimum) * (decimal)_random.NextDouble(), game.PriceDecimalPlaces);
}

using System.Text.Json;

namespace StockPrototype.Core;

/// <summary>包含两个端点的实验配置区间。用途决定单位，可为年龄或倍率修正。</summary>
/// <param name="Min">包含在区间中的下界。</param>
/// <param name="Max">包含在区间中的上界。</param>
internal sealed record LifeRange(decimal Min, decimal Max);

/// <summary>以实际年龄为输入的国家趋势关键点。</summary>
/// <param name="Age">自出生起的模拟年龄。</param>
/// <param name="Multiplier">对应年龄的基础锚点倍率。</param>
internal sealed record AgeTrendPoint(decimal Age, decimal Multiplier);

/// <summary>配置化的人生事件。文案字段保存本地化键，冲击及修正为比例。</summary>
/// <param name="EventId">用于查重和标识效果的稳定编号。</param>
/// <param name="EventName">事件名称的本地化键。</param>
/// <param name="Description">事件说明的本地化键。</param>
/// <param name="MinimumAge">适龄下界，包含端点。</param>
/// <param name="MaximumAge">适龄上界，包含端点。</param>
/// <param name="BaseWeight">通过年龄与重复规则筛选后参与抽取的正权重。</param>
/// <param name="AllowRepeat">是否允许同一人生多次触发。</param>
/// <param name="InstantValueShock">按当前市场价值相乘的一次性冲击比例。</param>
/// <param name="AnchorModifier">持续期间叠加的锚点修正比例。</param>
/// <param name="VolatilityModifier">持续期间叠加的波动修正比例。</param>
/// <param name="EffectDurationYears">持续效果有效年数。零用于纯瞬时事件。</param>
internal sealed record LifeEventDefinition(string EventId, string EventName, string Description,
    decimal MinimumAge, decimal MaximumAge, int BaseWeight, bool AllowRepeat, decimal InstantValueShock,
    decimal AnchorModifier, decimal VolatilityModifier, decimal EffectDurationYears);

/// <summary>定义独立于 Godot 的人生模拟时序、价格约束、趋势和事件池。</summary>
internal sealed record LifeSimulationConfig
{
    /// <summary>现实中每个模拟年所需的秒数。</summary>
    public required decimal SecondsPerYear { get; init; }
    /// <summary>两个正常公开报价之间的游戏时长。</summary>
    public required TimeSpan PriceUpdateInterval { get; init; }
    /// <summary>由生成预算保证的最低存活年龄。</summary>
    public required decimal MinimumLifespan { get; init; }
    /// <summary>到达后自然寿终的最高年龄。</summary>
    public required decimal MaximumLifespan { get; init; }
    /// <summary>活着时允许的最低价值。还需满足交易配置最低价。</summary>
    public required decimal MinimumLiveValue { get; init; }
    /// <summary>活着时允许的最高价值，用于数值保护和最低寿命预算检查。</summary>
    public required decimal SafetyMaximumValue { get; init; }
    /// <summary>每平方根模拟年的基础波动金额。</summary>
    public required decimal BaseVolatility { get; init; }
    /// <summary>每模拟年的均值回归强度，实际报价步的回归比例最高为一。</summary>
    public required decimal MeanReversionStrength { get; init; }
    /// <summary>首次计划事件的年龄区间。</summary>
    public required LifeRange InitialEventAgeRange { get; init; }
    /// <summary>两次计划事件检查之间的模拟年数区间。</summary>
    public required LifeRange EventIntervalRange { get; init; }
    /// <summary>所有锚点修正加总后的夹取区间。</summary>
    public required LifeRange AnchorModifierLimits { get; init; }
    /// <summary>所有波动修正加总后的夹取区间。</summary>
    public required LifeRange VolatilityModifierLimits { get; init; }
    /// <summary>按实际年龄排列的国家趋势模板。</summary>
    public required IReadOnlyList<AgeTrendPoint> CountryTrend { get; init; }
    /// <summary>按配置顺序参与权重抽取的事件定义。</summary>
    public required IReadOnlyList<LifeEventDefinition> EventPool { get; init; }
    /// <summary>是否允许在游戏中显示开发调试数据。</summary>
    public required bool DebugMode { get; init; }

    /// <summary>每模拟年的时钟刻度数，供确定性年龄换算使用。</summary>
    public decimal TicksPerYear => SecondsPerYear * TimeSpan.TicksPerSecond;
    /// <summary>最高寿命折算出的交易时长上限，向上取整到时钟刻度。</summary>
    public TimeSpan ReferenceDuration => TimeSpan.FromTicks(decimal.ToInt64(decimal.Ceiling(MaximumLifespan * TicksPerYear)));
    /// <summary>即使以安全最高价值度过最低年龄也足够的初始预算。</summary>
    public decimal MinimumBudget => MinimumLifespan * SafetyMaximumValue;

    /// <summary>从与正式游戏共用的内嵌 JSON 读取独立测试和统计所需的默认设置。</summary>
    /// <returns>还需与交易配置共同校验的模拟配置。</returns>
    internal static LifeSimulationConfig ReadBundled()
    {
        using var document = JsonDocument.Parse(ConfigurationJson.ReadBundled(ConfigurationJson.LifeResourceName));
        return ConfigurationJson.Read<LifeSimulationConfig>(document.RootElement);
    }

    /// <summary>检查模拟配置及最低寿命保证，启动时可同时传入候选生成区间。</summary>
    /// <param name="game">已验证的交易配置，提供价格下限与精度。</param>
    /// <param name="generation">应用启动时的候选配置，用于验证任一候选的初值及最低寿命预算。离线输入固定人类时可省略。</param>
    /// <exception cref="ArgumentException">时序、价格、候选区间、趋势或事件定义无效。</exception>
    /// <exception cref="OverflowException">时钟或预算换算超过数值类型范围。</exception>
    public void Validate(GameConfig game, HumanGenerationSettings? generation = null)
    {
        if (SecondsPerYear <= 0m || TicksPerYear < 1m || PriceUpdateInterval <= TimeSpan.Zero
            || MinimumLifespan < 0m || MaximumLifespan <= 0m || MaximumLifespan < MinimumLifespan)
            throw new ArgumentException("Life simulation time settings must be positive and age bounds ordered.");
        // 启动时就检验最高寿命能否转换为 TimeSpan。
        _ = ReferenceDuration;

        decimal minimum = Math.Max(game.MinimumPrice, MinimumLiveValue);
        if (MinimumLiveValue <= 0m || SafetyMaximumValue < minimum
            || decimal.Round(minimum, game.PriceDecimalPlaces) != minimum
            || decimal.Round(SafetyMaximumValue, game.PriceDecimalPlaces) != SafetyMaximumValue
            || BaseVolatility < 0m || MeanReversionStrength < 0m)
            throw new ArgumentException("Invalid life value bounds, precision, volatility or mean reversion.");
        if (generation is not null && (generation.MinInitialValue < minimum
            || generation.MaxInitialValue > SafetyMaximumValue || generation.MinChaosPotential < MinimumBudget))
            throw new ArgumentException($"Human generation must stay within live bounds and provide at least {MinimumBudget} chaos potential.");

        ValidateRange(InitialEventAgeRange, 0m);
        ValidateRange(EventIntervalRange, 0m);
        if (EventIntervalRange.Min == 0m)
            throw new ArgumentException("The event interval must be positive.");
        ValidateRange(AnchorModifierLimits, -1m);
        ValidateRange(VolatilityModifierLimits, -1m);
        if (AnchorModifierLimits.Min > 0m || AnchorModifierLimits.Max < 0m
            || VolatilityModifierLimits.Min > 0m || VolatilityModifierLimits.Max < 0m)
            throw new ArgumentException("Modifier ranges must include zero.");
        ArgumentNullException.ThrowIfNull(CountryTrend);
        if (CountryTrend.Count == 0 || CountryTrend[0]?.Age != 0m)
            throw new ArgumentException("Country trend must start at age zero.");
        decimal previous = -1m;
        foreach (var point in CountryTrend)
        {
            if (point is null || point.Age <= previous || point.Multiplier <= 0m)
                throw new ArgumentException("Country trend ages must increase and have positive multipliers.");
            previous = point.Age;
        }

        ArgumentNullException.ThrowIfNull(EventPool);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in EventPool)
            if (entry is null || string.IsNullOrWhiteSpace(entry.EventId) || !ids.Add(entry.EventId)
                || string.IsNullOrWhiteSpace(entry.EventName) || string.IsNullOrWhiteSpace(entry.Description)
                || entry.MinimumAge < 0m || entry.MaximumAge < entry.MinimumAge || entry.BaseWeight <= 0
                || entry.InstantValueShock < -1m || entry.EffectDurationYears < 0m
                || (entry.EffectDurationYears == 0m && (entry.AnchorModifier != 0m || entry.VolatilityModifier != 0m)))
                throw new ArgumentException("Invalid or duplicate life event definition.");
    }

    /// <summary>按实际年龄对相邻关键点插值，最后一个关键点之后沿用该倍率。</summary>
    /// <param name="age">当前年龄，调用方使用非负值。</param>
    /// <returns>供基础价值锚点使用的倍率。</returns>
    public decimal TrendAt(decimal age)
    {
        var left = CountryTrend[0];
        for (int i = 1; i < CountryTrend.Count; i++)
        {
            var right = CountryTrend[i];
            if (age <= right.Age)
                return left.Multiplier + (right.Multiplier - left.Multiplier) * (age - left.Age) / (right.Age - left.Age);
            left = right;
        }
        return left.Multiplier;
    }

    /// <summary>检查指定范围的端点顺序和允许下界。</summary>
    /// <param name="range">要检查的年龄或修正值范围。</param>
    /// <param name="minimum">端点可用的最小值。</param>
    private static void ValidateRange(LifeRange range, decimal minimum)
    {
        if (range is null || range.Min < minimum || range.Max < range.Min)
            throw new ArgumentException("Invalid life simulation range.");
    }
}

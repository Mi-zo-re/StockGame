using System.Text;
using System.Text.Json;
using StockPrototype.Core;

/// <summary>用生产模拟器运行可复现的离线分组对照，输出可直接纳入项目文档的 Markdown 表格。</summary>
internal static class LifeStatistics
{
    /// <summary>从独立工具入口读取正式配置，按相同的样本种子运行七组对照并输出结果。</summary>
    public static void Print()
    {
        const int samples = 128;
        const int seed = 1101;
        Console.OutputEncoding = Encoding.UTF8;
        var game = GameConfig.Default;
        var config = LifeSimulationConfig.ReadBundled();
        var generation = ReadGeneration();
        config.Validate(game, generation);
        var humans = new HumanGenerator(generation, game, seed).Generate(samples);
        var groups = new (string Name, LifeSimulationConfig Config, Func<HumanProfile, HumanProfile> Profile)[]
        {
            ("默认", config, human => human),
            ("低基础均价", config, human => human with
                { BaseAverageValue = human.BaseFloorValue + 0.25m * (human.BaseCeilingValue - human.BaseFloorValue) }),
            ("高基础均价", config, human => human with
                { BaseAverageValue = human.BaseFloorValue + 0.75m * (human.BaseCeilingValue - human.BaseFloorValue) }),
            ("低潜能", config, human => human with { TotalChaosPotential = generation.MinChaosPotential }),
            ("高潜能", config, human => human with { TotalChaosPotential = generation.MaxChaosPotential }),
            ("双倍基础波动", config with { BaseVolatility = 2m * config.BaseVolatility }, human => human),
            ("关闭事件", config with { EventPool = Array.Empty<LifeEventDefinition>() }, human => human)
        };

        Console.WriteLine($"用候选发生器种子 {seed} 生成 {samples} 名候选，每组复用同一批人类种子，共 {groups.Length * samples} 次模拟。");
        Console.WriteLine();
        Console.WriteLine("| 对照组 | 平均 / 中位寿命（岁） | 寿命范围（岁） | 耗竭 / 寿终 | 实际均价（元） | 最高价（元） | 最大回撤 | 平均事件数 | 时长最短 / P50 / P90 / 最长（秒） |");
        Console.WriteLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var group in groups)
        {
            var results = humans.Select(human => Run(group.Profile(human), group.Config, game)).ToArray();
            var ages = results.Select(result => result.Age).Order().ToArray();
            var times = results.Select(result => result.Time).Order().ToArray();
            int exhaustion = results.Count(result => result.Cause == GameEndReason.CausalExhaustion);
            var output = FormattableString.Invariant(
                $"| {group.Name} | {ages.Average():F2} / {Median(ages):F2} | {ages[0]:F2}–{ages[^1]:F2} | {(decimal)exhaustion / samples:P1} / {(decimal)(samples - exhaustion) / samples:P1} | {results.Average(result => result.Average):F2} | {results.Max(result => result.High):F2} | {results.Max(result => result.Drawdown):P1} | {(decimal)results.Sum(result => result.EventCount) / samples:F2} | {times[0]:F2} / {Median(times):F2} / {times[(int)Math.Ceiling(samples * 0.9) - 1]:F2} / {times[^1]:F2} |");
            Console.WriteLine(output.Replace(" %", "%", StringComparison.Ordinal));
        }
    }

    /// <summary>按指定人类种子生成并输出一份含起点、每笔报价、事件和死亡记录的 JSON。</summary>
    /// <param name="seed">用于生成基础属性，并直接设为本次模拟的人类种子。</param>
    public static void PrintTrace(int seed)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var config = LifeSimulationConfig.ReadBundled();
        var game = GameConfig.Default;
        var human = new HumanGenerator(ReadGeneration(), game, seed).Generate(1)[0] with { HumanSeed = seed };
        var life = new HumanSimulator(human, config, game);
        life.Advance(config.ReferenceDuration);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Human = human,
            life.State.LifeHistory,
            life.State.ConsumedChaosPotential,
            life.State.HistoricalAverageValue
        }, new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        }));
    }

    /// <summary>读取与游戏共用的人类生成配置。</summary>
    /// <returns>内嵌的候选生成区间。</returns>
    private static HumanGenerationSettings ReadGeneration()
    {
        using var document = JsonDocument.Parse(ConfigurationJson.ReadBundled(ConfigurationJson.HumanResourceName));
        return ConfigurationJson.Read<HumanGenerationSettings>(document.RootElement.GetProperty("generation"));
    }

    /// <summary>用相同生产逻辑加速推进至配置公开上限并提取统计数据。</summary>
    /// <param name="human">本组变体输入的人类。</param>
    /// <param name="config">本组的模拟设置。</param>
    /// <param name="game">提供价格下限和精度的交易设置。</param>
    /// <returns>生涯统计值。峰值及回撤只使用真实正价。</returns>
    private static (decimal Age, decimal Time, decimal Average, decimal High, decimal Drawdown, int EventCount, GameEndReason Cause)
        Run(HumanProfile human, LifeSimulationConfig config, GameConfig game)
    {
        var life = new HumanSimulator(human, config, game);
        life.Advance(config.ReferenceDuration);
        var state = life.State;
        if (state is not { DeathTime: { } end, DeathCause: { } cause, HistoricalAverageValue: { } average })
            throw new InvalidOperationException("Life must end by the public reference duration.");

        decimal peak = human.InitialValue;
        decimal drawdown = 0m;
        foreach (var point in life.Published)
        {
            peak = Math.Max(peak, point.Price);
            drawdown = Math.Max(drawdown, 1m - point.Price / peak);
        }
        decimal seconds = end.Ticks / (decimal)TimeSpan.TicksPerSecond;
        return (state.Age, seconds, average, peak, drawdown, life.Events.Count, cause);
    }

    /// <summary>计算排序后样本的中位数，偶数样本取中间两个值的均值。</summary>
    /// <param name="sorted">按升序排列的非空样本。</param>
    /// <returns>样本中位数。</returns>
    private static decimal Median(decimal[] sorted) => (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2m;
}

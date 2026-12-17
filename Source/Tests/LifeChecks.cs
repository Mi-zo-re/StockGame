using StockPrototype.Core;

/// <summary>用生产模拟器和确定性时钟验证 P1.1 人生、事件和交易结算。</summary>
internal static class LifeChecks
{
    /// <summary>核对年龄零、恒价积分和非整步死亡。以两个不同报价间隔重复同一实验。</summary>
    public static void Integral()
    {
        foreach (var interval in new[] { TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(0.73) })
        {
            var config = Fixed() with { PriceUpdateInterval = interval };
            var life = Make(Profile(), config);
            var state = life.State;
            Require(state.Age == 0m && state.IsAlive && life.Price == 50m && state.CurrentValueAnchor == 50m
                && state.RemainingChaosPotential == 4000m && state.ConsumedChaosPotential == 0m
                && state.HistoricalAverageValue is null && state.ActiveEffects.Count == 0
                && state.LifeHistory.Count == 1 && life.Events.Count == 0 && life.Published.Count == 1,
                "Age zero must publish the initial value without advancing life.");
            life.Advance(TimeSpan.FromSeconds(22.5));
            Require(state.Age == 10m && state.ConsumedChaosPotential == 500m && state.RemainingChaosPotential == 3500m, "Age ten integral.");
            life.Advance(TimeSpan.FromSeconds(90));
            Require(state.Age == 40m && state.ConsumedChaosPotential == 2000m && state.RemainingChaosPotential == 2000m, "Age forty integral.");
            life.Advance(TimeSpan.FromSeconds(180));
            Require(state.DeathCause == GameEndReason.CausalExhaustion && state.Age == 80m
                && state.RemainingChaosPotential == 0m && state.HistoricalAverageValue == 50m
                && state.DeathTime == TimeSpan.FromSeconds(180), "Exhaustion at exactly eighty in either cadence.");
            Require(life.Published[^1].Time < state.DeathTime && life.Price == 50m, "Death does not publish a tradable quote.");
        }

        var fractional = Make(Profile(budget: 813), Fixed());
        fractional.Advance(TimeSpan.FromSeconds(37));
        Require(fractional.State.Age == 16.26m && fractional.State.DeathTime == TimeSpan.FromSeconds(36.585)
            && fractional.State.LifeHistory[^1].RemainingPotential == 0m, "A partial interval ends at the exact affordable age.");
    }

    /// <summary>验证高价更快耗尽有限预算，并检查最高寿命和最低寿命预算约束。</summary>
    public static void Lifespan()
    {
        var config = Fixed();
        var low = Make(Profile(25m), config);
        var middle = Make(Profile(), config);
        var high = Make(Profile(100m), config);
        foreach (var life in new[] { low, middle, high })
            life.Advance(config.ReferenceDuration);

        Require(low.State.Age == 120m && low.State.RemainingChaosPotential == 1000m
            && low.State.DeathCause == GameEndReason.NaturalLifespanLimit, "The independent lifespan cap ends low-value life.");
        Require(middle.State.Age == 80m && high.State.Age == 40m, "Higher prices consume the same budget faster.");
        try
        {
            _ = Make(Profile(budget: 799), config);
        }
        catch (ArgumentException)
        {
            return;
        }
        throw new InvalidOperationException("A budget below safety maximum times minimum age must fail validation.");
    }

    /// <summary>验证年龄插值、基础均价作用、波动和独立价格上下限。</summary>
    public static void Valuation()
    {
        var defaults = LifeSimulationConfig.ReadBundled();
        Require(defaults.TrendAt(10m) == 0.725m && defaults.TrendAt(50m) == 1.25m
            && defaults.TrendAt(130m) == 0.30m, "Country trend interpolates against actual age.");
        var anchored = Fixed() with { PriceUpdateInterval = TimeSpan.FromSeconds(2.25), MeanReversionStrength = 1m,
            CountryTrend = defaults.CountryTrend };
        var low = Make(Profile() with { BaseAverageValue = 40m }, anchored);
        var high = Make(Profile() with { BaseAverageValue = 70m }, anchored);
        low.Advance(anchored.PriceUpdateInterval);
        high.Advance(anchored.PriceUpdateInterval);
        Require(low.Price == 24.50m && high.Price == 42.88m && high.State.BaseValueAnchor == 42.875m,
            "Distinct base averages drive mean reversion through the same country trend.");

        var noise = Make(Profile(), Fixed() with { BaseVolatility = defaults.BaseVolatility });
        noise.Advance(TimeSpan.FromSeconds(3));
        Require(noise.Published.Any(point => point.Price != 50m), "Noise moves prices without an event.");
        var config = EventFixture();
        var rising = Make(Profile(), config with { EventPool = new[] { Event("rise", 1m, 1m, shock: 6m) } });
        var falling = Make(Profile(), config with { EventPool = new[] { Event("fall", 1m, 1m, shock: -1m) } });
        rising.Advance(TimeSpan.FromSeconds(1));
        falling.Advance(TimeSpan.FromSeconds(1));
        Require(rising.Price == config.SafetyMaximumValue && rising.Price > rising.Profile.BaseCeilingValue
            && falling.Price == config.MinimumLiveValue && falling.Price < falling.Profile.BaseFloorValue,
            "Price can break base bounds, while system safety bounds still apply.");
    }

    /// <summary>验证适龄筛选、一次性冲击、同类效果叠加、到期、重复规则及先死后事件的时序。</summary>
    public static void Events()
    {
        var config = EventFixture() with
        {
            MaximumLifespan = 6m,
            AnchorModifierLimits = new(-0.5m, 0.4m),
            EventPool = new[]
            {
                Event("once", 1m, 6m, shock: 0.1m, anchor: 0.3m, volatility: 0.2m, duration: 2m),
                Event("repeat", 2m, 3m, anchor: 0.2m, volatility: -0.3m, duration: 1m, repeat: true),
                Event("too-late", 6m, 6m, shock: 5m)
            }
        };
        var life = Make(Profile(), config);
        life.Advance(TimeSpan.FromSeconds(1));
        Require(life.Events.Single().Definition.EventId == "once" && life.Price == 55m
            && life.State.ActiveEffects.Count == 1 && life.State.CurrentValueAnchor == 65m, "Only the eligible event fires; its shock applies once.");
        life.Advance(TimeSpan.FromSeconds(2));
        Require(life.Events[^1].Definition.EventId == "repeat" && life.State.ActiveEffects.Count == 2
            && life.State.CurrentValueAnchor == 70m && life.Price == 55m, "Effects stack with caps without replaying the shock.");
        life.Advance(TimeSpan.FromSeconds(3));
        Require(life.Events.Count == 3 && life.Events[^1].Definition.EventId == "repeat" && life.State.ActiveEffects.Count == 1
            && life.State.CurrentValueAnchor == 60m, "Repeatable events fire again and older effects expire at their deadline.");
        life.Advance(TimeSpan.FromSeconds(5));
        Require(life.State.ActiveEffects.Count == 0 && life.State.CurrentValueAnchor == 50m && life.Events.Count == 3
            && life.Published.Count == 6, "Empty eligible sets still advance the market.");
        life.Advance(TimeSpan.FromSeconds(6));
        life.Advance(TimeSpan.FromSeconds(50));
        Require(!life.State.IsAlive && life.Events.Count == 3 && life.Published.Count == 6
            && life.State.LifeHistory.Count == 7 && life.State.DeathCause == GameEndReason.NaturalLifespanLimit,
            "At a simultaneous event deadline, death takes priority and freezes the history.");

        var varying = EventFixture() with
        {
            BaseVolatility = 2m,
            EventPool = new[] { Event("quiet", 1m, 1m, volatility: -0.5m, duration: 2m) }
        };
        var quiet = Make(Profile(), varying);
        quiet.Advance(TimeSpan.FromSeconds(1));
        Require(quiet.State.CurrentVolatility == 1m, "Volatility modifiers scale base noise.");
        quiet.Advance(TimeSpan.FromSeconds(3));
        Require(quiet.State.CurrentVolatility == 2m, "Volatility returns to baseline on expiration.");
    }

    /// <summary>用固定的种子集合验证权重抽取显著偏向更高权重的适龄事件。</summary>
    public static void Weights()
    {
        var config = EventFixture() with
        {
            EventPool = new[] { Event("rare", 1m, 1m, weight: 1), Event("common", 1m, 1m, weight: 9) }
        };
        int common = 0;
        for (int seed = 0; seed < 256; seed++)
        {
            var life = Make(Profile(seed: seed), config);
            life.Advance(TimeSpan.FromSeconds(1));
            if (life.Events.Single().Definition.EventId == "common")
                common++;
        }
        Require(common is >= 200 and <= 250, $"Weighted event appeared {common}/256 times.");
    }

    /// <summary>用一次长步、密集帧及含暂停和下单的会话复现同一个人生。</summary>
    public static void Determinism()
    {
        var config = LifeSimulationConfig.ReadBundled();
        var profile = Profile(seed: 149);
        var direct = Make(profile, config);
        var incremental = Make(profile, config);
        direct.Advance(config.ReferenceDuration);
        for (var tick = TimeSpan.Zero; incremental.State.IsAlive && tick <= config.ReferenceDuration + TimeSpan.FromSeconds(1);
             tick += TimeSpan.FromMilliseconds(17))
            incremental.Advance(tick);
        Require(direct.Published.SequenceEqual(incremental.Published) && direct.Events.SequenceEqual(incremental.Events)
            && direct.State.LifeHistory.SequenceEqual(incremental.State.LifeHistory), "Frame cadence must not change a human timeline.");

        var time = TimeSpan.Zero;
        var game = GameConfig.Default;
        var session = new GameSession(game, () => time, profile, config);
        session.Start(profile.HumanSeed);
        time += game.CountdownDuration;
        session.Advance();
        time += TimeSpan.FromMilliseconds(433);
        Require(session.TryTrade(TradeSide.Buy) is not null && session.RequestPause(), "Trade and pause at a partial quote step.");
        var state = session.Life!.State;
        var heldAge = state.Age;
        var heldPotential = state.RemainingChaosPotential;
        time += TimeSpan.FromHours(42);
        session.Advance();
        Require(state.Age == heldAge && state.RemainingChaosPotential == heldPotential && session.Life.Events.Count == 0,
            "Pause freezes age, potential, effects and scheduled events.");
        session.RequestResume();
        time += TimeSpan.FromSeconds(12);
        session.TryTrade(TradeSide.Sell);
        Require(session.RequestPause(), "Can pause a second time after events have begun.");
        var duringEvents = session.Life.Events.ToArray();
        var duringEffects = state.ActiveEffects.ToArray();
        time += TimeSpan.FromSeconds(80);
        session.Advance();
        Require(duringEvents.Length > 0 && duringEvents.SequenceEqual(session.Life.Events)
            && duringEffects.SequenceEqual(state.ActiveEffects), "Active effects and existing events stay unchanged across pause.");
        session.RequestResume();
        time += config.ReferenceDuration;
        session.Advance();
        Require(session.Life.State.LifeHistory.SequenceEqual(direct.State.LifeHistory)
            && session.Life.Events.SequenceEqual(direct.Events), "Orders and accumulated pauses do not affect the human outcome.");
    }

    /// <summary>验证两种死亡估值、主动退出、交易截止边界及结算的一次性。</summary>
    public static void Settlement()
    {
        var game = GameConfig.Default;
        foreach (bool natural in new[] { false, true })
        {
            var now = TimeSpan.Zero;
            var profile = Profile(budget: 815);
            var config = Fixed() with { MaximumLifespan = natural ? 10m : 120m };
            var session = new GameSession(game, () => now, profile, config);
            session.Start(profile.HumanSeed);
            now += game.CountdownDuration;
            session.TryTrade(TradeSide.Buy);
            session.TryTrade(TradeSide.Buy);
            now += TimeSpan.FromSeconds(natural ? 22.5 : 36.675);
            Require(session.TryTrade(TradeSide.Sell) is null && session.State == GameState.Settlement,
                "An order at the death instant must be rejected before filling.");
            var result = session.Settlement!;
            Require(result.EndReason == (natural ? GameEndReason.NaturalLifespanLimit : GameEndReason.CausalExhaustion)
                && result.LastMarketPrice == 50m && result.Account.MarketPrice == 0m && result.Account.Cash == 900m
                && result.Account.TotalEquity == 900m && result.Account.UnrealizedPnL == -100m && result.Account.RealizedPnL == 0m
                && result.Account.TotalPnL == -100m && result.Account.PositionCount == 2 && result.Trades.Count == 2
                && result.Prices[^1].Price == 0m && session.PublishedPrices[^1].Price == 50m,
                "Death drops valuation only and retains position, last quote and trade history.");
            now += TimeSpan.FromSeconds(30);
            session.Advance();
            Require(!session.RequestEndGame() && !session.CanTrade(TradeSide.Sell)
                && ReferenceEquals(result, session.Settlement), "Death settles once and permanently freezes that round.");
        }

        var time = TimeSpan.Zero;
        var voluntary = new GameSession(game, () => time, Profile(), Fixed());
        voluntary.Start(42);
        time += game.CountdownDuration;
        voluntary.TryTrade(TradeSide.Buy);
        time += TimeSpan.FromSeconds(1.25);
        voluntary.RequestPause();
        voluntary.RequestEndGame();
        Require(voluntary.Settlement is { EndReason: GameEndReason.PlayerTerminated, LastMarketPrice: 50m } early
            && early.Account.MarketPrice == 50m && early.Account.TotalEquity == 1000m
            && early.Prices[^1].Price == 50m, "Voluntary settlement uses the latest live market value.");
    }

    /// <summary>为指定价格、预算和种子构造合法实验人类。</summary>
    /// <param name="price">初始价值和恒价实验的基础锚点。</param>
    /// <param name="budget">初始混沌潜能。</param>
    /// <param name="seed">独立行情、调度及事件抽取流的种子。</param>
    /// <returns>使用生产模拟器可接收的配置。</returns>
    private static HumanProfile Profile(decimal price = 50m, int budget = 4000, int seed = 42) =>
        new("test", "Test", price, 15m, 110m, price, budget, seed);

    /// <summary>为恒价实验关闭基本波动、重力回归和事件，沿用生产安全限值及时钟。</summary>
    /// <returns>可用 with 表达式覆盖的配置。</returns>
    private static LifeSimulationConfig Fixed() => LifeSimulationConfig.ReadBundled() with
    {
        BaseVolatility = 0m, MeanReversionStrength = 0m, CountryTrend = new AgeTrendPoint[] { new(0m, 1m) },
        EventPool = Array.Empty<LifeEventDefinition>()
    };

    /// <summary>构建每年一次报价和事件检查的便于断言的配置。</summary>
    /// <returns>可直接替换事件池的实验设置。</returns>
    private static LifeSimulationConfig EventFixture() => Fixed() with
    {
        SecondsPerYear = 1m, PriceUpdateInterval = TimeSpan.FromSeconds(1), MinimumLifespan = 0m,
        InitialEventAgeRange = new(1m, 1m), EventIntervalRange = new(1m, 1m)
    };

    /// <summary>统一构建事件试验输入，未指定效果保持为零。</summary>
    /// <param name="id">稳定事件编号。</param><param name="min">最小适龄。</param><param name="max">最大适龄。</param>
    /// <param name="shock">一次性比例冲击。</param><param name="anchor">锚点修正。</param>
    /// <param name="volatility">波动修正。</param><param name="duration">持续年数。</param>
    /// <param name="repeat">能否重复。</param><param name="weight">适龄抽取权重。</param>
    /// <returns>供真实事件抽取使用的定义。</returns>
    private static LifeEventDefinition Event(string id, decimal min, decimal max, decimal shock = 0m, decimal anchor = 0m,
        decimal volatility = 0m, decimal duration = 0m, bool repeat = false, int weight = 1) =>
        new(id, id, id, min, max, weight, repeat, shock, anchor, volatility, duration);

    /// <summary>以生产交易精度和最低价构造实验模拟器。</summary>
    /// <param name="profile">带固定种子的人类初值。</param>
    /// <param name="config">此项实验使用的模拟设置。</param>
    /// <returns>独立于场景的真实模拟器。</returns>
    private static HumanSimulator Make(HumanProfile profile, LifeSimulationConfig config) =>
        new(profile, config, GameConfig.Default with { InitialPrice = profile.InitialValue });

    /// <summary>当断言失败时抛出可被项目测试入口记录的异常。</summary>
    /// <param name="condition">必须满足的条件。</param>
    /// <param name="message">失败时对应的预期。</param>
    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}

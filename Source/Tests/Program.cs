using StockPrototype.Core;
using StockPrototype.Presentation;
using System.Text.Json;

if (args is ["--life-stats"])
{
    LifeStatistics.Print();
    return 0;
}

if (args is ["--life-trace", var seedText])
{
    if (!int.TryParse(seedText, out int seed))
    {
        Console.Error.WriteLine("Use a 32-bit integer as the human seed.");
        return 1;
    }
    LifeStatistics.PrintTrace(seed);
    return 0;
}

var tests = new (string Name, Action Run)[]
{
    ("initial capital and ready state", InitialCapital),
    ("buy and sell record all before/after fields", RecordFields),
    ("cash equal to cost can be spent", ExactCash),
    ("insufficient cash and empty position are rejected", RejectedOrders),
    ("rapid clicks respect cash and position limits", RapidOrders),
    ("only valid prices and sides are accepted", InvalidOrders),
    ("moving average, partial sale and cost reset", AverageCost),
    ("unrealized PnL updates with quotes and reconciles", ProfitAndLoss),
    ("configured lot sizes respect cash and position limits", ConfiguredLots),
    ("default schedule has 361 valid prices", DefaultSchedule),
    ("seeded generation is reproducible and varies across seeds", SeededMarket),
    ("price floor and non-divisible duration include terminal quote", PriceFloorAndTail),
    ("quote publication and execution use the same clock", PublishedQuotes),
    ("frame cadence and long stalls preserve the price series", FrameCadence),
    ("countdown and trading each get the full configured time", PhaseTiming),
    ("simultaneous deadline and trade settles without filling", Deadline),
    ("settlement data mark open positions to market and remain frozen", FrozenSettlement),
    ("countdown pause preserves the fractional countdown and can settle with one quote", PauseCountdown),
    ("trading pause freezes the account and preserves the interval to the next quote", PauseTrading),
    ("early settlement uses the frozen account and excludes future quotes and fills", EarlySettlement),
    ("a pause at the deadline settles normally exactly once", PauseAtDeadline),
    ("restart and return home reset all per-round data", ResetRound),
    ("cost overlay uses the render window and real account values", CostOverlayBoundaries),
    ("minimum follow only moves on a dead-zone break, including price jumps", MinimumFollow),
    ("batched quote playback matches incremental playback in both modes", BatchedFollow),
    ("optional smoothing tracks its own rendered cost bounds and handles jumps", SmoothedFollow),
    ("generated human profiles are reproducible, bounded and uniquely identified", GeneratedHumans),
    ("run refresh preserves capital and rejects stale selections", RunSelection),
    ("confirmed human and round are locked before initializing life at open", ConfirmedHuman),
    ("life starts empty and consumes the exact value-age integral", LifeChecks.Integral),
    ("fixed values determine exhaustion time independently of the maximum age", LifeChecks.Lifespan),
    ("life anchors interpolate and market values respect only live safety bounds", LifeChecks.Valuation),
    ("life events filter, stack, expire, skip and never execute after death", LifeChecks.Events),
    ("life event selection observes relative weights", LifeChecks.Weights),
    ("life outcomes are deterministic across frame cadence, pause and orders", LifeChecks.Determinism),
    ("death writes down positions once and voluntary closure preserves market value", LifeChecks.Settlement)
};

int failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS {test.Name}");
    }
    catch (Exception error)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {test.Name}: {error}");
    }
}

Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
return failures == 0 ? 0 : 1;

// 验证候选生成次数、连续刷新复现性，以及小数精度与交易最低价约束。
static void GeneratedHumans()
{
    var settings = ReadHumanSettings();
    var game = GameConfig.Default with { MinimumPrice = 23m };
    settings.Validate(game);
    var first = new HumanGenerator(settings, game, 42);
    var replay = new HumanGenerator(settings, game, 42);
    var initial = first.Generate(settings.CandidateCount);
    var refreshed = first.Generate(7);
    Equal(4, initial.Count);
    Equal(7, refreshed.Count);
    Equal(true, initial.SequenceEqual(replay.Generate(4)));
    Equal(true, refreshed.SequenceEqual(replay.Generate(7)));
    Equal(11, initial.Concat(refreshed).Select(human => human.HumanId).Distinct().Count());
    Equal(false, initial.Select(human => human.InitialValue).SequenceEqual(refreshed.Take(4).Select(human => human.InitialValue)));
    foreach (var human in initial.Concat(refreshed))
    {
        Equal(true, human.BaseFloorValue >= game.MinimumPrice && human.BaseFloorValue <= settings.MaxFloorValue);
        Equal(true, human.BaseCeilingValue > human.BaseFloorValue && human.BaseCeilingValue <= settings.MaxCeilingValue);
        Equal(true, human.BaseAverageValue > human.BaseFloorValue && human.BaseAverageValue < human.BaseCeilingValue);
        Equal(true, human.InitialValue >= settings.MinInitialValue && human.InitialValue <= settings.MaxInitialValue);
        Equal(human.InitialValue, decimal.Round(human.InitialValue, game.PriceDecimalPlaces));
        Equal(true, human.TotalChaosPotential >= settings.MinChaosPotential && human.TotalChaosPotential <= settings.MaxChaosPotential);
    }
}

// 验证开始挑战、重复开始、唯一选择、免费刷新及返回入口后的清理。
static void RunSelection()
{
    var flow = new GameFlow(GameConfig.Default, ReadHumanSettings());
    Equal(GameFlowStage.MainMenu, flow.Stage);
    Equal(true, flow.StartRun(42));
    Equal(GameFlowStage.HumanSelection, flow.Stage);
    var run = flow.Run!;
    Equal(42, run.RunSeed);
    Equal(1000m, run.InitialCapital);
    Equal(1, run.RoundIndex);
    Equal(false, flow.StartRun(99));
    Equal<RoundContext?>(null, flow.ConfirmHuman());
    var original = flow.Candidates;
    Equal(true, flow.SelectHuman(original[0].HumanId));
    Equal(true, flow.SelectHuman(original[1].HumanId));
    Equal(original[1].HumanId, flow.SelectedHumanId);
    Equal(true, flow.RefreshCandidates());
    Equal(run, flow.Run!);
    Equal(false, flow.SelectHuman(original[1].HumanId));
    Equal(string.Empty, flow.SelectedHumanId);
    Equal<RoundContext?>(null, flow.ConfirmHuman());
    flow.EndRun();
    Equal(GameFlowStage.MainMenu, flow.Stage);
    Equal<RunContext?>(null, flow.Run);
    Equal(0, flow.Candidates.Count);
    Equal(true, flow.StartRun(42));
    Equal(false, run.RunId == flow.Run!.RunId);
    Equal(true, original.SequenceEqual(flow.Candidates));
}

// 验证人类确认只锁定一次，交易准备无行情，倒计时结束后才按锁定初值与种子创建人生。
static void ConfirmedHuman()
{
    var game = GameConfig.Default;
    var flow = new GameFlow(game, ReadHumanSettings());
    flow.StartRun(42);
    var selected = flow.Candidates[2];
    flow.SelectHuman(selected.HumanId);
    var round = flow.ConfirmHuman()!;
    Equal(GameFlowStage.RoundActive, flow.Stage);
    Equal(selected, round.Human);
    Equal(false, ReferenceEquals(selected, round.Human));
    Equal<RoundContext?>(null, flow.ConfirmHuman());
    Equal(false, flow.RefreshCandidates());
    Equal(0, flow.Candidates.Count);
    Equal(string.Empty, flow.SelectedHumanId);
    Equal(game with { InitialPrice = selected.InitialValue }, round.TradingConfig);

    var now = TimeSpan.Zero;
    var session = new GameSession(round.TradingConfig, () => now, round.Human, LifeSimulationConfig.ReadBundled());
    Equal(GameState.Ready, session.State);
    Equal(0, session.PublishedPrices.Count);
    Equal<TradeRecord?>(null, session.TryTrade(TradeSide.Buy));
    Equal(true, session.Start(round.Human.HumanSeed));
    Equal(GameState.Countdown, session.State);
    Equal(selected.InitialValue, session.PublishedPrices.Single().Price);
    Equal<HumanSimulator?>(null, session.Life);
    now += game.CountdownDuration;
    session.Advance();
    Equal(selected.HumanSeed, session.Life!.Profile.HumanSeed);
    Equal(0m, session.Life.State.Age);
    Equal(game.InitialCapital, session.Account.Cash);
    flow.EndRun();
    Equal<RoundContext?>(null, flow.Round);
    Equal<RunContext?>(null, flow.Run);
}

// 从与应用共用的独立人类 JSON 中读取内嵌候选生成配置。
static HumanGenerationSettings ReadHumanSettings()
{
    using var document = JsonDocument.Parse(ConfigurationJson.ReadBundled(ConfigurationJson.HumanResourceName));
    return ConfigurationJson.Read<HumanGenerationSettings>(document.RootElement.GetProperty("generation"));
}

// 验证待开局的账户余额、权益、空仓和行情索引，并确认此时无法成交。
static void InitialCapital()
{
    var rig = new Fixture();
    var game = rig.Game;
    Equal(GameState.Ready, game.State);
    Equal(1000m, game.Account.Cash);
    Equal(1000m, game.Account.InitialCapital);
    Equal(1000m, game.Account.TotalEquity);
    Equal(12, game.Account.MaxPosition);
    Equal(0, game.Account.PositionCount);
    Equal(-1, game.MarketIndex);
    Equal(0, game.PublishedPrices.Count);
    Equal<TradeRecord?>(null, game.TryTrade(TradeSide.Buy));
}

// 用两笔固定报价的买卖验证现金与持仓变化、成交时间、报价索引和记录顺序。
static void RecordFields()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    rig.Seek(0.2);
    var buy = new TradeRecord(1, TimeSpan.FromSeconds(0.2), 0, TradeSide.Buy, 1, 50m, 50m,
        1000m, 950m, 0, 1, 0m);
    Equal<TradeRecord?>(buy, game.TryTrade(TradeSide.Buy));
    Equal(950m, game.Account.Cash);
    Equal(1, game.Account.PositionCount);
    rig.Seek(0.8);
    var sell = new TradeRecord(2, TimeSpan.FromSeconds(0.8), 1, TradeSide.Sell, 1, 55m, 55m,
        950m, 1005m, 1, 0, 5m);
    Equal<TradeRecord?>(sell, game.TryTrade(TradeSide.Sell));
    Equal(1005m, game.Account.Cash);
    Equal(0, game.Account.PositionCount);
    Equal(50m, game.Account.TotalBuyAmount);
    Equal(55m, game.Account.TotalSellAmount);
    Check(game.Trades.SequenceEqual(new[] { buy, sell }));
}

// 验证现金刚好等于一笔买入金额时可以全部花完，之后买入会被禁用。
static void ExactCash()
{
    var rig = new Fixture(GameConfig.Default with { InitialCapital = 50m });
    rig.BeginTrading();
    Check(rig.Game.CanTrade(TradeSide.Buy));
    Check(rig.Game.TryTrade(TradeSide.Buy).HasValue);
    Equal(0m, rig.Game.Account.Cash);
    Check(!rig.Game.CanTrade(TradeSide.Buy));
}

// 验证余额不足和空仓卖出均被拒绝，并检查报价下降后买入是否重新可用。
static void RejectedOrders()
{
    var rig = new Fixture(GameConfig.Default with { InitialCapital = 49.99m });
    rig.BeginTrading();
    var game = rig.Game;
    var before = game.Account;
    foreach (var side in new[] { TradeSide.Buy, TradeSide.Sell })
    {
        Check(!game.CanTrade(side));
        Equal<TradeRecord?>(null, game.TryTrade(side));
    }

    Equal(before, game.Account);
    Equal(0, game.Trades.Count);
    rig.Seek(1.5);
    game.Advance();
    Check(game.CanTrade(TradeSide.Buy), "A lower published quote should re-enable buy.");
}

// 连续提交买卖订单，分别验证持仓上限、现金下限及拒单对成交历史的影响。
static void RapidOrders()
{
    foreach (decimal capital in new[] { 1000m, 149m })
    {
        var rig = new Fixture(GameConfig.Default with { InitialCapital = capital });
        rig.BeginTrading();
        var game = rig.Game;
        for (int i = 0; i < 500; i++)
            game.TryTrade(TradeSide.Buy);
        int expected = capital == 1000m ? 12 : 2;
        Equal(expected, game.Account.PositionCount);
        Equal(expected, game.Trades.Count);
        Equal(capital - expected * 50m, game.Account.Cash);
        Check(!game.CanTrade(TradeSide.Buy));

        for (int i = 0; i < 500; i++)
            game.TryTrade(TradeSide.Sell);
        Equal(0, game.Account.PositionCount);
        Equal(capital, game.Account.Cash);
        Equal(expected * 2, game.Trades.Count);
    }
}

// 直接向账户提交非正价格和未知交易方向，确认余额、仓位与记录都保持原值。
static void InvalidOrders()
{
    var account = new TradingAccount(GameConfig.Default);
    account.TryTrade(TradeSide.Buy, 50m, TimeSpan.Zero, 0);
    var before = account.Snapshot(50m);
    foreach (decimal price in new[] { 0m, -0.01m })
    {
        Equal<TradeRecord?>(null, account.TryTrade(TradeSide.Buy, price, TimeSpan.Zero, 0));
        Equal<TradeRecord?>(null, account.TryTrade(TradeSide.Sell, price, TimeSpan.Zero, 0));
    }

    Equal<TradeRecord?>(null, account.TryTrade((TradeSide)10, 50m, TimeSpan.Zero, 0));
    Equal(before, account.Snapshot(50m));
    Equal(1, account.Trades.Count);
}

// 验证三次买入的平均成本、部分卖出的盈亏，以及全部卖出后的成本归零。
static void AverageCost()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    foreach (double time in new[] { 0.0, 0.5, 1.0 })
    {
        rig.Seek(time);
        Check(game.TryTrade(TradeSide.Buy).HasValue);
    }

    decimal expected = 166m / 3m;
    Equal(expected, game.Account.AverageCost);
    rig.Seek(1.5);
    Equal(30m - expected, game.TryTrade(TradeSide.Sell)!.Value.RealizedPnL);
    Equal(expected, game.Account.AverageCost);
    game.TryTrade(TradeSide.Sell);
    game.TryTrade(TradeSide.Sell);
    Equal(0m, game.Account.AverageCost);
    Close(-76m, game.Account.RealizedPnL);
    Equal(924m, game.Account.Cash);
    Equal(0, game.Account.PositionCount);
}

// 用固定行情验证盯市权益、已实现与未实现盈亏的合计以及收益率。
static void ProfitAndLoss()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    game.TryTrade(TradeSide.Buy);
    game.TryTrade(TradeSide.Buy);
    rig.Seek(0.5);
    game.Advance();
    Equal(10m, game.Account.UnrealizedPnL);
    game.TryTrade(TradeSide.Sell);
    rig.Seek(1.0);
    game.Advance();
    var account = game.Account;
    Equal(61m, account.PositionValue);
    Equal(5m, account.RealizedPnL);
    Equal(11m, account.UnrealizedPnL);
    Equal(1016m, account.TotalEquity);
    Equal(account.TotalPnL, account.RealizedPnL + account.UnrealizedPnL);
    Equal(1.6m, account.ReturnRate);
}

// 使用三份一笔的配置，确认订单按整笔计算持仓限制、金额和现金要求。
static void ConfiguredLots()
{
    var account = new TradingAccount(GameConfig.Default with { TradeQuantity = 3, MaxPosition = 5 });
    Equal(150m, account.TryTrade(TradeSide.Buy, 50m, TimeSpan.Zero, 0)!.Value.Amount);
    Check(!account.CanTrade(TradeSide.Buy, 50m));
    Equal(3, account.TryTrade(TradeSide.Sell, 50m, TimeSpan.Zero, 0)!.Value.Quantity);
    Check(!account.CanTrade(TradeSide.Sell, 50m));
    var lowCash = new TradingAccount(GameConfig.Default with { TradeQuantity = 3, InitialCapital = 149.99m });
    Check(!lowCash.CanTrade(TradeSide.Buy, 50m));
}

// 检查默认 361 个报价点的时间戳、开盘与截止时刻，以及每笔报价的下限和精度。
static void DefaultSchedule()
{
    var config = GameConfig.Default;
    var points = PriceGenerator.Generate(config, 42);
    Equal(361, points.Count);
    Equal(new PricePoint(TimeSpan.Zero, 50m), points[0]);
    Equal(TimeSpan.FromSeconds(180), points[^1].Time);
    for (int i = 0; i < points.Count; i++)
    {
        Equal(TimeSpan.FromMilliseconds(500 * i), points[i].Time);
        Check(points[i].Price >= 1m);
        Equal(decimal.Round(points[i].Price, 2), points[i].Price);
    }
}

// 检查相同种子的可复现性、不同种子的差异，以及示例序列是否包含涨跌。
static void SeededMarket()
{
    var config = GameConfig.Default;
    var prices = PriceGenerator.Generate(config, 1234);
    Check(prices.SequenceEqual(PriceGenerator.Generate(config, 1234)));
    Check(!prices.SequenceEqual(PriceGenerator.Generate(config, 1235)));
    Check(prices.Zip(prices.Skip(1)).Any(pair => pair.First.Price < pair.Second.Price));
    Check(prices.Zip(prices.Skip(1)).Any(pair => pair.First.Price > pair.Second.Price));
}

// 用短于常规间隔的最后一段验证截止报价，并检查价格下限。
static void PriceFloorAndTail()
{
    var config = GameConfig.Default with
    {
        InitialPrice = 1m, MinimumPrice = 1m, TradingDuration = TimeSpan.FromSeconds(2.1)
    };
    var points = PriceGenerator.Generate(config, 100);
    Equal(6, points.Count);
    Equal(TimeSpan.FromSeconds(2.1), points[^1].Time);
    Check(points.All(point => point.Price >= 1m));
}

// 在报价边界前、边界上和两笔报价之间成交，核对公开点数、报价索引和成交价。
static void PublishedQuotes()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    Equal(1, game.PublishedPrices.Count);
    rig.Seek(0.499999);
    var trade = game.TryTrade(TradeSide.Buy)!.Value;
    Equal(0, trade.MarketIndex);
    Equal(50m, trade.Price);
    Equal(1, game.PublishedPrices.Count);

    rig.Seek(0.5);
    trade = game.TryTrade(TradeSide.Buy)!.Value;
    Equal(1, trade.MarketIndex);
    Equal(55m, trade.Price);
    Equal(2, game.PublishedPrices.Count);
    rig.Seek(1.49);
    trade = game.TryTrade(TradeSide.Buy)!.Value;
    Equal(2, trade.MarketIndex);
    Equal(61m, trade.Price);
    Equal(3, game.PublishedPrices.Count);
}

// 对比高频刷新、稀疏刷新和长时间停顿获得的已公开序列与终局报价。
static void FrameCadence()
{
    var fast = new Fixture(useGeneratedPrices: true);
    var slow = new Fixture(useGeneratedPrices: true);
    fast.BeginTrading();
    slow.BeginTrading();
    for (int ms = 10; ms <= 180000; ms += 10)
    {
        fast.Seek(ms / 1000.0);
        fast.Game.Advance();
        if (ms % 10000 == 0)
        {
            slow.Seek(ms / 1000.0);
            slow.Game.Advance();
            Equal(fast.Game.TradingElapsed, slow.Game.TradingElapsed);
            Equal(fast.Game.MarketIndex, slow.Game.MarketIndex);
            Check(fast.Game.PublishedPrices.SequenceEqual(slow.Game.PublishedPrices));
        }
    }

    Equal(361, slow.Game.Settlement!.Prices.Count);
    var stalled = new Fixture(useGeneratedPrices: true);
    stalled.Game.Start(44);
    stalled.Seek(181.0);
    stalled.Game.Advance();
    Equal(GameState.Settlement, stalled.Game.State);
    Check(stalled.Game.Settlement!.Prices.SequenceEqual(slow.Game.Settlement.Prices));
}

// 检查相隔三秒的开局与开盘边界，并验证正式交易结束前仍可成交。
static void PhaseTiming()
{
    var rig = new Fixture();
    var game = rig.Game;
    Check(game.Start(44));
    Equal(GameState.Countdown, game.State);
    Equal(TimeSpan.FromSeconds(3), game.CountdownRemaining);
    Equal(1, game.PublishedPrices.Count);
    Check(!game.Start(17) && !game.ReturnToReady());
    rig.Seek(-0.001);
    Equal<TradeRecord?>(null, game.TryTrade(TradeSide.Buy));
    Equal(GameState.Countdown, game.State);
    rig.Seek(0);
    game.Advance();
    Check(!game.Start(17) && !game.ReturnToReady());
    Equal(GameState.Trading, game.State);
    Equal(TimeSpan.Zero, game.TradingElapsed);
    Check(game.CanTrade(TradeSide.Buy));
    rig.Seek(179.999);
    game.Advance();
    Equal(GameState.Trading, game.State);
    Check(game.TryTrade(TradeSide.Buy).HasValue);
}

// 在截止时尝试成交，验证会话先结算，并且后续调用沿用同一结算快照。
static void Deadline()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    game.TryTrade(TradeSide.Buy);
    rig.Seek(180);
    Equal<TradeRecord?>(null, game.TryTrade(TradeSide.Sell));
    Equal(GameState.Settlement, game.State);
    Equal(TimeSpan.FromSeconds(180), game.TradingElapsed);
    Equal(75m, game.Account.MarketPrice);
    Equal(1, game.Trades.Count);
    var settlement = game.Settlement;
    rig.Seek(999);
    game.Advance();
    Check(ReferenceEquals(settlement, game.Settlement));
    Equal<TradeRecord?>(null, game.TryTrade(TradeSide.Buy));
    Check(!game.CanTrade(TradeSide.Buy) && !game.CanTrade(TradeSide.Sell));
}

// 验证剩余持仓按终价估值，并检查新一局的操作是否与旧结算快照隔离。
static void FrozenSettlement()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    game.TryTrade(TradeSide.Buy);
    game.TryTrade(TradeSide.Buy);
    rig.Seek(0.5);
    game.TryTrade(TradeSide.Sell);
    rig.Seek(180);
    game.Advance();
    var result = game.Settlement!;
    var account = result.Account;
    Equal(new AccountSnapshot(1000m, 955m, 1, 12, 50m, 75m, 5m, 100m, 55m, 2, 1), account);
    Equal(1030m, account.TotalEquity);
    Equal(30m, account.TotalPnL);
    Equal(25m, account.UnrealizedPnL);
    Equal(3m, account.ReturnRate);
    Equal(3, result.Trades.Count);
    Equal(new PricePoint(TimeSpan.FromSeconds(180), 75m), result.Prices[^1]);
    Check(game.Start(222));
    rig.AddSeconds(5);
    game.TryTrade(TradeSide.Buy);
    Equal(account, result.Account);
    Equal(3, result.Trades.Count);
    Equal(75m, result.Prices[^1].Price);
}

// 用假时钟冻结两次倒计时，验证恢复保留小数秒，以及倒计时中结束的零时长结算。
static void PauseCountdown()
{
    var rig = new Fixture();
    var game = rig.Game;
    Check(!game.RequestPause() && !game.RequestResume() && !game.RequestEndGame());
    Check(game.Start(44));
    rig.Seek(-1.25);
    Check(game.RequestPause());
    Equal(GameState.Paused, game.State);
    Equal<GameState?>(GameState.Countdown, game.PreviousState);
    Equal(TimeSpan.FromSeconds(1.25), game.CountdownRemaining);
    rig.AddSeconds(91);
    game.Advance();
    Check(!game.RequestPause() && !game.Start(45) && !game.ReturnToReady());
    Equal(TimeSpan.FromSeconds(1.25), game.CountdownRemaining);
    Check(game.RequestResume() && !game.RequestResume());
    rig.AddSeconds(0.75);
    game.Advance();
    Equal(GameState.Countdown, game.State);
    Equal(TimeSpan.FromSeconds(0.5), game.CountdownRemaining);
    Check(game.RequestPause());
    rig.AddSeconds(10);
    Check(game.RequestEndGame() && !game.RequestEndGame() && !game.RequestResume());
    var result = game.Settlement!;
    Equal(GameState.Settlement, game.State);
    Equal<GameState?>(null, game.PreviousState);
    Equal(TimeSpan.Zero, game.CountdownRemaining);
    Equal(GameEndReason.PlayerTerminated, result.EndReason);
    Equal(TimeSpan.Zero, result.ActualTradingDuration);
    Equal(TimeSpan.FromSeconds(180), result.ConfiguredTradingDuration);
    Check(result.Prices.SequenceEqual(new[] { new PricePoint(TimeSpan.Zero, 50m) }));
    Check(result.Trades.Count == 0 && result.Account.Cash == 1000m && result.Account.PositionCount == 0
        && result.Account.RealizedPnL == 0m && result.Account.UnrealizedPnL == 0m && result.Account.TotalPnL == 0m);
}

// 在 0.25 秒冻结行情与账户，暂停跨越现实截止时间后验证下一笔报价仍要等余下的 0.25 秒。
static void PauseTrading()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    game.TryTrade(TradeSide.Buy);
    var account = game.Account;
    var trades = game.Trades.ToArray();
    rig.Seek(0.25);
    Check(game.RequestPause());
    Equal<GameState?>(GameState.Trading, game.PreviousState);
    rig.AddSeconds(200);
    game.Advance();
    foreach (var side in new[] { TradeSide.Buy, TradeSide.Sell })
    {
        Check(!game.CanTrade(side));
        Equal<TradeRecord?>(null, game.TryTrade(side));
    }
    Equal(TimeSpan.FromSeconds(0.25), game.TradingElapsed);
    Equal(0, game.MarketIndex);
    Equal(account, game.Account);
    Check(game.Trades.SequenceEqual(trades) && game.PublishedPrices.Count == 1 && game.Settlement == null);
    Check(game.RequestResume());
    Equal(GameState.Trading, game.State);
    Equal<GameState?>(null, game.PreviousState);
    Equal(TimeSpan.FromSeconds(0.25), game.TradingElapsed);
    Check(game.CanTrade(TradeSide.Buy) && game.CanTrade(TradeSide.Sell));
    rig.AddSeconds(0.125);
    Check(game.RequestPause());
    rig.AddSeconds(7);
    Check(game.RequestResume());
    rig.AddSeconds(0.0625);
    game.Advance();
    Equal(0, game.MarketIndex);
    rig.AddSeconds(0.0625);
    game.Advance();
    Equal(TimeSpan.FromSeconds(0.5), game.TradingElapsed);
    Equal(1, game.MarketIndex);
    Equal(55m, game.Account.MarketPrice);
}

// 在两笔报价之间结束，验证按最后公开价估值，且重复请求与重开都无法修改原结算。
static void EarlySettlement()
{
    var rig = new Fixture();
    rig.BeginTrading();
    var game = rig.Game;
    Check(!game.RequestEndGame());
    game.TryTrade(TradeSide.Buy);
    game.TryTrade(TradeSide.Buy);
    rig.Seek(0.5);
    game.TryTrade(TradeSide.Sell);
    rig.Seek(1.25);
    Check(game.RequestPause());
    var account = game.Account;
    rig.AddSeconds(200);
    Check(game.RequestEndGame() && !game.RequestEndGame() && !game.RequestResume());
    var result = game.Settlement!;
    Equal(GameEndReason.PlayerTerminated, result.EndReason);
    Equal(TimeSpan.FromSeconds(1.25), result.ActualTradingDuration);
    Equal(TimeSpan.FromSeconds(180), result.ConfiguredTradingDuration);
    Equal(account, result.Account);
    Equal(61m, result.Account.MarketPrice);
    Equal(1, result.Account.PositionCount);
    Equal(50m, result.Account.AverageCost);
    Equal(1016m, result.Account.TotalEquity);
    Equal(5m, result.Account.RealizedPnL);
    Equal(11m, result.Account.UnrealizedPnL);
    Equal(1.6m, result.Account.ReturnRate);
    Equal(3, result.Prices.Count);
    Equal(new PricePoint(TimeSpan.FromSeconds(1), 61m), result.Prices[^1]);
    Equal(3, result.Trades.Count);
    game.Advance();
    Check(ReferenceEquals(result, game.Settlement) && game.Start(21));
    Equal<GameState?>(null, game.PreviousState);
    Equal(GameState.Countdown, game.State);
    Check(game.Settlement == null && game.Trades.Count == 0 && game.PublishedPrices.Count == 1);
    Check(result.Account == account && result.Prices.Count == 3 && result.Trades.Count == 3);
}

// 在截止时发出暂停请求，验证自然结束优先、包含最后报价，且后续请求不能改写结算。
static void PauseAtDeadline()
{
    var rig = new Fixture(useGeneratedPrices: true);
    rig.BeginTrading();
    var game = rig.Game;
    rig.Seek(180);
    Check(!game.RequestPause());
    var result = game.Settlement!;
    Equal(GameState.Settlement, game.State);
    Equal(GameEndReason.TimeExpired, result.EndReason);
    Equal(game.Config.TradingDuration, result.ActualTradingDuration);
    Equal(game.Config.TradingDuration, result.ConfiguredTradingDuration);
    Equal(361, result.Prices.Count);
    Check(!game.RequestEndGame() && !game.RequestPause() && !game.RequestResume());
    Check(ReferenceEquals(result, game.Settlement));
}

// 连续运行多局并返回首页，验证每局的资金、索引、倒计时和成交记录重新初始化。
static void ResetRound()
{
    var rig = new Fixture();
    var game = rig.Game;
    for (int round = 0; round < 2; round++)
    {
        Check(game.Start(round));
        Check(game.Settlement == null);
        Equal(0, game.MarketIndex);
        Equal(1, game.PublishedPrices.Count);
        Equal(0, game.Trades.Count);
        Equal(1000m, game.Account.Cash);
        Equal(0, game.Account.PositionCount);
        Equal(TimeSpan.FromSeconds(3), game.CountdownRemaining);
        Equal(TimeSpan.Zero, game.TradingElapsed);
        rig.AddSeconds(3);
        Equal(1, game.TryTrade(TradeSide.Buy)!.Value.Id);
        rig.AddSeconds(180);
        game.Advance();
        Equal(GameState.Settlement, game.State);
    }

    Check(game.ReturnToReady());
    Check(!game.ReturnToReady());
    Equal(GameState.Ready, game.State);
    Equal(-1, game.MarketIndex);
    Equal(0, game.PublishedPrices.Count);
    Equal(0, game.Trades.Count);
    Check(game.Settlement == null && game.Start(3));
}

// 用未舍入的账户均价验证区间分类和部分卖出的成本保留。报价处于死区边界时，仍以实际观察窗口判定成本位置。
static void CostOverlayBoundaries()
{
    var viewport = new TradingPriceViewport(50m, 20m, 5m, PriceFollowMode.MinimumFollow, TimeSpan.Zero);
    viewport.Advance(new[] { new PricePoint(TimeSpan.Zero, 50m), new PricePoint(TimeSpan.FromSeconds(1), 55m) },
        TimeSpan.FromSeconds(1));
    var account = new TradingAccount(GameConfig.Default);
    account.TryTrade(TradeSide.Buy, 10m, TimeSpan.Zero, 0);
    account.TryTrade(TradeSide.Buy, 20m, TimeSpan.Zero, 0);
    decimal cost = account.Snapshot(50m).AverageCost;
    Equal(15m, cost);
    Equal(-1, viewport.CostRangeSide(cost));
    Equal(0, viewport.CostRangeSide(40m));
    Equal(0, viewport.CostRangeSide(60m));
    Equal(0, viewport.CostRangeSide(55m));
    Equal(1, viewport.CostRangeSide(72m));
    Equal(-1, viewport.CostRangeSide(28m));
    account.TryTrade(TradeSide.Sell, 14m, TimeSpan.Zero, 0);
    Equal(cost, account.Snapshot(14m).AverageCost);
    Equal(0, viewport.CostRangeSide(70m));
    Equal(0, viewport.CostRangeSide(30m));
    Equal(1, viewport.CostRangeSide(70.000000001m));
    Equal(-1, viewport.CostRangeSide(29.999999999m));
    account.TryTrade(TradeSide.Sell, 14m, TimeSpan.Zero, 0);
    Equal(0, account.Snapshot(14m).PositionCount);
}

// 逐笔核对死区端点、涨跌突破、跳价和重置。完整序列中尚未到时的报价应保持不可见。
static void MinimumFollow()
{
    var viewport = new TradingPriceViewport(50m, 20m, 5m, PriceFollowMode.MinimumFollow, TimeSpan.Zero);
    decimal[] prices = { 50m, 54m, 55m, 57m, 60m, 58m, 53m, 48m, 30m, 200m, 1m };
    decimal[] centers = { 50m, 50m, 50m, 52m, 55m, 55m, 55m, 53m, 35m, 195m, 6m };
    var series = prices.Select((price, index) => new PricePoint(TimeSpan.FromSeconds(index), price)).ToArray();
    for (int i = 0; i < prices.Length; i++)
    {
        viewport.Advance(series, series[i].Time);
        Equal(centers[i], viewport.LogicalCenterPrice);
        Equal(centers[i], viewport.RenderCenterPrice);
        Equal(centers[i] - 20m, viewport.VisiblePriceMin);
        Equal(centers[i] + 20m, viewport.VisiblePriceMax);
    }

    viewport.Reset(80m);
    Equal(80m, viewport.RenderCenterPrice);
    viewport.Advance(new[] { new PricePoint(TimeSpan.Zero, 100m) }, TimeSpan.Zero);
    Equal(95m, viewport.RenderCenterPrice);
}

// 对比批量和逐笔推进。高点后的回落落在死区内，预期保留各自模式在高点确定的观察中心。
static void BatchedFollow()
{
    var series = new PricePoint[] { new(TimeSpan.Zero, 50m), new(TimeSpan.FromSeconds(1), 65m), new(TimeSpan.FromSeconds(2), 62m) };
    foreach (var (mode, target) in new[] { (PriceFollowMode.MinimumFollow, 60m), (PriceFollowMode.Recenter, 65m) })
    {
        var batch = new TradingPriceViewport(50m, 20m, 5m, mode, TimeSpan.Zero);
        var step = new TradingPriceViewport(50m, 20m, 5m, mode, TimeSpan.Zero);
        batch.Advance(series, series[^1].Time);
        for (int i = 0; i < series.Length; i++)
            step.Advance(series[..(i + 1)], series[i].Time);
        Equal(target, batch.LogicalCenterPrice);
        Equal(batch.RenderCenterPrice, step.RenderCenterPrice);
    }
}

// 验证第二次突破从过渡中的绘制中心接续。期间按绘制范围判定成本，极端跳价立即复位到逻辑中心。
static void SmoothedFollow()
{
    var viewport = new TradingPriceViewport(50m, 20m, 5m, PriceFollowMode.MinimumFollow, TimeSpan.FromMilliseconds(150));
    var series = new PricePoint[]
    {
        new(TimeSpan.Zero, 50m), new(TimeSpan.FromSeconds(1), 58m),
        new(TimeSpan.FromMilliseconds(1050), 59m), new(TimeSpan.FromSeconds(2), 120m)
    };
    viewport.Advance(series, TimeSpan.FromMilliseconds(1075));
    Equal(54m, viewport.LogicalCenterPrice);
    Equal(51.5m, viewport.RenderCenterPrice);
    Equal(1, viewport.CostRangeSide(72m));
    viewport.Advance(series, TimeSpan.FromMilliseconds(1200));
    Equal(54m, viewport.RenderCenterPrice);
    Equal(0, viewport.CostRangeSide(72m));
    viewport.Advance(series, series[^1].Time);
    Equal(115m, viewport.RenderCenterPrice);
    Equal(0, viewport.CostRangeSide(120m));
    viewport.Reset(50m);
    Equal(50m, viewport.RenderCenterPrice);
}

// 用 T 的默认相等比较器比较 expected（预期值）和 actual（实际值）。不一致时抛出异常。
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"Expected {expected}, got {actual}.");
}

// 比较 expected（预期金额）与 actual（实际金额），允许移动平均带来的极小十进制误差。超出容差时抛出异常。
static void Close(decimal expected, decimal actual)
{
    Check(Math.Abs(expected - actual) <= 0.000000000000000000000001m, $"Expected {expected}, got {actual}.");
}

// 断言 condition 为真。失败时用 message 作为异常信息。
static void Check(bool condition, string message = "Assertion failed.")
{
    if (!condition)
        throw new InvalidOperationException(message);
}

/// <summary>封装可手动推进的测试时钟和可预测行情，供会话测试共用。</summary>
sealed class Fixture
{
    private TimeSpan _now = TimeSpan.FromSeconds(20);
    private readonly TimeSpan _roundStart;

    /// <summary>创建待开局的测试会话，并记录测试时间原点。</summary>
    /// <param name="config">自定义测试配置，为 <see langword="null"/> 时使用原型默认值。</param>
    /// <param name="useGeneratedPrices">为 <see langword="true"/> 时使用生产行情生成器，否则采用预设报价。</param>
    public Fixture(GameConfig? config = null, bool useGeneratedPrices = false)
    {
        config ??= GameConfig.Default;
        _roundStart = _now;
        Game = new(config, () => _now, useGeneratedPrices ? null : TestPrices);
    }

    /// <summary>由当前测试时钟和行情工厂驱动的会话实例。</summary>
    public GameSession Game { get; }

    /// <summary>用固定种子开局，并推进到开盘时刻，供仅关注盘中行为的测试使用。</summary>
    public void BeginTrading()
    {
        Game.Start(44);
        Seek(0);
        Game.Advance();
    }

    /// <summary>将测试时钟设置为第一局开盘时刻加上指定偏移量。</summary>
    /// <param name="elapsed">相对开盘的秒数。零表示开盘，负值可定位到倒计时阶段。</param>
    public void Seek(double elapsed) => _now = _roundStart + Game.Config.CountdownDuration + TimeSpan.FromSeconds(elapsed);
    /// <summary>在当前测试时间上增加指定时长，便于推进新一局。</summary>
    /// <param name="seconds">要增加的秒数。</param>
    public void AddSeconds(double seconds) => _now += TimeSpan.FromSeconds(seconds);

    /// <summary>提供一组预设报价，方便精确核对余额、成本和结算值。</summary>
    /// <param name="config">确定开盘价和最终报价时间的测试配置。</param>
    /// <param name="seed">由行情工厂约定传入。预设序列与随机种子无关。</param>
    /// <returns>含开盘、盘中和截止报价的数组。</returns>
    private static PricePoint[] TestPrices(GameConfig config, int seed) => new[]
    {
        new PricePoint(TimeSpan.Zero, config.InitialPrice),
        new PricePoint(TimeSpan.FromSeconds(0.5), 55m),
        new PricePoint(TimeSpan.FromSeconds(1), 61m),
        new PricePoint(TimeSpan.FromSeconds(1.5), 30m),
        new PricePoint(config.TradingDuration, 75m)
    };
}

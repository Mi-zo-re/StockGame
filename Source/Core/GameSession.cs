namespace StockPrototype.Core;

/// <summary>单局游戏的生命周期阶段。</summary>
public enum GameState
{
    /// <summary>单轮已准备，等待玩家开始交易。</summary>
    Ready,
    /// <summary>初始报价已公开，等待倒计时结束。</summary>
    Countdown,
    /// <summary>行情按时公开，玩家可提交买卖指令。</summary>
    Trading,
    /// <summary>交易已结束，账户及本局成交记录已冻结。</summary>
    Settlement,
    /// <summary>保留倒计时或交易进度，直到玩家继续或结束本局。</summary>
    Paused
}

/// <summary>触发本局结算的原因。</summary>
public enum GameEndReason
{
    /// <summary>兼容的固定时长行情到达配置截止点。</summary>
    TimeExpired,
    /// <summary>玩家在暂停菜单中主动结束本局。</summary>
    PlayerTerminated,
    /// <summary>人类兑现了全部有限混沌潜能。</summary>
    CausalExhaustion,
    /// <summary>人类达到配置的模拟年龄上限。</summary>
    NaturalLifespanLimit
}

/// <summary>结算时冻结的账户、已公开行情、成交记录、结束原因和时长。</summary>
public sealed class SettlementData
{
    /// <summary>保存结算账户与行情，复制成交列表以冻结本局记录。</summary>
    /// <param name="account">按结算价估值的账户快照，死亡结算价为零。</param>
    /// <param name="prices">独立只读的结算图数据。死亡时含用于绘图的终止点。</param>
    /// <param name="trades">按成交顺序排列的账户记录，可以是实时只读视图。</param>
    /// <param name="endReason">触发结算的原因。</param>
    /// <param name="actualTradingDuration">已进行的正式交易时长，排除倒计时与暂停。</param>
    /// <param name="configuredTradingDuration">固定行情的截止时长，或最高寿命折算的时长上限。</param>
    /// <param name="lastMarketPrice">死亡或主动结束前最后仍可交易的报价。</param>
    /// <param name="lifeAge">生命周期模式实际结束年龄，旧固定行情模式为零。</param>
    internal SettlementData(AccountSnapshot account, IReadOnlyList<PricePoint> prices, IReadOnlyList<TradeRecord> trades,
        GameEndReason endReason, TimeSpan actualTradingDuration, TimeSpan configuredTradingDuration,
        decimal lastMarketPrice, decimal lifeAge)
    {
        Account = account;
        Prices = prices;
        // 调用方提供独立行情快照。成交记录来自账户的实时视图，需要单独复制。
        Trades = Array.AsReadOnly(trades.ToArray());
        EndReason = endReason;
        ActualTradingDuration = actualTradingDuration;
        ConfiguredTradingDuration = configuredTradingDuration;
        LastMarketPrice = lastMarketPrice;
        LifeAge = lifeAge;
    }

    /// <summary>按结算报价估值后的账户快照。</summary>
    public AccountSnapshot Account { get; }
    /// <summary>结算行情。死亡时含独立于交易市场的估值终止点。</summary>
    public IReadOnlyList<PricePoint> Prices { get; }
    /// <summary>按发生顺序冻结的全部成功成交。</summary>
    public IReadOnlyList<TradeRecord> Trades { get; }
    /// <summary>记录主动结束、因果耗竭、自然寿终或固定模式到期。</summary>
    public GameEndReason EndReason { get; }
    /// <summary>本局实际进行的正式交易时长。倒计时期间结束时为零。</summary>
    public TimeSpan ActualTradingDuration { get; }
    /// <summary>固定行情的截止时长，或最高寿命折算的时长上限。</summary>
    public TimeSpan ConfiguredTradingDuration { get; }
    /// <summary>终止估值前最后有效的每份市场价格。</summary>
    public decimal LastMarketPrice { get; }
    /// <summary>结束时的人类年龄。旧固定行情模式没有模拟年龄。</summary>
    public decimal LifeAge { get; }
}

/// <summary>协调单局阶段、行情公开、买卖和结算，供 Godot 入口与独立测试使用。</summary>
public sealed class GameSession
{
    // 倒计时、报价和成交共用单调时钟，测试可注入手动推进的时间源。
    private readonly Func<TimeSpan> _clock;
    private readonly Func<GameConfig, int, IReadOnlyList<PricePoint>> _generatePrices;
    private TradingAccount _account;
    private readonly HumanProfile? _human;
    private readonly LifeSimulationConfig? _lifeConfig;
    private readonly IReadOnlyList<PricePoint> _openingQuote;
    private IRoundMarket? _market;
    private TimeSpan _tradingStart;
    private TimeSpan _pausedAt;

    /// <summary>验证配置并创建处于等待状态的固定时长会话，供兼容调用和确定性测试使用。</summary>
    /// <param name="config">会话各局共用的交易配置。</param>
    /// <param name="clock">返回同一时间基准下的单调时间，用于倒计时、行情和成交。</param>
    /// <param name="generatePrices">接收配置和种子的行情工厂。为 <see langword="null"/> 时使用默认生成器。</param>
    /// <exception cref="ArgumentOutOfRangeException">交易配置超出有效范围。</exception>
    public GameSession(GameConfig config, Func<TimeSpan> clock,
        Func<GameConfig, int, IReadOnlyList<PricePoint>>? generatePrices = null)
    {
        config.Validate();
        Config = config;
        _clock = clock;
        _generatePrices = generatePrices ?? PriceGenerator.Generate;
        _openingQuote = Array.AsReadOnly(new[] { new PricePoint(TimeSpan.Zero, config.InitialPrice) });
        _account = new(config);
    }

    /// <summary>创建人类生命周期交易会话，确认阶段只准备账户，倒计时结束才创建模拟器。</summary>
    /// <param name="config">派生自人类初值、Run 本金的交易配置。</param>
    /// <param name="clock">同一基准下的单调时钟。</param>
    /// <param name="human">已确认的人类配置。</param>
    /// <param name="lifeConfig">已校验的人生模拟配置。</param>
    internal GameSession(GameConfig config, Func<TimeSpan> clock, HumanProfile human, LifeSimulationConfig lifeConfig)
        : this(config, clock)
    {
        _human = human;
        _lifeConfig = lifeConfig;
    }

    /// <summary>用于初始化账户、生成行情和计时的配置。</summary>
    public GameConfig Config { get; }
    /// <summary>当前阶段，决定可用的会话操作。</summary>
    public GameState State { get; private set; }
    /// <summary>暂停前的有效阶段。会话处于暂停以外的阶段时为 <see langword="null"/>。</summary>
    public GameState? PreviousState { get; private set; }
    /// <summary>自开盘起经过的交易时间，排除暂停。结算时保留实际结束时间。</summary>
    public TimeSpan TradingElapsed { get; private set; }
    /// <summary>距离开盘的剩余时间，倒计时暂停时保留，开始交易或结算后为零。</summary>
    public TimeSpan CountdownRemaining { get; private set; }
    /// <summary>最近公开报价的零基索引。准备阶段为 <c>-1</c>，倒计时的开盘价为 <c>0</c>。</summary>
    public int MarketIndex => _market?.Index ?? (State == GameState.Ready ? -1 : 0);
    /// <summary>截至当前索引的公开行情副本。准备阶段为空，人生模式倒计时期间只有开盘价。</summary>
    public IReadOnlyList<PricePoint> PublishedPrices => _market?.Published
        ?? (State == GameState.Ready ? Array.Empty<PricePoint>() : _openingQuote);
    /// <summary>已开始的生命周期模拟。确认与倒计时期间为空。</summary>
    internal HumanSimulator? Life => _market as HumanSimulator;
    /// <summary>模拟允许推进的最长时间，主图也据此预留时间标签宽度。</summary>
    internal TimeSpan ReferenceDuration => _lifeConfig?.ReferenceDuration ?? Config.TradingDuration;
    /// <summary>当前账户的成交记录只读视图，随着本局成交而更新。</summary>
    public IReadOnlyList<TradeRecord> Trades => _account.Trades;
    /// <summary>按最近公开报价估值的账户快照。行情尚未初始化时采用初始报价。</summary>
    /// <remarks>结算后的终止估值由 <see cref="SettlementData.Account"/> 提供。</remarks>
    public AccountSnapshot Account => _account.Snapshot(_market?.Price ?? Config.InitialPrice);
    /// <summary>本局结算快照，生成前以及离开本局后为 <see langword="null"/>。</summary>
    public SettlementData? Settlement { get; private set; }

    /// <summary>清理上一轮并以初始资金进入倒计时。人生模拟在开盘时由确认的人类配置初始化。</summary>
    /// <param name="seed">兼容固定行情使用的种子。人生模式直接读取锁定的人类种子。</param>
    /// <returns>等待或结算阶段成功开局时返回 <see langword="true"/>。已有一局进行时返回 <see langword="false"/>。</returns>
    /// <exception cref="ArgumentException">行情工厂返回的序列未通过市场校验。</exception>
    public bool Start(int seed)
    {
        if (State is not (GameState.Ready or GameState.Settlement))
            return false;

        var market = _human is null ? new MarketSimulator(Config, _generatePrices(Config, seed)) : null;
        ClearRound();
        _market = market;
        // 完成账户和开盘报价的准备后才开始计时，给玩家完整的倒计时。
        _tradingStart = _clock() + Config.CountdownDuration;
        CountdownRemaining = Config.CountdownDuration;
        State = GameState.Countdown;
        return true;
    }

    /// <summary>从结算页返回等待开局状态，并清空上一局的账户和行情。</summary>
    /// <returns>从结算状态成功返回时为 <see langword="true"/>，其他阶段为 <see langword="false"/>。</returns>
    public bool ReturnToReady()
    {
        if (State != GameState.Settlement)
            return false;

        ClearRound();
        State = GameState.Ready;
        return true;
    }

    /// <summary>同步请求时刻的游戏进度，并冻结仍在倒计时或交易中的本局。</summary>
    /// <returns>进入暂停时为 <see langword="true"/>。阶段限制或同步后已经结束时为 <see langword="false"/>。</returns>
    public bool RequestPause()
    {
        if (State is not (GameState.Countdown or GameState.Trading))
            return false;

        var now = _clock();
        AdvanceTo(now);
        if (State == GameState.Settlement)
            return false;

        PreviousState = State;
        _pausedAt = now;
        State = GameState.Paused;
        return true;
    }

    /// <summary>将开盘时间基准顺延暂停经过的现实时间，并恢复暂停前的阶段。</summary>
    /// <returns>恢复成功时为 <see langword="true"/>，当前未暂停时为 <see langword="false"/>。</returns>
    public bool RequestResume()
    {
        if (State != GameState.Paused)
            return false;

        // 将开盘基准整体顺延，恢复后年龄、事件和下一笔报价沿用暂停时的逻辑进度。
        _tradingStart += _clock() - _pausedAt;
        State = PreviousState!.Value;
        PreviousState = null;
        _pausedAt = TimeSpan.Zero;
        return true;
    }

    /// <summary>使用暂停时的最后公开报价立即结束本局，保留持仓和已发生的成交。</summary>
    /// <returns>首次从暂停进入提前结算时为 <see langword="true"/>，其他阶段为 <see langword="false"/>。</returns>
    public bool RequestEndGame()
    {
        if (State != GameState.Paused)
            return false;

        Settle(GameEndReason.PlayerTerminated);
        return true;
    }

    /// <summary>读取当前单调时间，推进阶段与到期报价，检测死亡或兼容模式到期后结算。</summary>
    public void Advance()
    {
        if (State is GameState.Countdown or GameState.Trading)
            AdvanceTo(_clock());
    }

    /// <summary>把正在倒计时或交易的会话推进到给定时刻，供帧更新和暂停请求共用。</summary>
    /// <param name="now">与开盘时间基准可比较的单调时间，包含现实暂停时间。</param>
    private void AdvanceTo(TimeSpan now)
    {
        if (State == GameState.Countdown)
        {
            CountdownRemaining = _tradingStart - now;
            if (CountdownRemaining > TimeSpan.Zero)
                return;

            CountdownRemaining = TimeSpan.Zero;
            if (_human is not null)
                _market = new HumanSimulator(_human, _lifeConfig!, Config);
            State = GameState.Trading;
        }

        // 以预定开盘时刻计算经过时间。帧延迟跨过开盘时，首帧直接补上应公开的行情。
        long elapsedTicks = Math.Clamp((now - _tradingStart).Ticks, TradingElapsed.Ticks, ReferenceDuration.Ticks);
        TradingElapsed = TimeSpan.FromTicks(elapsedTicks);
        _market!.Advance(TradingElapsed);
        if (Life?.State is { DeathCause: { } cause, DeathTime: { } deathTime })
        {
            // 低帧率可能跨过死亡时点，结算应使用实际死亡时长。
            TradingElapsed = deathTime;
            Settle(cause);
        }
        else if (_human is null && TradingElapsed == Config.TradingDuration)
            Settle(GameEndReason.TimeExpired);
    }

    /// <summary>根据当前阶段和最近公开报价判断交易是否可用，供按钮状态查询。</summary>
    /// <param name="side">要检查的买卖方向。</param>
    /// <returns>处于交易阶段且账户可按当前报价成交时为 <see langword="true"/>。</returns>
    /// <remarks>查询沿用已推进的状态。实际交易通过 <see cref="TryTrade"/> 重新同步时钟并校验。</remarks>
    public bool CanTrade(TradeSide side) => State == GameState.Trading && _account.CanTrade(side, _market!.Price);

    /// <summary>同步时间与报价，再尝试执行一笔配置份数的买入或卖出。</summary>
    /// <param name="side">玩家请求的买卖方向。</param>
    /// <returns>成功时返回逐笔成交记录。阶段或账户条件不允许成交时返回 <see langword="null"/>。</returns>
    public TradeRecord? TryTrade(TradeSide side)
    {
        // 点击可能先于下一帧到达。先同步报价和死亡状态，再按当前正价尝试成交。
        Advance();
        return State == GameState.Trading
            ? _account.TryTrade(side, _market!.Price, TradingElapsed, MarketIndex)
            : null;
    }

    /// <summary>冻结行情和账户。死亡终止估值归零，主动结束按最后公开价估值。</summary>
    /// <param name="reason">已判定的死亡、主动结束或兼容模式到期原因。</param>
    private void Settle(GameEndReason reason)
    {
        if (Settlement is not null)
            return;

        decimal lastPrice = _market?.Price ?? Config.InitialPrice;
        var prices = PublishedPrices;
        decimal valuation = lastPrice;
        if (reason is GameEndReason.CausalExhaustion or GameEndReason.NaturalLifespanLimit)
        {
            valuation = 0m;
            // 两个终止点共用死亡时刻，结算图画出垂直归零。市场与成交记录沿用真实的正价历史。
            prices = Array.AsReadOnly(prices.Concat(new[]
            {
                new PricePoint(TradingElapsed, lastPrice), new PricePoint(TradingElapsed, 0m)
            }).ToArray());
        }
        Settlement = new(_account.Snapshot(valuation), prices, Trades, reason, TradingElapsed, ReferenceDuration,
            lastPrice, Life?.State.Age ?? 0m);
        PreviousState = null;
        _pausedAt = TimeSpan.Zero;
        CountdownRemaining = TimeSpan.Zero;
        State = GameState.Settlement;
    }

    /// <summary>恢复初始现金，并清除本局的市场、计时和结算引用。调用方决定接下来的阶段。</summary>
    private void ClearRound()
    {
        _account = new(Config);
        _market = null;
        _tradingStart = TimeSpan.Zero;
        _pausedAt = TimeSpan.Zero;
        PreviousState = null;
        TradingElapsed = TimeSpan.Zero;
        CountdownRemaining = TimeSpan.Zero;
        Settlement = null;
    }
}

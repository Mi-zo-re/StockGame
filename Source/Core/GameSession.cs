namespace StockPrototype.Core;

/// <summary>单局游戏的生命周期阶段。</summary>
public enum GameState
{
    /// <summary>主界面等待玩家开局。</summary>
    Ready,
    /// <summary>行情已准备好，等待倒计时结束。</summary>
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
    /// <summary>正式交易达到配置的截止时间。</summary>
    TimeExpired,
    /// <summary>玩家在暂停菜单中主动结束本局。</summary>
    PlayerTerminated
}

/// <summary>结算时冻结的账户、已公开行情、成交记录、结束原因和时长。</summary>
public sealed class SettlementData
{
    /// <summary>保存结算账户与行情，复制成交列表以冻结本局记录。</summary>
    /// <param name="account">按最终报价估值的账户快照。</param>
    /// <param name="prices">市场模块复制的只读行情，截止到最后一笔已公开报价。</param>
    /// <param name="trades">按成交顺序排列的账户记录，可以是实时只读视图。</param>
    /// <param name="endReason">触发结算的原因。</param>
    /// <param name="actualTradingDuration">已进行的正式交易时长，排除倒计时与暂停。</param>
    /// <param name="configuredTradingDuration">本局原定的正式交易时长。</param>
    internal SettlementData(AccountSnapshot account, IReadOnlyList<PricePoint> prices, IReadOnlyList<TradeRecord> trades,
        GameEndReason endReason, TimeSpan actualTradingDuration, TimeSpan configuredTradingDuration)
    {
        Account = account;
        Prices = prices;
        // 行情已由市场模块复制。成交记录是账户列表的实时视图，结算时需要单独复制。
        Trades = Array.AsReadOnly(trades.ToArray());
        EndReason = endReason;
        ActualTradingDuration = actualTradingDuration;
        ConfiguredTradingDuration = configuredTradingDuration;
    }

    /// <summary>按结算报价估值后的账户快照。</summary>
    public AccountSnapshot Account { get; }
    /// <summary>从开盘到截止时刻的完整报价序列。</summary>
    public IReadOnlyList<PricePoint> Prices { get; }
    /// <summary>按发生顺序冻结的全部成功成交。</summary>
    public IReadOnlyList<TradeRecord> Trades { get; }
    /// <summary>本局是到时结束还是由玩家主动结束。</summary>
    public GameEndReason EndReason { get; }
    /// <summary>本局实际进行的正式交易时长。倒计时期间结束时为零。</summary>
    public TimeSpan ActualTradingDuration { get; }
    /// <summary>本局原定的正式交易时长。</summary>
    public TimeSpan ConfiguredTradingDuration { get; }
}

/// <summary>协调单局阶段、行情公开、买卖和结算，供 Godot 入口与独立测试使用。</summary>
public sealed class GameSession
{
    // 倒计时、报价和成交共用单调时钟，测试可注入手动推进的时间源。
    private readonly Func<TimeSpan> _clock;
    private readonly Func<GameConfig, int, IReadOnlyList<PricePoint>> _generatePrices;
    private TradingAccount _account;
    private MarketSimulator? _market;
    private TimeSpan _tradingStart;
    private TimeSpan _pausedAt;

    /// <summary>验证配置并创建处于等待状态的交易会话。</summary>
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
        _account = new(config);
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
    /// <summary>最近公开报价的零基索引。行情尚未初始化时为 <c>-1</c>。</summary>
    public int MarketIndex => _market?.Index ?? -1;
    /// <summary>截至当前索引的公开行情副本。等待开局时为空。</summary>
    public IReadOnlyList<PricePoint> PublishedPrices => _market?.Published ?? Array.Empty<PricePoint>();
    /// <summary>当前账户的成交记录只读视图，随着本局成交而更新。</summary>
    public IReadOnlyList<TradeRecord> Trades => _account.Trades;
    /// <summary>按最近公开报价估值的账户快照。行情尚未初始化时采用初始报价。</summary>
    public AccountSnapshot Account => _account.Snapshot(_market?.Price ?? Config.InitialPrice);
    /// <summary>本局结算快照，生成前以及离开本局后为 <see langword="null"/>。</summary>
    public SettlementData? Settlement { get; private set; }

    /// <summary>准备一局的新行情与账户，然后进入倒计时。</summary>
    /// <param name="seed">传给行情工厂的随机种子，用于重现报价序列。</param>
    /// <returns>等待或结算阶段成功开局时返回 <see langword="true"/>。已有一局进行时返回 <see langword="false"/>。</returns>
    /// <exception cref="ArgumentException">行情工厂返回的序列未通过市场校验。</exception>
    public bool Start(int seed)
    {
        if (State is not (GameState.Ready or GameState.Settlement))
            return false;

        var market = new MarketSimulator(Config, _generatePrices(Config, seed));
        ClearRound();
        _market = market;
        // 行情准备完成后才开始计时，给玩家完整的倒计时。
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
    /// <returns>进入暂停时为 <see langword="true"/>。当前阶段不允许暂停或已到截止时间时为 <see langword="false"/>。</returns>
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

    /// <summary>读取当前单调时间，推进阶段与已到时的报价，并在交易截止时生成结算快照。</summary>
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
            State = GameState.Trading;
        }

        // 以预定开盘时刻计算经过时间。帧延迟跨过开盘时，首帧直接补上应公开的行情。
        long elapsedTicks = Math.Clamp((now - _tradingStart).Ticks, TradingElapsed.Ticks, Config.TradingDuration.Ticks);
        TradingElapsed = TimeSpan.FromTicks(elapsedTicks);
        _market!.Advance(TradingElapsed);
        if (TradingElapsed == Config.TradingDuration)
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
        // 点击可能先于下一帧到达。先补齐行情，若已截止则直接进入结算。
        Advance();
        return State == GameState.Trading
            ? _account.TryTrade(side, _market!.Price, TradingElapsed, MarketIndex)
            : null;
    }

    /// <summary>冻结当前行情及按最后一笔公开报价估值的账户，并结束本局。只接受一次结算。</summary>
    /// <param name="reason">触发结算的原因，由截止时间或玩家请求确定。</param>
    private void Settle(GameEndReason reason)
    {
        if (Settlement is not null)
            return;

        Settlement = new(Account, _market!.Published, Trades, reason, TradingElapsed, Config.TradingDuration);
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

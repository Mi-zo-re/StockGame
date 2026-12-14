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
    Settlement
}

/// <summary>交易截止时冻结的账户、完整行情和逐笔成交记录。</summary>
public sealed class SettlementData
{
    /// <summary>保存结算账户与行情，复制成交列表以冻结本局记录。</summary>
    /// <param name="account">按最终报价估值的账户快照。</param>
    /// <param name="prices">已由市场模块复制的完整只读行情，包含截止时刻的报价。</param>
    /// <param name="trades">按成交顺序排列的账户记录，可以是实时只读视图。</param>
    internal SettlementData(AccountSnapshot account, IReadOnlyList<PricePoint> prices, IReadOnlyList<TradeRecord> trades)
    {
        Account = account;
        Prices = prices;
        // 行情已由市场模块复制。成交记录是账户列表的实时视图，结算时需要单独复制。
        Trades = Array.AsReadOnly(trades.ToArray());
    }

    /// <summary>按结算报价估值后的账户快照。</summary>
    public AccountSnapshot Account { get; }
    /// <summary>从开盘到截止时刻的完整报价序列。</summary>
    public IReadOnlyList<PricePoint> Prices { get; }
    /// <summary>按发生顺序冻结的全部成功成交。</summary>
    public IReadOnlyList<TradeRecord> Trades { get; }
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
    /// <summary>自开盘起经过的时间，倒计时期间为零，结算时停在配置的交易时长。</summary>
    public TimeSpan TradingElapsed { get; private set; }
    /// <summary>最近一次更新时距离开盘的时间，倒计时以外为零。</summary>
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

    /// <summary>读取当前单调时间，推进阶段与已到时的报价，并在交易截止时生成结算快照。</summary>
    public void Advance()
    {
        if (State is GameState.Ready or GameState.Settlement)
            return;

        var now = _clock();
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
        {
            // 此时已公开最终报价，快照中的剩余持仓也按该报价估值。
            Settlement = new(Account, _market.Published, Trades);
            State = GameState.Settlement;
        }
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

    /// <summary>恢复初始现金，并清除本局的市场、计时和结算引用。调用方决定接下来的阶段。</summary>
    private void ClearRound()
    {
        _account = new(Config);
        _market = null;
        _tradingStart = TimeSpan.Zero;
        TradingElapsed = TimeSpan.Zero;
        CountdownRemaining = TimeSpan.Zero;
        Settlement = null;
    }
}

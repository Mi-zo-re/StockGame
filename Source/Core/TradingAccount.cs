namespace StockPrototype.Core;

/// <summary>资产买入和卖出的交易方向。</summary>
public enum TradeSide
{
    /// <summary>从现金扣除成交金额，增加持仓。</summary>
    Buy,
    /// <summary>减少持仓，将成交金额计入现金。</summary>
    Sell
}

/// <summary>一笔成功成交的不可变记录，用于历史清单、图表标记与结算。</summary>
/// <param name="Id">本局成交序号，从 1 开始。</param>
/// <param name="Time">买卖成交时距开盘的时间，可落在两笔报价之间。</param>
/// <param name="MarketIndex">成交时采用的公开报价的零基索引。</param>
/// <param name="Side">成交方向。</param>
/// <param name="Quantity">此次成交的资产份数。</param>
/// <param name="Price">成交时每份资产的报价，单位为元。</param>
/// <param name="Amount">报价乘以成交份数得到的金额，单位为元。</param>
/// <param name="CashBefore">成交前的现金余额，单位为元。</param>
/// <param name="CashAfter">成交后的现金余额，单位为元。</param>
/// <param name="PositionBefore">成交前持有的资产份数。</param>
/// <param name="PositionAfter">成交后持有的资产份数。</param>
/// <param name="RealizedPnL">本次成交计入的已实现盈亏。买入时为零。</param>
public readonly record struct TradeRecord(
    int Id, TimeSpan Time, int MarketIndex, TradeSide Side, int Quantity,
    decimal Price, decimal Amount, decimal CashBefore, decimal CashAfter,
    int PositionBefore, int PositionAfter, decimal RealizedPnL);

/// <summary>按指定报价估值的账户状态副本，提供可直接计算的权益与盈亏。</summary>
/// <param name="InitialCapital">本局起始现金，单位为元。</param>
/// <param name="Cash">快照时点可用现金，单位为元。</param>
/// <param name="PositionCount">快照时点持有的资产份数。</param>
/// <param name="MaxPosition">允许同时持有的最大资产份数。</param>
/// <param name="AverageCost">剩余持仓的单位加权平均成本，空仓时为零。</param>
/// <param name="MarketPrice">该快照采用的单份资产估值报价，单位为元。</param>
/// <param name="RealizedPnL">本局已完成卖出累计确认的盈亏，单位为元。</param>
/// <param name="TotalBuyAmount">本局所有买入累计支出，单位为元。</param>
/// <param name="TotalSellAmount">本局所有卖出累计收入，单位为元。</param>
/// <param name="BuyCount">本局成功买入的笔数。</param>
/// <param name="SellCount">本局成功卖出的笔数。</param>
public readonly record struct AccountSnapshot(
    decimal InitialCapital, decimal Cash, int PositionCount, int MaxPosition,
    decimal AverageCost, decimal MarketPrice, decimal RealizedPnL,
    decimal TotalBuyAmount, decimal TotalSellAmount, int BuyCount, int SellCount)
{
    /// <summary>按快照报价计算的剩余持仓市值。</summary>
    public decimal PositionValue => PositionCount * MarketPrice;
    /// <summary>现金与持仓市值之和。</summary>
    public decimal TotalEquity => Cash + PositionValue;
    /// <summary>剩余持仓市值相对其成本的盈亏。</summary>
    public decimal UnrealizedPnL => PositionCount * (MarketPrice - AverageCost);
    /// <summary>账户总权益相对本局初始资金的增减额。</summary>
    public decimal TotalPnL => TotalEquity - InitialCapital;
    /// <summary>总盈亏除以初始资金后的百分数，例如 <c>2.5</c> 表示 2.5%。</summary>
    public decimal ReturnRate => TotalPnL / InitialCapital * 100m;
}

/// <summary>维护现金、持仓、平均成本和逐笔成交，执行单笔交易的账户校验。</summary>
internal sealed class TradingAccount
{
    private readonly GameConfig _config;
    private readonly List<TradeRecord> _trades = new();
    private decimal _cash;
    private int _position;
    private decimal _averageCost;
    private decimal _realizedPnL;
    private decimal _totalBuy;
    private decimal _totalSell;
    private int _buyCount;
    private int _sellCount;

    /// <summary>用初始现金和空仓创建账户，并建立成交记录的只读视图。</summary>
    /// <param name="config">已校验的资金、单笔份数和持仓上限配置。</param>
    public TradingAccount(GameConfig config)
    {
        _config = config;
        _cash = config.InitialCapital;
        Trades = _trades.AsReadOnly();
    }

    /// <summary>随成功成交更新的只读视图，顺序与成交序号一致。</summary>
    public IReadOnlyList<TradeRecord> Trades { get; }

    /// <summary>检查给定报价和当前账户能否完成一笔固定份数的交易。</summary>
    /// <param name="side">要校验的交易方向。</param>
    /// <param name="price">单份资产的成交报价，单位为元。</param>
    /// <returns>报价有效，且现金、持仓和上限满足该方向的要求时为 <see langword="true"/>。</returns>
    public bool CanTrade(TradeSide side, decimal price)
    {
        return price > 0m && (side switch
        {
            TradeSide.Buy => _position <= _config.MaxPosition - _config.TradeQuantity
                && _cash >= price * _config.TradeQuantity,
            TradeSide.Sell => _position >= _config.TradeQuantity,
            _ => false
        });
    }

    /// <summary>通过账户校验后执行一笔买卖，更新余额、持仓和成交记录。</summary>
    /// <param name="side">本次买卖方向。</param>
    /// <param name="price">本次采用的每份资产报价，单位为元。</param>
    /// <param name="time">提交交易时距开盘的时间，用于历史记录和图表。</param>
    /// <param name="index">采用的市场报价的零基索引。</param>
    /// <returns>成功时为新增成交记录。拒绝时为 <see langword="null"/>，账户数据保持原值。</returns>
    public TradeRecord? TryTrade(TradeSide side, decimal price, TimeSpan time, int index)
    {
        if (!CanTrade(side, price))
            return null;

        int quantity = _config.TradeQuantity;
        decimal amount = price * quantity;
        decimal cashBefore = _cash;
        int positionBefore = _position;
        decimal realized = 0m;

        if (side == TradeSide.Buy)
        {
            _cash -= amount;
            _position += quantity;
            // 以新旧仓位的总成本求移动加权平均，金额只在展示时按报价精度格式化。
            _averageCost = (positionBefore * _averageCost + amount) / _position;
            _totalBuy += amount;
            _buyCount++;
        }
        else
        {
            _cash += amount;
            _position -= quantity;
            // 用成交前的平均成本结转本次卖出的收益。只卖掉一部分时，剩余仓位保持同一单位成本。
            realized = quantity * (price - _averageCost);
            _realizedPnL += realized;
            _totalSell += amount;
            _sellCount++;
            if (_position == 0)
                _averageCost = 0m;
        }

        var trade = new TradeRecord(_trades.Count + 1, time, index, side, quantity, price,
            amount, cashBefore, _cash, positionBefore, _position, realized);
        _trades.Add(trade);
        return trade;
    }

    /// <summary>复制账户余额、成本和成交统计，并关联本次用于估值的报价。</summary>
    /// <param name="price">当前报价或结算报价，单位为元。</param>
    /// <returns>用于计算市值、权益和盈亏，不随账户后续交易更新的值类型快照。</returns>
    public AccountSnapshot Snapshot(decimal price) => new(
        _config.InitialCapital, _cash, _position, _config.MaxPosition, _averageCost, price,
        _realizedPnL, _totalBuy, _totalSell, _buyCount, _sellCount);
}

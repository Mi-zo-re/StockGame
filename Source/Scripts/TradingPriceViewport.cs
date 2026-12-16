using StockPrototype.Core;

namespace StockPrototype.Presentation;

/// <summary>实时交易图中，报价突破纵轴死区后的跟随方式。</summary>
internal enum PriceFollowMode
{
    /// <summary>移动观察中心，直到当前报价恰好落在所突破一侧的死区边界。</summary>
    MinimumFollow,
    /// <summary>把当前报价直接设为观察中心，使报价点回到死区中央。</summary>
    Recenter
}

/// <summary>从连续的公开报价维护实时图纵轴的逻辑中心与绘制中心。</summary>
/// <remarks>逻辑中心用于判断报价是否突破死区，绘制中心决定所有图表元素的可见价格范围。关闭平滑时两者同步更新。</remarks>
internal sealed class TradingPriceViewport
{
    private readonly decimal _visibleRange;
    private readonly decimal _deadZone;
    private readonly PriceFollowMode _mode;
    private readonly TimeSpan _smoothingDuration;
    private int _nextIndex;
    private decimal _transitionOrigin;
    private TimeSpan _transitionStart;

    /// <summary>创建纵轴窗口，并将观察中心定位到开盘报价。</summary>
    /// <param name="initialPrice">本局开盘报价。</param>
    /// <param name="visibleRange">纵轴显示半跨度，单位为元。</param>
    /// <param name="deadZone">死区半跨度，单位为元，须小于显示半跨度。</param>
    /// <param name="mode">突破死区后采用的跟随方式。</param>
    /// <param name="smoothingDuration">绘制中心的过渡时长。零表示同步更新。</param>
    /// <exception cref="ArgumentOutOfRangeException">显示半跨度非正数，死区半跨度超出有效范围，或平滑时长小于零。</exception>
    public TradingPriceViewport(decimal initialPrice, decimal visibleRange, decimal deadZone,
        PriceFollowMode mode, TimeSpan smoothingDuration)
    {
        if (visibleRange <= 0m)
            throw new ArgumentOutOfRangeException(nameof(visibleRange));
        if (deadZone < 0m || deadZone >= visibleRange)
            throw new ArgumentOutOfRangeException(nameof(deadZone));
        if (smoothingDuration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(smoothingDuration));
        _visibleRange = visibleRange;
        _deadZone = deadZone;
        _mode = mode;
        _smoothingDuration = smoothingDuration;
        Reset(initialPrice);
    }

    /// <summary>用于比较后续报价与死区边界的中心价。</summary>
    public decimal LogicalCenterPrice { get; private set; }
    /// <summary>当前实际绘制使用的中心价。</summary>
    public decimal RenderCenterPrice { get; private set; }
    /// <summary>实际绘制的最低价格坐标。</summary>
    public decimal VisiblePriceMin => RenderCenterPrice - _visibleRange;
    /// <summary>实际绘制的最高价格坐标。</summary>
    public decimal VisiblePriceMax => RenderCenterPrice + _visibleRange;

    /// <summary>重置观察中心、报价游标与平滑状态。</summary>
    /// <param name="initialPrice">新局的开盘报价。</param>
    public void Reset(decimal initialPrice)
    {
        LogicalCenterPrice = RenderCenterPrice = _transitionOrigin = initialPrice;
        _nextIndex = 0;
        _transitionStart = TimeSpan.Zero;
    }

    /// <summary>依序处理已公开的新报价，再把绘制中心更新到当前交易时刻。</summary>
    /// <param name="publishedPrices">从开盘起的累积报价，按游戏时间递增。每次调用保留此前序列及索引，可在末尾附加新报价。</param>
    /// <param name="elapsed">自开盘经过的时间。仅消费已到时的报价，结算后传入固定的截止时间。</param>
    /// <remarks>按每笔报价的发布时间推进动画。即使一帧补发多笔报价，观察窗口也会依次处理经过的峰值和低点。</remarks>
    public void Advance(IReadOnlyList<PricePoint> publishedPrices, TimeSpan elapsed)
    {
        while (_nextIndex < publishedPrices.Count && publishedPrices[_nextIndex].Time <= elapsed)
        {
            var point = publishedPrices[_nextIndex++];
            UpdateRenderCenter(point.Time);
            var difference = point.Price - LogicalCenterPrice;
            if (Math.Abs(difference) > _deadZone)
            {
                _transitionOrigin = RenderCenterPrice;
                _transitionStart = point.Time;
                LogicalCenterPrice = _mode == PriceFollowMode.Recenter
                    ? point.Price
                    : point.Price - Math.Sign(difference) * _deadZone;
            }

            // 极端跳价直接推进绘制中心，使刚公开的报价仍位于图中。
            if (point.Price < VisiblePriceMin || point.Price > VisiblePriceMax)
                _transitionOrigin = RenderCenterPrice = LogicalCenterPrice;
        }

        UpdateRenderCenter(elapsed);
    }

    /// <summary>以十进制金额比较持仓均价与实际绘制边界。</summary>
    /// <param name="averageCost">账户提供的未舍入持仓均价，单位为元。</param>
    /// <returns>超出上边界为 1，超出下边界为 -1，范围内或恰在边界时为 0。</returns>
    /// <remarks>调用方根据持仓数量决定是否隐藏指示器，并根据未实现盈亏决定颜色。</remarks>
    public int CostRangeSide(decimal averageCost)
    {
        if (averageCost > VisiblePriceMax)
            return 1;
        return averageCost < VisiblePriceMin ? -1 : 0;
    }

    /// <summary>按本次过渡的起点、目标和已过时间更新绘制中心。</summary>
    /// <param name="time">自开盘起的时间，可为本帧交易时刻或某笔报价的发布时间。</param>
    private void UpdateRenderCenter(TimeSpan time)
    {
        if (_smoothingDuration == TimeSpan.Zero || _transitionOrigin == LogicalCenterPrice)
        {
            RenderCenterPrice = LogicalCenterPrice;
            return;
        }

        var progress = Math.Clamp((decimal)(time - _transitionStart).Ticks / _smoothingDuration.Ticks, 0m, 1m);
        RenderCenterPrice = _transitionOrigin + (LogicalCenterPrice - _transitionOrigin) * progress;
    }
}

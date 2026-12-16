namespace StockPrototype.Presentation;

/// <summary>统一维护交易图和侧栏全局图的展示参数。</summary>
internal sealed class ChartSettings
{
    /// <summary>实时图横轴的固定跨度，单位为秒。开盘前和当前时刻之后的空白也计入跨度。</summary>
    public required double HorizontalVisibleDuration { get; init; }
    /// <summary>开盘报价在绘图区内从左往右的位置比例，默认 0.20。</summary>
    public required double HorizontalInitialPositionRatio { get; init; }
    /// <summary>开始滚动后现价点的横向位置比例，须大于初始比例，默认 0.80。</summary>
    public required double HorizontalFollowPositionRatio { get; init; }
    /// <summary>从纵轴绘制中心到任一边缘的价格跨度，单位为元。默认总跨度为 40 元。</summary>
    public required decimal VerticalVisibleRange { get; init; }
    /// <summary>逻辑中心两侧各自的死区半宽，单位为元。报价恰在边界时保持中心原位。</summary>
    public required decimal VerticalDeadZoneRange { get; init; }
    /// <summary>报价越过纵轴死区后应用的中心更新策略。</summary>
    public required PriceFollowMode VerticalFollowMode { get; init; }
    /// <summary>启用时逐帧将纵轴绘制中心向逻辑中心平滑推进。默认关闭。</summary>
    public required bool EnableVerticalSmoothing { get; init; }
    /// <summary>启用平滑时，从当前绘制中心到新逻辑中心的过渡时长。</summary>
    public required TimeSpan VerticalSmoothingDuration { get; init; }
    /// <summary>控制是否展示死区阴影、跟随参考线和当前坐标范围。</summary>
    public required bool ShowDeadZoneDebug { get; init; }
    /// <summary>实时图相邻绝对时间刻度的间隔，单位为秒。</summary>
    public required double TradingChartTimeGridInterval { get; init; }
    /// <summary>实时图相邻常规价格刻度的间隔，单位为元。现价另有独立刻度。</summary>
    public required double TradingChartPriceGridInterval { get; init; }
    /// <summary>全局图在侧栏中请求的高度比例。布局会优先满足控件的最小高度。</summary>
    public required double OverviewChartHeightRatio { get; init; }
    /// <summary>控制是否在成本虚线或越界箭头旁标注真实均价。</summary>
    public required bool ShowPositionCostLabel { get; init; }
    /// <summary>控制成本标签中是否附加持仓收益率。仅在持仓与均价有效时计算。</summary>
    public required bool ShowPositionReturnRate { get; init; }
    /// <summary>控制是否在侧栏全局图中高亮实时图实际观察的时间范围。</summary>
    public required bool ShowOverviewViewportIndicator { get; init; }

    /// <summary>验证图表范围、刻度和比例，确保参数可用于绘制。</summary>
    /// <exception cref="ArgumentOutOfRangeException">范围、比例或刻度无效。</exception>
    public void Validate()
    {
        if (!double.IsFinite(HorizontalVisibleDuration) || HorizontalVisibleDuration <= 0)
            throw new ArgumentOutOfRangeException(nameof(HorizontalVisibleDuration));
        if (!double.IsFinite(HorizontalInitialPositionRatio) || !double.IsFinite(HorizontalFollowPositionRatio)
            || HorizontalInitialPositionRatio < 0 || HorizontalFollowPositionRatio > 1
            || HorizontalInitialPositionRatio >= HorizontalFollowPositionRatio)
            throw new ArgumentOutOfRangeException(nameof(HorizontalFollowPositionRatio));
        if (VerticalVisibleRange <= 0 || VerticalDeadZoneRange < 0 || VerticalDeadZoneRange >= VerticalVisibleRange)
            throw new ArgumentOutOfRangeException(nameof(VerticalDeadZoneRange));
        if (VerticalSmoothingDuration < TimeSpan.Zero || (EnableVerticalSmoothing && VerticalSmoothingDuration == TimeSpan.Zero))
            throw new ArgumentOutOfRangeException(nameof(VerticalSmoothingDuration));
        if (!double.IsFinite(TradingChartTimeGridInterval) || TradingChartTimeGridInterval <= 0
            || !double.IsFinite(TradingChartPriceGridInterval) || TradingChartPriceGridInterval <= 0)
            throw new ArgumentOutOfRangeException(nameof(TradingChartTimeGridInterval), "Chart grid intervals must be positive.");
        if (!double.IsFinite(OverviewChartHeightRatio) || OverviewChartHeightRatio <= 0 || OverviewChartHeightRatio >= 1)
            throw new ArgumentOutOfRangeException(nameof(OverviewChartHeightRatio));
    }
}

namespace StockPrototype.Presentation;

/// <summary>统一维护交易图和侧栏全局图的展示参数。</summary>
internal static class ChartSettings
{
    /// <summary>实时图横轴的固定跨度，单位为秒。开盘前和当前时刻之后的空白也计入跨度。</summary>
    public static double HorizontalVisibleDuration { get; } = 30;
    /// <summary>开盘报价在绘图区内从左往右的位置比例，默认 0.20。</summary>
    public static double HorizontalInitialPositionRatio { get; } = 0.20;
    /// <summary>开始滚动后现价点的横向位置比例，须大于初始比例，默认 0.80。</summary>
    public static double HorizontalFollowPositionRatio { get; } = 0.80;
    /// <summary>从纵轴绘制中心到任一边缘的价格跨度，单位为元。默认总跨度为 40 元。</summary>
    public const decimal VerticalVisibleRange = 20m;
    /// <summary>逻辑中心两侧各自的死区半宽，单位为元。报价恰在边界时保持中心原位。</summary>
    public const decimal VerticalDeadZoneRange = 5m;
    /// <summary>报价越过纵轴死区后应用的中心更新策略。</summary>
    public const PriceFollowMode VerticalFollowMode = PriceFollowMode.MinimumFollow;
    /// <summary>启用时逐帧将纵轴绘制中心向逻辑中心平滑推进。默认关闭。</summary>
    public static bool EnableVerticalSmoothing { get; } = false;
    /// <summary>启用平滑时，从当前绘制中心到新逻辑中心的过渡时长。</summary>
    public static TimeSpan VerticalSmoothingDuration { get; } = TimeSpan.FromSeconds(0.15);
    /// <summary>控制是否展示死区阴影、跟随参考线和当前坐标范围。</summary>
    public const bool ShowDeadZoneDebug = false;
    /// <summary>实时图相邻绝对时间刻度的间隔，单位为秒。</summary>
    public const double TradingChartTimeGridInterval = 5;
    /// <summary>实时图相邻常规价格刻度的间隔，单位为元。现价另有独立刻度。</summary>
    public const double TradingChartPriceGridInterval = 10;
    /// <summary>全局图在侧栏中请求的高度比例。布局会优先满足控件的最小高度。</summary>
    public const double OverviewChartHeightRatio = 0.30;
    /// <summary>控制是否在成本虚线或越界箭头旁标注真实均价。</summary>
    public const bool ShowPositionCostLabel = true;
    /// <summary>控制成本标签中是否附加持仓收益率。仅在持仓与均价有效时计算。</summary>
    public static bool ShowPositionReturnRate { get; } = false;
    /// <summary>控制是否在侧栏全局图中高亮实时图实际观察的时间范围。</summary>
    public const bool ShowOverviewViewportIndicator = true;

    /// <summary>在图表读取配置前校验横轴范围与位置比例。</summary>
    static ChartSettings() => ValidateHorizontal();

    /// <summary>验证横轴窗口时长与两个位置比例的顺序和范围。</summary>
    /// <exception cref="ArgumentOutOfRangeException">时长非正数，或位置比例不在有效顺序及范围内。</exception>
    private static void ValidateHorizontal()
    {
        if (!double.IsFinite(HorizontalVisibleDuration) || HorizontalVisibleDuration <= 0)
            throw new ArgumentOutOfRangeException(nameof(HorizontalVisibleDuration));
        if (!double.IsFinite(HorizontalInitialPositionRatio) || !double.IsFinite(HorizontalFollowPositionRatio)
            || HorizontalInitialPositionRatio < 0 || HorizontalFollowPositionRatio > 1
            || HorizontalInitialPositionRatio >= HorizontalFollowPositionRatio)
            throw new ArgumentOutOfRangeException(nameof(HorizontalFollowPositionRatio));
    }
}

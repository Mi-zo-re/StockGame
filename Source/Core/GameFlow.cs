namespace StockPrototype.Core;

/// <summary>应用入口、人类筛选和已创建单轮之间的上层阶段。</summary>
internal enum GameFlowStage
{
    /// <summary>应用入口，当前没有 Run。</summary>
    MainMenu,
    /// <summary>Run 已建立，等待从候选池确认人类。</summary>
    HumanSelection,
    /// <summary>确认后由单轮会话处理准备、倒计时、交易与结算。</summary>
    RoundActive
}

/// <summary>从开始游戏到回到主界面的一次挑战的初始数据。</summary>
/// <param name="RunId">本次挑战的唯一身份。</param>
/// <param name="RunSeed">生成本次挑战候选池的种子。</param>
/// <param name="InitialCapital">每次独立交易恢复到的起始资金。</param>
/// <param name="RoundIndex">本次挑战的轮次编号，从一开始。</param>
internal sealed record RunContext(Guid RunId, int RunSeed, decimal InitialCapital, int RoundIndex);

/// <summary>确认人类后锁定的本轮配置。交易运行数据由单轮会话持有。</summary>
/// <param name="Human">从候选池复制的人类初始配置。</param>
/// <param name="TradingConfig">用人类初值及本次挑战资金派生的交易配置。</param>
internal sealed record RoundContext(HumanProfile Human, GameConfig TradingConfig);

/// <summary>持有 Run、候选池和确认后的 Round，单轮时钟及订单状态由交易会话维护。</summary>
/// <param name="game">已校验的游戏配置，供候选价格与本轮账户使用。</param>
/// <param name="settings">已校验的人类候选生成区间及数量。</param>
internal sealed class GameFlow(GameConfig game, HumanGenerationSettings settings)
{
    private HumanGenerator? _generator;

    /// <summary>当前上层阶段，从本次挑战和轮次是否存在得出。</summary>
    public GameFlowStage Stage => Round is not null ? GameFlowStage.RoundActive
        : Run is not null ? GameFlowStage.HumanSelection : GameFlowStage.MainMenu;
    /// <summary>当前挑战，主界面时为空。</summary>
    public RunContext? Run { get; private set; }
    /// <summary>当前确认的轮次，确认前为空。</summary>
    public RoundContext? Round { get; private set; }
    /// <summary>筛选阶段的只读候选池。</summary>
    public IReadOnlyList<HumanProfile> Candidates { get; private set; } = Array.Empty<HumanProfile>();
    /// <summary>当前池中选中的人类编号，未选择时为空字符串。</summary>
    public string SelectedHumanId { get; private set; } = string.Empty;

    /// <summary>从主界面初始化挑战及初始候选池。调用者须先校验配置。</summary>
    /// <param name="seed">本次挑战的候选生成种子。</param>
    /// <returns>成功开始时为真。已有有效挑战时保持原有状态并返回假。</returns>
    public bool StartRun(int seed)
    {
        if (Run is not null)
            return false;

        var generator = new HumanGenerator(settings, game, seed);
        Candidates = generator.Generate(settings.CandidateCount);
        _generator = generator;
        Run = new(Guid.NewGuid(), seed, game.InitialCapital, 1);
        return true;
    }

    /// <summary>重新生成全部候选并清除旧选择，沿用本次挑战的随机序列。</summary>
    /// <returns>在筛选阶段刷新成功时为真。</returns>
    public bool RefreshCandidates()
    {
        if (Stage != GameFlowStage.HumanSelection)
            return false;

        Candidates = _generator!.Generate(settings.CandidateCount);
        SelectedHumanId = string.Empty;
        return true;
    }

    /// <summary>将当前池中的一个候选设置为唯一选中项。</summary>
    /// <param name="humanId">界面所选候选人的编号。</param>
    /// <returns>有效且改变选择时为真。失效候选或重复选择返回假。</returns>
    public bool SelectHuman(string humanId)
    {
        if (Stage != GameFlowStage.HumanSelection || humanId == SelectedHumanId
            || !Candidates.Any(candidate => candidate.HumanId == humanId))
            return false;

        SelectedHumanId = humanId;
        return true;
    }

    /// <summary>重新核对选中项，锁定人类和交易配置，然后释放候选池。</summary>
    /// <returns>新建的轮次配置。选中项无效或已有轮次时为空。</returns>
    public RoundContext? ConfirmHuman()
    {
        if (Stage != GameFlowStage.HumanSelection)
            return null;

        var selected = Candidates.FirstOrDefault(candidate => candidate.HumanId == SelectedHumanId);
        if (selected is null)
            return null;

        // 候选池只在筛选阶段有效。单轮从这份锁定的配置创建会话和出生状态。
        Round = new(selected with { }, game with { InitialCapital = Run!.InitialCapital, InitialPrice = selected.InitialValue });
        ClearSelection();
        return Round;
    }

    /// <summary>结束已放弃或已结算的挑战。调用者负责检查活动单轮已允许退出并释放其会话。</summary>
    public void EndRun()
    {
        Round = null;
        Run = null;
        ClearSelection();
    }

    /// <summary>释放候选池、选中项及其生成器。</summary>
    private void ClearSelection()
    {
        _generator = null;
        Candidates = Array.Empty<HumanProfile>();
        SelectedHumanId = string.Empty;
    }
}

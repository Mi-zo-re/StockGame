using Godot;
using StockPrototype.Core;
using ViewData = Godot.Collections.Dictionary;

/// <summary>连接上层游戏流程、单轮控制器及界面，协调挑战和交易会话的创建与释放。</summary>
public partial class GameFlowController : Node
{
    /// <summary>在上层阶段、候选池或选择变化时通知界面读取快照。</summary>
    [Signal] public delegate void FlowChangedEventHandler();

    private GameController _trading = null!;
    private GameFlow? _flow;

    /// <summary>场景中的单轮控制器读取配置后，创建处于主界面的上层流程。</summary>
    /// <remarks>主场景将单轮控制器排在本节点之前，保证读取的是启动校验通过的配置。</remarks>
    public override void _Ready()
    {
        _trading = GetNode<GameController>("../GameController");
        if (_trading.GameSettings is { } game)
            _flow = new(game, _trading.HumanSettings);
    }

    /// <summary>从主界面开始一次新挑战，生成候选池并通知界面进入筛选。</summary>
    public void StartRun()
    {
        if (_flow?.Stage != GameFlowStage.MainMenu || !_flow.StartRun(Random.Shared.Next()))
            return;

        var run = _flow.Run!;
        Log($"run started id={run.RunId} seed={run.RunSeed} round={run.RoundIndex} candidates={_flow.Candidates.Count}");
        EmitSignal(SignalName.FlowChanged);
    }

    /// <summary>从主界面正常关闭应用程序。</summary>
    public void ExitGame()
    {
        if (_flow?.Stage != GameFlowStage.MainMenu)
            return;

        Log("application exit requested");
        GetTree().Quit();
    }

    /// <summary>免费刷新筛选池并通知界面清除选中状态。</summary>
    public void RefreshCandidates()
    {
        if (_flow?.RefreshCandidates() != true)
            return;

        Log($"candidates refreshed run={_flow.Run!.RunId} count={_flow.Candidates.Count}");
        EmitSignal(SignalName.FlowChanged);
    }

    /// <summary>转交当前候选卡片的选择请求。</summary>
    /// <param name="humanId">界面所选候选人的编号。</param>
    public void SelectHuman(string humanId)
    {
        if (_flow?.SelectHuman(humanId) == true)
            EmitSignal(SignalName.FlowChanged);
    }

    /// <summary>确认并锁定有效选择，准备单轮交易会话后再切换页面。</summary>
    public void ConfirmHuman()
    {
        if (_flow?.ConfirmHuman() is not { } round)
            return;

        // 通知页面前先建立 Ready 会话，确保准备页能同时读取轮次配置和单轮视图。
        _trading.PrepareRound(round);
        Log($"round prepared run={_flow.Run!.RunId} round={_flow.Run.RoundIndex} human={round.Human.HumanId} "
            + $"seed={round.Human.HumanSeed} initial_price={_trading.Money(round.Human.InitialValue)}");
        EmitSignal(SignalName.FlowChanged);
    }

    /// <summary>筛选时放弃挑战，或在结算后先释放单轮再结束挑战并返回主界面。</summary>
    public void ReturnHome()
    {
        if (_flow?.Run is not { } run)
            return;
        // 筛选中的 Run 可以直接释放，正式轮次先交给交易控制器验证退出条件。
        if (_flow.Stage == GameFlowStage.RoundActive && !_trading.ReleaseSettledRound())
            return;

        _flow.EndRun();
        Log($"run ended id={run.RunId}");
        EmitSignal(SignalName.FlowChanged);
    }

    /// <summary>提供上层阶段、挑战、选择和当前轮次的人类配置。</summary>
    /// <returns>用于页面路由的快照。无挑战时身份为空，无当前人类时 <c>human</c> 为空字典。配置无效时返回空字典。</returns>
    public ViewData GetFlowView()
    {
        if (_flow is not { } flow)
            return new();

        var run = flow.Run;
        var candidates = new Godot.Collections.Array<ViewData>();
        foreach (var candidate in flow.Candidates)
            candidates.Add(HumanView(candidate));

        return new()
        {
            ["stage"] = flow.Stage.ToString(),
            ["run_id"] = run?.RunId.ToString() ?? string.Empty,
            ["run_seed"] = run?.RunSeed ?? 0,
            ["initial_capital"] = run is not null ? _trading.Money(run.InitialCapital) : string.Empty,
            ["round_index"] = run?.RoundIndex ?? 0,
            ["candidates"] = candidates,
            ["selected_human_id"] = flow.SelectedHumanId,
            ["human"] = flow.Round is { } round ? HumanView(round.Human) : new ViewData()
        };
    }

    /// <summary>将人类配置投影为视图字典，价格由交易控制器按配置精度格式化。</summary>
    /// <param name="human">候选或本轮已锁定的人类。</param>
    /// <returns>展示编号、价格和潜能数据的独立字典。</returns>
    private ViewData HumanView(HumanProfile human) => new()
    {
        ["human_id"] = human.HumanId,
        ["name"] = human.Name,
        ["initial_value"] = _trading.Money(human.InitialValue),
        ["base_floor_value"] = _trading.Money(human.BaseFloorValue),
        ["base_ceiling_value"] = _trading.Money(human.BaseCeilingValue),
        ["base_average_value"] = _trading.Money(human.BaseAverageValue),
        ["total_chaos_potential"] = human.TotalChaosPotential,
        ["human_seed"] = human.HumanSeed
    };

    /// <summary>在调试构建中记录挑战、候选和轮次转换。</summary>
    /// <param name="message">该次流程操作的诊断信息。</param>
    private static void Log(string message)
    {
        if (OS.IsDebugBuild())
            GD.Print($"[Flow] {message}");
    }
}

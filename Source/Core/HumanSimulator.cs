namespace StockPrototype.Core;

/// <summary>记录一次实际触发的事件，价值使用同一时点公开的新报价。</summary>
/// <param name="Definition">事件及文案定义。</param>
/// <param name="Age">触发时的模拟年龄。</param>
/// <param name="Time">触发时距开盘的时长。</param>
/// <param name="Price">触发后公开的混沌价值。</param>
internal sealed record LifeEventRecord(LifeEventDefinition Definition, decimal Age, TimeSpan Time, decimal Price);

/// <summary>一条持续效果的来源和生效区间。修正量由来源事件定义提供。</summary>
/// <param name="Source">带有锚点和波动修正量的来源事件。</param>
/// <param name="StartAge">触发效果的公开年龄。</param>
/// <param name="EndAge">到期年龄。首个达到或超过该年龄的报价步会先移除此效果。</param>
internal sealed record LifeEffect(LifeEventDefinition Source, decimal StartAge, decimal EndAge);

/// <summary>按时间记录的出生、报价更新或死亡状态。</summary>
/// <param name="Time">本条记录的交易时间。</param>
/// <param name="Age">本条记录对应的模拟年龄。</param>
/// <param name="Value">仍可用于历史积分的公开正价值。死亡记录保存最后有效价。</param>
/// <param name="RemainingPotential">本条记录时剩余潜能。</param>
/// <param name="Event">同一时点触发的事件。</param>
/// <param name="DeathCause">仅在死亡记录中填写。</param>
internal sealed record LifeSample(TimeSpan Time, decimal Age, decimal Value, decimal RemainingPotential,
    LifeEventRecord? Event, GameEndReason? DeathCause);

/// <summary>模拟器独占写入的动态状态，可由会话和离线测试读取。</summary>
internal sealed class HumanState
{
    /// <summary>当前实际年龄，包含尚未到报价点的区间。</summary>
    public decimal Age { get; internal set; }
    /// <summary>是否仍存活并能产生新报价。</summary>
    public bool IsAlive => DeathCause is null;
    /// <summary>最近公开的真实价值，即可交易报价。</summary>
    public decimal CurrentChaosValue { get; internal set; }
    /// <summary>当前报价步按年龄趋势计算的基础锚点。</summary>
    public decimal BaseValueAnchor { get; internal set; }
    /// <summary>叠加持续效果后的当前报价步锚点。</summary>
    public decimal CurrentValueAnchor { get; internal set; }
    /// <summary>当前报价步叠加效果后的波动参数。</summary>
    public decimal CurrentVolatility { get; internal set; }
    /// <summary>尚未兑现的潜能。</summary>
    public decimal RemainingChaosPotential { get; internal set; }
    /// <summary>当前已消耗潜能，也是价值随年龄积分的累计量。</summary>
    public decimal ConsumedChaosPotential { get; internal set; }
    /// <summary>按真实经过年龄加权的实际均价。出生时无实际历史均价。</summary>
    public decimal? HistoricalAverageValue => Age > 0m ? ConsumedChaosPotential / Age : null;
    /// <summary>已在当前报价步生效的效果。</summary>
    public required IReadOnlyList<LifeEffect> ActiveEffects { get; init; }
    /// <summary>包含出生、报价和终止记录的只读视图。</summary>
    public required IReadOnlyList<LifeSample> LifeHistory { get; init; }
    /// <summary>死亡原因。存活时为空。</summary>
    public GameEndReason? DeathCause { get; internal set; }
    /// <summary>死亡在交易时钟上的位置。存活时为空。</summary>
    public TimeSpan? DeathTime { get; internal set; }
}

/// <summary>根据同一逻辑时钟按需生成人生行情。玩家操作和渲染频率不会改变报价步及随机序列。</summary>
internal sealed class HumanSimulator : IRoundMarket
{
    private readonly HumanProfile _human;
    private readonly LifeSimulationConfig _config;
    private readonly int _priceDecimals;
    private readonly decimal _minimum;
    private readonly Random _noise;
    private readonly Random _schedule;
    private readonly Random _selection;
    private readonly List<PricePoint> _prices = new();
    private readonly List<LifeSample> _history = new();
    private readonly List<LifeEventRecord> _events = new();
    private readonly List<LifeEffect> _effects = new();
    private readonly HashSet<string> _occurred = new(StringComparer.Ordinal);
    // _elapsed 可落在两笔报价之间，积分基准始终留在 _lastQuote。
    private TimeSpan _elapsed;
    private TimeSpan _lastQuote;
    // 只累计已完成报价区间的价格 × 时钟刻度，最后再统一换算为价格 × 年龄。
    private decimal _committedValueTicks;
    private decimal _nextEventAge;

    /// <summary>以已选人类、交易精度和模拟配置初始化年龄零及首个正价。此时没有潜能消耗或事件。</summary>
    /// <param name="human">由 Run 锁定的人类初始配置，包含用于派生随机流的种子。</param>
    /// <param name="config">人生模拟配置，同样用于离线模拟。</param>
    /// <param name="game">提供交易最低价格及报价精度。</param>
    /// <exception cref="ArgumentException">配置或已选人类的初值、基础价值范围、潜能预算无效。</exception>
    public HumanSimulator(HumanProfile human, LifeSimulationConfig config, GameConfig game)
    {
        config.Validate(game);
        _human = human;
        _config = config;
        _priceDecimals = game.PriceDecimalPlaces;
        _minimum = Math.Max(game.MinimumPrice, config.MinimumLiveValue);
        if (human.InitialValue < _minimum || human.InitialValue > config.SafetyMaximumValue
            || decimal.Round(human.InitialValue, _priceDecimals) != human.InitialValue
            || human.BaseFloorValue < game.MinimumPrice || human.BaseCeilingValue <= human.BaseFloorValue
            || human.BaseAverageValue < human.BaseFloorValue || human.BaseAverageValue > human.BaseCeilingValue
            || human.TotalChaosPotential <= 0 || human.TotalChaosPotential < config.MinimumBudget)
            throw new ArgumentException("The human profile is incompatible with the life configuration.", nameof(human));

        // 报价噪声、事件检查时点和抽取结果各用自己的随机流。
        var seeds = new Random(human.HumanSeed);
        _noise = new(seeds.Next());
        _schedule = new(seeds.Next());
        _selection = new(seeds.Next());
        _nextEventAge = SampleAge(config.InitialEventAgeRange);
        var initialAnchor = GetBaseAnchor(0m);
        State = new()
        {
            CurrentChaosValue = human.InitialValue, BaseValueAnchor = initialAnchor,
            CurrentValueAnchor = initialAnchor, CurrentVolatility = config.BaseVolatility,
            RemainingChaosPotential = human.TotalChaosPotential,
            ActiveEffects = _effects.AsReadOnly(), LifeHistory = _history.AsReadOnly()
        };
        Events = _events.AsReadOnly();
        _prices.Add(new(TimeSpan.Zero, human.InitialValue));
        _history.Add(new(TimeSpan.Zero, 0m, Price, State.RemainingChaosPotential, null, null));
    }

    /// <summary>供交易和离线分析读取的当前人生状态。</summary>
    public HumanState State { get; }
    /// <summary>初始化时锁定的人类配置。</summary>
    public HumanProfile Profile => _human;
    /// <summary>实际触发的事件历史，按公开时间排列。</summary>
    public IReadOnlyList<LifeEventRecord> Events { get; }
    /// <summary>最近公开正价的索引。</summary>
    public int Index => _prices.Count - 1;
    /// <summary>最近公开的正价，死亡后保留供复盘。</summary>
    public decimal Price => State.CurrentChaosValue;
    /// <summary>当前已公开正价的独立副本。</summary>
    public IReadOnlyList<PricePoint> Published => Array.AsReadOnly(_prices.ToArray());

    /// <summary>依次处理已经到达的报价点及更早的死亡时刻，并更新当前未满步区间的积分。</summary>
    /// <param name="elapsed">距开盘的绝对交易时间，调用方需先扣除暂停时长。重复或更早的时点直接忽略。</param>
    /// <remarks>每发布一个新价就重新判断在该报价下何时耗尽。死亡优先于同一时刻的报价更新和事件。</remarks>
    public void Advance(TimeSpan elapsed)
    {
        if (!State.IsAlive || elapsed <= _elapsed)
            return;

        while (State.IsAlive)
        {
            // 先按当前有效价推算耗尽点，再取耗尽点和最高寿命时点中的较早者。
            decimal budgetTicks = _human.TotalChaosPotential * _config.TicksPerYear;
            decimal exhaustedAt = _lastQuote.Ticks + (budgetTicks - _committedValueTicks) / Price;
            decimal limitAt = _config.MaximumLifespan * _config.TicksPerYear;
            decimal deathAt = Math.Min(exhaustedAt, limitAt);
            // 时钟以整刻度判断是否到达，死亡年龄与潜能积分使用未取整的时点。
            long deathTicks = decimal.ToInt64(decimal.Ceiling(deathAt));
            long targetTicks = Math.Min(elapsed.Ticks, deathTicks);
            // 先比较时刻差，避免极端配置在加法时超出 TimeSpan。
            if (_config.PriceUpdateInterval.Ticks <= targetTicks - _lastQuote.Ticks)
            {
                var next = _lastQuote + _config.PriceUpdateInterval;
                if (next.Ticks < deathTicks)
                {
                    CommitQuote(next);
                    continue;
                }
            }

            _elapsed = TimeSpan.FromTicks(targetTicks);
            if (targetTicks == deathTicks)
            {
                bool exhausted = exhaustedAt <= limitAt;
                State.DeathCause = exhausted ? GameEndReason.CausalExhaustion : GameEndReason.NaturalLifespanLimit;
                State.DeathTime = _elapsed;
                UpdateIntegral(deathAt, exhausted);
                _history.Add(new(_elapsed, State.Age, Price, State.RemainingChaosPotential, null, State.DeathCause));
                return;
            }

            UpdateIntegral(targetTicks);
            return;
        }
    }

    /// <summary>从上一报价步的积分基准计算指定年龄的消耗，避免帧切分累积舍入。</summary>
    /// <param name="ticks">最新逻辑刻度，死亡时可以是小数。</param>
    /// <param name="exhausted">潜能恰好耗尽时，使用总预算消除末位除法误差。</param>
    private void UpdateIntegral(decimal ticks, bool exhausted = false)
    {
        State.Age = ticks / _config.TicksPerYear;
        var consumed = (_committedValueTicks + Price * (ticks - _lastQuote.Ticks)) / _config.TicksPerYear;
        State.ConsumedChaosPotential = exhausted ? _human.TotalChaosPotential : Math.Min(_human.TotalChaosPotential, consumed);
        State.RemainingChaosPotential = _human.TotalChaosPotential - State.ConsumedChaosPotential;
    }

    /// <summary>结算旧报价持有区间，再依次处理效果到期、事件、锚点和新价值。</summary>
    /// <param name="time">已经到达且严格早于死亡的正常报价时点。</param>
    private void CommitQuote(TimeSpan time)
    {
        decimal age = time.Ticks / _config.TicksPerYear;
        decimal delta = (time - _lastQuote).Ticks / _config.TicksPerYear;
        // 先用旧报价结清上一段。新报价从当前时点起用于下一个区间的消耗。
        UpdateIntegral(time.Ticks);
        _committedValueTicks += Price * (time - _lastQuote).Ticks;
        _lastQuote = time;
        // 到期修正先移除，新事件的持续修正从这一笔生效。
        _effects.RemoveAll(effect => effect.EndAge <= age);
        var lifeEvent = CheckEvent(age);
        if (lifeEvent is { EffectDurationYears: > 0m }
            && (lifeEvent.AnchorModifier != 0m || lifeEvent.VolatilityModifier != 0m))
            _effects.Add(new(lifeEvent, age, age + lifeEvent.EffectDurationYears));

        State.BaseValueAnchor = GetBaseAnchor(age);
        State.CurrentValueAnchor = State.BaseValueAnchor * (1m + Math.Clamp(
            _effects.Sum(effect => effect.Source.AnchorModifier), _config.AnchorModifierLimits.Min, _config.AnchorModifierLimits.Max));
        State.CurrentVolatility = _config.BaseVolatility * (1m + Math.Clamp(
            _effects.Sum(effect => effect.Source.VolatilityModifier), _config.VolatilityModifierLimits.Min, _config.VolatilityModifierLimits.Max));
        // 回归至多补齐与锚点的差距。即时冲击以旧报价为基准，只随本次抽中的事件执行。
        decimal reversionWeight = Math.Min(_config.MeanReversionStrength, 1m / delta) * delta;
        decimal reversion = reversionWeight * (State.CurrentValueAnchor - Price);
        decimal noise = State.CurrentVolatility * (decimal)Math.Sqrt((double)delta) * (2m * (decimal)_noise.NextDouble() - 1m);
        decimal shock = Price * (lifeEvent?.InstantValueShock ?? 0m);
        State.CurrentChaosValue = decimal.Round(Math.Clamp(Price + reversion + noise + shock, _minimum,
            _config.SafetyMaximumValue), _priceDecimals, MidpointRounding.AwayFromZero);

        LifeEventRecord? recorded = null;
        if (lifeEvent is not null)
        {
            recorded = new(lifeEvent, age, time, Price);
            _events.Add(recorded);
        }
        _prices.Add(new(time, Price));
        _history.Add(new(time, age, Price, State.RemainingChaosPotential, recorded, null));
    }

    /// <summary>在到达计划年龄后的第一个报价步按年龄、权重和重复规则选取一个事件。</summary>
    /// <param name="age">当前已经存活到的报价年龄。</param>
    /// <returns>抽中的事件。尚未到期或没有符合条件的事件时为空。</returns>
    private LifeEventDefinition? CheckEvent(decimal age)
    {
        if (age < _nextEventAge)
            return null;

        // 即使本次没有合格事件，也从本次检查年龄起安排下一次检查。
        _nextEventAge = age + SampleAge(_config.EventIntervalRange);
        var eligible = _config.EventPool.Where(entry => age >= entry.MinimumAge && age <= entry.MaximumAge
            && (entry.AllowRepeat || !_occurred.Contains(entry.EventId))).ToArray();
        if (eligible.Length == 0)
            return null;

        long ticket = _selection.NextInt64(eligible.Sum(entry => (long)entry.BaseWeight));
        foreach (var entry in eligible)
        {
            if (ticket < entry.BaseWeight)
            {
                _occurred.Add(entry.EventId);
                return entry;
            }
            ticket -= entry.BaseWeight;
        }
        throw new InvalidOperationException("Life event selection exceeded the total weight.");
    }

    /// <summary>在配置的区间内取一个事件计划年龄或间隔，使用独立的调度随机流。</summary>
    /// <param name="range">有效的年龄区间。</param>
    /// <returns>区间中的模拟年数。</returns>
    private decimal SampleAge(LifeRange range) => range.Min + (range.Max - range.Min) * (decimal)_schedule.NextDouble();

    /// <summary>按实际年龄施加国家趋势，然后在此人类的基础边界内夹取。</summary>
    /// <param name="age">用于插值国家趋势的非负年龄。</param>
    /// <returns>以元计的基础价值锚点。</returns>
    private decimal GetBaseAnchor(decimal age) =>
        Math.Clamp(_human.BaseAverageValue * _config.TrendAt(age), _human.BaseFloorValue, _human.BaseCeilingValue);
}

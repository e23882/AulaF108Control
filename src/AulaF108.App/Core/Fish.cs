using System.Collections.Immutable;

namespace AulaF108.Core;

/// <summary>魚游動的格子，(0, 0) 在左上角；也用來表示方向。</summary>
public readonly record struct Cell(int X, int Y)
{
    public static Cell operator +(Cell a, Cell b) => new(a.X + b.X, a.Y + b.Y);
    public static Cell operator -(Cell a) => new(-a.X, -a.Y);
    public static Cell operator *(int n, Cell a) => new(n * a.X, n * a.Y);
}

/// <summary>
/// 「水魚」：身長 3 格、寬 1 格，周圍有一圈較暗的光暈。轉彎時頭先轉向，尾巴再跟上。
/// Tail 是尾端，身體往 Heading 延伸 3 格；轉彎時轉向 Side。
/// </summary>
public readonly record struct Fish(Cell Tail, Cell Heading, Cell Side, bool Turning = false)
{
    public const int Columns = 22, Rows = 6, Length = 3;

    public const double BodyLevel = 1, GlowLevel = 0.3;

    // (往前幾格, 往側邊幾格)
    static readonly (int Ahead, int Aside)[] Straight = [(0, 0), (1, 0), (2, 0)];
    static readonly (int Ahead, int Aside)[] Bent = [(1, 0), (2, 0), (2, 1)];
    static readonly Cell[] Around = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    // 各排按鍵左右錯開；格線從 0.25 開始，每顆一般按鍵剛好對應一格，寬鍵對應多格
    const double GridLeft = 0.25;
    internal static readonly ImmutableDictionary<int, ImmutableArray<Cell>> KeyCells = KeyLayout.Keys.ToImmutableDictionary(k => k.Id, CellsOf);

    static ImmutableArray<Cell> CellsOf(KeySpot key)
    {
        var first = (int)Math.Floor(key.X + 0.5 - GridLeft);
        var last = (int)Math.Floor(key.X + key.Width - 0.5 - GridLeft);
        var row = (int)Math.Ceiling(key.Y - 0.25); // 功能鍵列和數字列之間多了 0.25 的空隙
        return [.. from x in Enumerable.Range(first, last - first + 1) from y in Enumerable.Range(row, (int)key.Height) select new Cell(x, y)];
    }

    public IEnumerable<Cell> Body
    {
        get
        {
            var fish = this;
            return (Turning ? Bent : Straight).Select(p => fish.At(p.Ahead, p.Aside));
        }
    }

    /// <summary>身體上下左右相鄰的格子，不含斜角；可能超出鍵盤。</summary>
    public IEnumerable<Cell> Glow => Body.SelectMany(c => Around.Select(d => c + d)).Distinct().Except(Body);

    public bool Covers(KeySpot key) => Body.Any(KeyCells[key.Id].Contains);

    /// <summary>按鍵的亮度，0 到 1。</summary>
    public double LevelOf(KeySpot key) => Covers(key) ? BodyLevel : Glow.Any(KeyCells[key.Id].Contains) ? GlowLevel : 0;

    /// <summary>按到的是不是頭部；轉彎途中一律不算。</summary>
    public bool HeadAt(KeySpot key) => !Turning && KeyCells[key.Id].Contains(At(Length - 1, 0)) && !KeyCells[key.Id].Contains(At(Length - 2, 0));

    public bool CanSwim => Inside(At(Length, 0));
    public Fish Swim() => this with { Tail = Tail + Heading };

    /// <summary>轉向 <paramref name="side"/> 後，整隻魚仍在鍵盤內。</summary>
    public bool CanTurn(Cell side) => Inside((this with { Side = side }).At(Length - 1, Length - 1));
    public Fish BeginTurn(Cell side) => this with { Side = side, Turning = true };
    public Fish EndTurn() => new(At(Length - 1, 0), Side, Heading);

    Cell At(int ahead, int aside) => Tail + ahead * Heading + aside * Side;
    static bool Inside(Cell c) => c.X is >= 0 and < Columns && c.Y is >= 0 and < Rows;
}

/// <summary>一格的亮度變化：從 From 到 To，和呼吸燈相同的餘弦曲線，開始與結束都平緩。</summary>
public readonly record struct Fade(double From, double To, double StartMs, double DurationMs)
{
    public double LevelAt(double nowMs) => To + (From - To) * (1 + Math.Cos(Math.PI * Math.Clamp((nowMs - StartMs) / DurationMs, 0, 1))) / 2;
    public bool IsDark(double nowMs) => To == 0 && nowMs >= StartMs + DurationMs;
}

/// <summary>某一刻的魚，以及每一格正在漸亮或漸暗的狀態。</summary>
public sealed record FishScene(Fish Fish, ImmutableDictionary<Cell, Fade> Lights, double NowMs)
{
    /// <summary>點亮的時間，以及魚離開後完全變暗的時間。</summary>
    public const double RiseMs = 500, FadeMs = 1500;

    /// <summary>已經完全點亮的魚。</summary>
    public static FishScene Of(Fish fish) => new(fish, Lit(fish).ToImmutableDictionary(l => l.Key, l => new Fade(l.Value, l.Value, 0, 1)), 0);

    static Dictionary<Cell, double> Lit(Fish fish) =>
        fish.Body.Select(c => (Cell: c, Level: Fish.BodyLevel)).Concat(fish.Glow.Select(c => (Cell: c, Level: Fish.GlowLevel))).ToDictionary(l => l.Cell, l => l.Level);

    /// <summary>魚移動後，每一格由目前的亮度開始漸變，不會突然跳動。</summary>
    /// <param name="cutTail">魚身後立刻變暗，不留拖尾；用於逃走。</param>
    public FishScene MoveTo(Fish next, double nowMs, double riseMs, bool cutTail = false)
    {
        var lit = Lit(next);
        var changed = Lights.Keys.Union(lit.Keys).Select(cell =>
        {
            var target = lit.GetValueOrDefault(cell);
            if (!Lights.TryGetValue(cell, out var fade)) return (cell, new Fade(0, target, nowMs, riseMs));
            if (cutTail && target < fade.To) return (cell, new Fade(target, target, nowMs - 1, 1));
            return fade.To == target ? (cell, fade) : (cell, new Fade(fade.LevelAt(nowMs), target, nowMs, target == 0 ? FadeMs : riseMs));
        });
        return new(next, changed.Where(l => !l.Item2.IsDark(nowMs)).ToImmutableDictionary(l => l.cell, l => l.Item2), nowMs);
    }

    public Rgb ColorOf(KeySpot key, Rgb fishColor, Rgb water)
    {
        var level = 0.0;
        foreach (var cell in Fish.KeyCells[key.Id])
            if (Lights.TryGetValue(cell, out var fade)) level = Math.Max(level, fade.LevelAt(NowMs));
        // 光暈以下由水面的顏色漸變，以上直接加亮；兩段在光暈的亮度相接
        return level >= Fish.GlowLevel ? fishColor.Scale(level) : water.Mix(fishColor.Scale(Fish.GlowLevel), level / Fish.GlowLevel);
    }
}

/// <summary>
/// 讓魚隨時間隨機游動：大部分時間慢慢游，偶爾快速衝一小段或停下來休息，碰到邊緣就轉彎掉頭，被按到就快速逃走。
/// 畫面預覽與鍵盤播放共用同一隻，可從不同執行緒呼叫。
/// </summary>
public sealed class FishTank(Random? random = null)
{
    // 以水平游動為主，垂直只游一小段
    const double TurnWhenHorizontal = 0.08, TurnWhenVertical = 0.6;
    // 速度滑桿調整的是慢游的速度；衝刺依比例加快，上限配合畫面更新頻率
    const double SlowestStepsPerSecond = 0.5, FastestStepsPerSecond = 3.5;
    const double DashRatio = 4, MaxDashStepsPerSecond = 10;
    const double DashChance = 0.05; // 慢游時每一格開始衝刺的機率
    const int MinDashSteps = 4, MaxDashSteps = 8;
    const double RestChance = 0.04; // 慢游時每一格停下來的機率
    const double MinRestMs = 2000, MaxRestMs = 5000;
    // 逃走的速度固定，比衝刺更快，也不受速度滑桿影響
    const double FleeStepMs = 70;
    const int MinFleeSteps = 9, MaxFleeSteps = 13;
    const double FastRiseSteps = 2; // 快速移動時，幾格的時間內完全點亮
    const double Jitter = 0.2; // 每格間隔隨機增減的比例

    readonly Lock gate = new();
    readonly Random random = random ?? new Random();
    Fish? fish;
    FishScene? scene;
    double nextMs;
    int dashSteps, fleeSteps;
    bool turnAway, resting;

    internal bool Fleeing { get { lock (gate) return fleeSteps > 0; } }

    /// <summary>前進一格的平均時間。</summary>
    public static double StepMs(double speed, bool dashing = false)
    {
        var cruise = SlowestStepsPerSecond + Math.Clamp(speed, 0, 1) * (FastestStepsPerSecond - SlowestStepsPerSecond);
        return 1000 / (dashing ? Math.Min(cruise * DashRatio, MaxDashStepsPerSecond) : cruise);
    }

    /// <summary>取得此刻的位置；時間到了就前進一格。隔很久才呼叫也只前進一格，不會瞬間移動。</summary>
    public Fish At(double nowMs, double speed)
    {
        lock (gate)
        {
            if (fish is not { } current)
            {
                current = Spawn();
                scene = FishScene.Of(current);
                nextMs = nowMs + NextStepMs(speed);
            }
            else if (nowMs >= nextMs)
            {
                var next = Next(current);
                current = next;
                var step = NextStepMs(speed);
                scene = (scene ?? FishScene.Of(next)).MoveTo(next, nowMs, RiseMs(speed), cutTail: fleeSteps > 0);
                nextMs = Math.Max(nextMs + step, nowMs + step / 2); // 補回計時誤差，但不連續追趕
            }
            fish = current;
            return current;
        }
    }

    /// <summary>和 <see cref="At"/> 相同，並包含漸亮與漸暗的狀態。</summary>
    public FishScene SceneAt(double nowMs, double speed)
    {
        lock (gate)
        {
            At(nowMs, speed);
            return scene! with { NowMs = nowMs };
        }
    }

    // 衝刺與逃走時每格停留很短，等比例縮短，否則魚還沒亮就離開了
    double RiseMs(double speed) =>
        fleeSteps > 0 ? FleeStepMs * FastRiseSteps : dashSteps > 0 ? Math.Min(FishScene.RiseMs, StepMs(speed, dashing: true) * FastRiseSteps) : FishScene.RiseMs;

    /// <summary>按下 <paramref name="key"/>；按在魚身上時立刻逃走並傳回 true。</summary>
    public bool Startle(KeySpot key, double nowMs)
    {
        lock (gate)
        {
            if (fish is not { } current || !current.Covers(key)) return false;
            turnAway = current.HeadAt(key); // 按到頭就轉彎，按到其他部位就往前衝
            dashSteps = 0;
            resting = false;
            fleeSteps = random.Next(MinFleeSteps, MaxFleeSteps + 1);
            nextMs = nowMs; // 不等目前這一步，馬上反應
            return true;
        }
    }

    /// <summary>距離下一次移動還有幾毫秒。</summary>
    public double WaitMs(double nowMs) { lock (gate) return nextMs - nowMs; }

    Fish Spawn()
    {
        var x = random.Next(Fish.Columns - Fish.Length + 1);
        var y = random.Next(Fish.Rows);
        return random.Next(2) == 0
            ? new Fish(new(x, y), new(1, 0), new(0, 1))
            : new Fish(new(x + Fish.Length - 1, y), new(-1, 0), new(0, 1));
    }

    Fish Next(Fish current)
    {
        var fleeing = fleeSteps > 0;
        if (fleeing) fleeSteps--;
        resting = false;
        var away = turnAway;
        turnAway = false;
        if (current.Turning) return current.EndTurn();
        var wander = !fleeing && dashSteps == 0 && random.NextDouble() < (current.Heading.Y == 0 ? TurnWhenHorizontal : TurnWhenVertical);
        if (away || wander || !current.CanSwim)
        {
            dashSteps = 0; // 轉彎時慢下來
            // 格子夠大，至少有一側轉得過去
            Cell[] sides = [.. new[] { current.Side, -current.Side }.Where(current.CanTurn)];
            return current.BeginTurn(sides[random.Next(sides.Length)]);
        }
        if (dashSteps > 0) dashSteps--;
        else if (!fleeing && random.NextDouble() < DashChance) dashSteps = random.Next(MinDashSteps, MaxDashSteps + 1);
        resting = !fleeing && dashSteps == 0 && random.NextDouble() < RestChance;
        return current.Swim();
    }

    double NextStepMs(double speed) => resting ? MinRestMs + random.NextDouble() * (MaxRestMs - MinRestMs) : (fleeSteps > 0 ? FleeStepMs : StepMs(speed, dashSteps > 0)) * (1 + (random.NextDouble() * 2 - 1) * Jitter);
}

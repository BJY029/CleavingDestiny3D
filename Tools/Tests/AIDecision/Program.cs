// AI 전투 판단 계산 테스트. Unity/Photon 없이 실행: dotnet run --project Tools/Tests/AIDecision
int passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS " + name);
    passed++;
}
AIAttackState State(float tree, float mult = 1f, float incoming = 1500, float defence = 0, int over = -1, int remaining = 1,
    int min = 900, int max = 1100, float rate = .3f) => new()
{
    treeHP = tree, minAtk = min, maxAtk = max, multiplier = mult, overrideDamage = over,
    conversionRate = rate, incomingDamage = incoming, defence = defence, remainingAttacks = remaining
};
const float Rescue = 300, Partial = 100, Boost = 100;

// 피할 수 있는 막타는 어떤 오차/배수/방어 상황에서도 치지 않고, 항상 공격 범위 안이다.
foreach (var (min, max) in new[] { (900, 1100), (950, 1250), (750, 1150), (700, 1700), (1000, 1000) })
foreach (float mult in new[] { 0f, .4f, .5f, .8f, 1f, 1.3f, 1.5f, 2f, 3f, 4.5f })
foreach (float defence in new[] { 0f, 700f, 5000f })
for (int tree = 1; tree <= 8000; tree += 13)
for (int jitter = -100; jitter <= 100; jitter += 20)
{
    var s = State(tree, mult, defence: defence, min: min, max: max);
    int damage = AICombatMath.ChooseBaseDamage(s, jitter);
    if (damage < min || damage > max) throw new Exception($"FAIL: range tree={tree} x{mult} -> {damage}");
    if (!AICombatMath.IsTreeKillForced(s) && AICombatMath.FinalDamage(damage, mult) >= tree)
        throw new Exception($"FAIL: avoidable kill tree={tree} x{mult} jitter={jitter} -> {damage}");
}
Check(true, "avoidable tree kill never happens, damage always in range");
Check(AICombatMath.ChooseBaseDamage(State(30000), 0) == 1060, "early game still aims near max");
Check(AICombatMath.ChooseBaseDamage(State(30000), 60) == 920, "gauge overshoot still wraps to low damage");
Check(AICombatMath.ChooseBaseDamage(State(30000, defence: 2000), -100) == 900, "undershoot stays at min instead of jumping to max");
Check(AICombatMath.ChooseBaseDamage(State(30000, mult: 0, defence: 1500), 0) == 940, "zero multiplier yields a valid command");
Check(AICombatMath.ChooseBaseDamage(State(30000, incoming: 0), 0) == 940, "no incoming damage yields a valid command");

// 데미지 감소 아이템은 막타를 피할 때만
Check(AICombatMath.ScoreRescue(State(30000), .5f, 0, Rescue, Partial) == 0, "reduction unused while tree is healthy");
Check(AICombatMath.ScoreRescue(State(1500), .5f, 0, Rescue, Partial) == 0, "reduction unused while a safe hit exists");
Check(AICombatMath.ScoreRescue(State(800), .5f, 0, Rescue, Partial) == Rescue, "reduction rescues forced kill");
Check(AICombatMath.ScoreRescue(State(400), .5f, 0, Rescue, Partial) == Partial, "insufficient reduction is a partial rescue");
Check(AICombatMath.ScoreRescue(State(400, .5f), .8f, 0, Rescue, Partial) == Rescue, "second reduction completes the rescue");
Check(AICombatMath.ScoreRescue(State(100), 0, 0, Rescue, Partial) == Rescue, "zero-damage item rescues");
Check(AICombatMath.ScoreRescue(State(800), 1, 1000, Rescue, Partial) == Rescue, "tree heal rescues");

// 강화와 감소를 같은 턴에 섞지 않는다.
Check(AICombatMath.ScoreBoost(State(30000), 2, Boost) == Boost, "boost used when defence is short");
Check(AICombatMath.ScoreBoost(State(30000, 1.5f), 2, Boost) == Boost, "boosts may stack");
foreach (float reduced in new[] { 0f, .5f, .8f })
    Check(AICombatMath.ScoreBoost(State(30000, reduced), 2, Boost) == 0, $"no boost after x{reduced}");
Check(AICombatMath.ScoreBoost(State(30000, defence: 1500), 2, Boost) == 0, "no boost when defence is enough");
Check(AICombatMath.ScoreBoost(State(1700), 2, Boost) == 0, "no boost that forces a tree kill");
Check(AICombatMath.ScoreBoost(State(3500, over: 2000), 2, Boost) == 0, "no boost that lets blind kill the tree");
foreach (float own in new[] { 1.5f, 2f, 3f })
for (int tree = 100; tree <= 30000; tree += 50)
{
    var before = State(tree);
    if (AICombatMath.ScoreBoost(before, own, Boost) <= 0) continue;
    foreach (float reduce in new[] { 0f, .5f, .8f })
        if (AICombatMath.ScoreRescue(State(tree, own), reduce, 0, Rescue, Partial) > 0)
            throw new Exception($"FAIL: boost x{own} then reduce x{reduce} at tree={tree}");
}
Check(true, "no reduction after own boost at any tree HP");

// 눈 가리고 때리기
Check(AICombatMath.ScoreBlind(State(30000), 20, 2000, 40, 150) == 40, "blind keeps its normal score when safe");
Check(AICombatMath.ScoreBlind(State(1900), 20, 2000, 40, 150) == 0, "blind avoided when it risks an avoidable kill");
Check(AICombatMath.ScoreBlind(State(800), 20, 2000, 40, 150) == 150, "blind gambles on a forced kill");
Check(AICombatMath.ScoreBlind(State(30000, .5f), 20, 2000, 40, 150) == 0, "blind not mixed with reduction");

// 도발/흰개미
Check(AICombatMath.ScoreFinisher(State(2100), 900, 1.3f, 0, 150) == 150, "taunt when it forces the opponent to kill");
Check(AICombatMath.ScoreFinisher(State(1900), 900, 1.3f, 0, 150) == 0, "taunt saved when opponent is already forced");
Check(AICombatMath.ScoreFinisher(State(20000), 900, 1.3f, 0, 150) == 0, "taunt saved while tree is healthy");
Check(AICombatMath.ScoreFinisher(State(800), 900, 1.3f, 0, 150) == 0, "taunt useless when I must kill");

// 기력 이월, 방어 부족 비율
Check(AICombatMath.CarryOverGain(6, 5, 8) == 3 && AICombatMath.CarryOverGain(1, 5, 8) == 1
    && AICombatMath.CarryOverGain(-2, 5, 8) == 0 && AICombatMath.CarryOverGain(5, 8, 8) == 0, "carry-over gain respects max energy");
Check(AICombatMath.DefenceDeficit(1500, 4500) == 0 && AICombatMath.DefenceDeficit(0, 0) == 0
    && AICombatMath.DefenceDeficit(1500, 750) == .5f, "excess defence is not a deficit");
// 기력: 다음 날로 넘어가지 않는 마지막 웨이브에만 기준을 낮춘다.
Check(AICombatMath.UsageThreshold(30, 5, false, false) == 30 && AICombatMath.UsageThreshold(30, 5, true, false) == 5
    && AICombatMath.UsageThreshold(30, 5, true, true) == 30, "leftover energy is only free on the last wave without carry-over");
Check(AICombatMath.VillageThreat(1500, 1500, 5000) == 0 && AICombatMath.VillageThreat(2500, 500, 4000) == .5f
    && AICombatMath.VillageThreat(9000, 0, 100) == 1 && AICombatMath.VillageThreat(100, 0, 0) == 1, "village threat follows expected night damage");
// 12/23 대결 D3W2: 날 갈기가 18점이라 기력을 남겼던 상황
Check(AICombatMath.ScoreBoost(State(12616, incoming: 2500, defence: 497, min: 800, max: 1400), 1.5f,
    100 * AICombatMath.VillageThreat(2500, 497, 3473)) > 30, "boost is worth its energy when the night is dangerous");

// 막타 수읽기
AIPlanItem Item(int cost, float mult = 1, float heal = 0) => new() { cost = cost, multiplier = mult, treeHeal = heal };
var sharpen = Item(2, 1.5f); var dull = Item(2, .8f); var rusty = Item(3, .5f); var sap = Item(3, 1, 1000);
AIFighter Fighter(int min, int max, int energy = 0, params AIPlanItem[] items) => AILastHitPlanner.BuildFighter(min, max, energy, items);
AIAttackState Plan(float tree, AIFighter me, AIFighter opponent, float mult = 1) =>
    State(tree, mult, min: me.minAtk, max: me.maxAtk) with { me = me, opponent = opponent };

var f = Fighter(750, 1550, 7, rusty, rusty, sharpen);
Check(f.escapeDamage == 188 && f.escapeCost == 6 && f.boostedMax == 2325, "fighter combines affordable items");
f = Fighter(750, 1550, 5, rusty, rusty, sap);
Check(f.escapeDamage == -250 && f.escapeCost == 3, "tree heal can be the best escape");
Check(Fighter(750, 1550, 1, rusty, sap).escapeDamage == 750, "unaffordable items are ignored");

var plain = Fighter(900, 1100);
Check(AILastHitPlanner.Best(Plan(30000, plain, plain)) == AIPlanOutcome.None, "no planning while the tree is healthy");
Check(AILastHitPlanner.Best(State(1500)) == AIPlanOutcome.None, "no planning without opponent info");
Check(AILastHitPlanner.Best(Plan(900, plain, plain)) == AIPlanOutcome.Forced, "forced kill is reported");
Check(AILastHitPlanner.Best(Plan(1901, plain, plain)) == AIPlanOutcome.Winning, "leaving the opponent a forced kill wins");
Check(AILastHitPlanner.Best(Plan(2800, plain, plain)) == AIPlanOutcome.Losing, "every hit hands the opponent a winning tree");
Check(AILastHitPlanner.Best(Plan(3100, plain, plain)) == AIPlanOutcome.Neutral || AILastHitPlanner.Best(Plan(3100, plain, plain)) == AIPlanOutcome.Winning,
    "one step further is playable again");

// 12/23 대결 D4W2: 나무 2691, 상대는 녹슨 쇳돌을 쓸 기력 4. 날 갈기로 막타를 떠넘길 수 있었다.
var ai = Fighter(750, 1550, 7, rusty, rusty, rusty, sharpen);
var human = Fighter(800, 1400, 4, dull, rusty);
var duelBefore = Plan(2691, ai, human);
var duelAfter = Plan(2691, Fighter(750, 1550, 5, rusty, rusty, rusty), human, 1.5f);
Check(AILastHitPlanner.Best(duelBefore) < AIPlanOutcome.Winning && AILastHitPlanner.ScoreImprovement(duelBefore, duelAfter, 150, 100) == 150,
    "duel replay: sharpen finds the winning hit");
int replay = AICombatMath.ChooseBaseDamage(duelAfter, 0);
Check(2691 - AICombatMath.FinalDamage(replay, 1.5f) is > 0 and <= 400, "duel replay: the hit leaves an inescapable tree");
Check(AILastHitPlanner.ScoreImprovement(Plan(2691, ai, human, .5f), duelAfter, 150, 100) == 0, "plan never boosts after reducing");
Check(AILastHitPlanner.ScoreImprovement(Plan(2800, plain, plain, 1.5f), Plan(2800, plain, plain, .75f), 150, 100) == 0, "plan never reduces after boosting");

// 표 계산을 단순 재귀와 비교한다.
int Naive(int tree, AIFighter a, AIFighter b, bool itemsA, bool itemsB, int depth)
{
    if (depth == 1) return tree > (itemsA ? a.escapeDamage : a.minAtk) ? 0 : -1;
    int limit = 2 * (a.maxAtk + b.maxAtk);
    var results = new List<int>();
    void Add(int damage, bool keep)
    {
        if (tree - damage < 1) return;
        results.Add(tree - damage > limit ? 0 : -Naive(tree - damage, b, a, itemsB, keep && itemsA, depth - 1));
    }
    for (int d = a.minAtk; d <= a.maxAtk; d++) Add(d, true);
    if (itemsA)
    {
        for (int d = a.maxAtk + 1; d <= a.boostedMax; d++) Add(d, false);
        if (a.escapeDamage < a.minAtk) Add(a.escapeDamage, false);
    }
    return results.Count == 0 ? -1 : results.Max();
}
var random = new Random(7);
for (int round = 0; round < 60; round++)
{
    AIFighter Small() { int min = random.Next(4, 12); return Fighter(min, min + random.Next(0, 8), random.Next(0, 8), sharpen, rusty, Item(3, 1, random.Next(0, 6))); }
    var a = Small(); var b = Small();
    for (int tree = 1; tree <= 2 * (a.maxAtk + b.maxAtk); tree++)
    for (int d = a.minAtk; d <= a.maxAtk && d < tree; d++)
    {
        int expected = -Naive(tree - d, b, a, true, true, 3);
        if ((int)AILastHitPlanner.After(Plan(tree, a, b), d) - 1 != expected)
            throw new Exception($"FAIL: planner round={round} tree={tree} hit={d}, expected {expected}");
    }
}
Check(true, "planner table matches plain recursion");

// 계획이 있어도 피할 수 있는 막타는 치지 않는다.
foreach (var opponent in new[] { plain, human, Fighter(700, 1700, 7, rusty, sap, sharpen) })
foreach (float mult in new[] { .5f, 1f, 1.5f, 3f })
for (int tree = 1; tree <= 6500; tree += 37)
for (int jitter = -50; jitter <= 50; jitter += 25)
{
    var s = Plan(tree, ai, opponent, mult);
    int damage = AICombatMath.ChooseBaseDamage(s, jitter);
    if (damage < s.minAtk || damage > s.maxAtk || (!AICombatMath.IsTreeKillForced(s) && AICombatMath.FinalDamage(damage, mult) >= tree))
        throw new Exception($"FAIL: planned hit tree={tree} x{mult} jitter={jitter} -> {damage}");
}
Check(true, "planned hits stay in range and never kill avoidably");

// 수읽기 유무만 다른 두 AI의 종반 대결(아이템 없음, 선공 교대)
int wins = 0; const int Games = 4000;
for (int game = 0; game < Games; game++)
{
    var both = Fighter(750, 1550);
    float tree = random.Next(4000, 9000);
    for (bool planned = game % 2 == 0; ; planned = !planned)
    {
        var s = planned ? Plan(tree, both, both) : State(tree, min: 750, max: 1550);
        tree -= AICombatMath.ChooseBaseDamage(s, random.Next(-50, 51));
        if (tree > 0) continue;
        if (!planned) wins++;
        break;
    }
}
Console.WriteLine($"planner win rate {100f * wins / Games:F1}%");
Check(wins > Games * .6f, "planning beats the previous behaviour in the endgame");

var clock = System.Diagnostics.Stopwatch.StartNew();
for (int i = 0; i < 100; i++) AILastHitPlanner.Best(Plan(5000, Fighter(750, 1550 + i % 2), human));
Console.WriteLine($"plan time {clock.Elapsed.TotalMilliseconds / 100:F2} ms");
Console.WriteLine($"{passed} checks passed");

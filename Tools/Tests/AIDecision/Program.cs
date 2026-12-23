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
Console.WriteLine($"{passed} checks passed");

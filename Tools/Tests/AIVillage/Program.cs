using System.Diagnostics;

// 사용법: AIVillage            규칙 검사 + 새 정책 대 이전 정책
//         AIVillage sim N SEED [가중치 이름=값 ...] [vs 이름=값 ...]   한 프로세스에서 N판
//         AIVillage balance N SEED [이름=값 ...]          수치를 바꿔 건물 가치 측정 (Balance.cs)
if (args.Length > 2 && args[0] == "balance") { Balance.Main(args[1..]); return; }
var defaults = AIVillageWeights.Default;
if (args.Length > 2 && args[0] == "sim")
{
    int vs = Array.IndexOf(args, "vs");
    string? script = args.Length > 3 && args[3].StartsWith("script=") ? args[3][7..] : null;
    var a = script != null ? defaults : Parse(args[3..(vs < 0 ? args.Length : vs)]);
    var b = vs < 0 ? (Action<Game, Side>)Policies.Old : Policies.New(Parse(args[(vs + 1)..]));
    var mine = script == null ? Policies.New(a) : script == "old" ? Policies.Old : Policies.Script(script);
    Console.WriteLine(string.Join(" ", Run(int.Parse(args[1]), int.Parse(args[2]), mine, b)));
    return;
}

AIVillageWeights Parse(string[] pairs)
{
    object w = defaults;
    foreach (string pair in pairs)
    {
        var kv = pair.Split('=');
        typeof(AIVillageWeights).GetField(kv[0])!.SetValue(w, float.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture));
    }
    return (AIVillageWeights)w;
}

// 결과: 판수 승 무 마을파괴승 마을파괴패 A지출 B지출 A구매 B구매 A새로고침
static double[] Run(int games, int seed, Action<Game, Side> a, Action<Game, Side> b)
{
    var r = new double[10];
    for (int i = 0; i < games; i++)
    {
        var game = new Game(Theme.All[i / 2 % 3], new Random(seed + i / 2), i % 2, a, b);
        int winner = game.Play(out bool village);
        r[0]++; if (winner == 0) r[1]++; if (winner < 0) r[2]++;
        if (village && winner == 0) r[3]++; if (village && winner == 1) r[4]++;
        r[5] += game.Sides[0].Spent; r[6] += game.Sides[1].Spent; r[7] += game.Sides[0].Bought; r[8] += game.Sides[1].Bought; r[9] += game.Sides[0].Rerolls;
    }
    return r;
}

int passed = 0, failed = 0;
void Check(string name, bool ok) { if (ok) passed++; else { failed++; Console.WriteLine("실패: " + name); } }

var rules = new AIVillageRules
{
    maxLevel = 5, upgradeCost = new[] { 100, 200, 400, 800, 0 }, goldIncome = new[] { 400, 550, 750, 1000, 1300 },
    energyIncome = new[] { 6, 7, 9, 11, 14 }, armor = new[] { 0, 300, 600, 900, 1200 },
    minAtk = new[] { 900, 850, 800, 750, 700 }, maxAtk = new[] { 1100, 1250, 1400, 1550, 1700 }
};
var none = new List<AIShopItem>();
AIVillageState Early() => new()
{
    gold = 500, goldIncome = 400, villageHP = 5000, maxVillageHP = 5000, nightDamage = 1500, damageGrowth = 700, maxNightDamage = 5000,
    shield = 900, dailyShield = 900, treeHP = 24000, dailyTreeDamage = 7200, items = Array.Empty<AIPlanItem>(), freeSlots = 8,
    opponent = AILastHitPlanner.BuildFighter(900, 1100, 5, Array.Empty<AIPlanItem>())
};
AIVillageChoice Pick(AIVillageState s, List<AIShopItem>? offer = null, int reroll = 50) =>
    AIVillagePlanner.Choose(s, rules, defaults, offer ?? none, reroll);
bool Is(AIVillageChoice c, AIVillageBuilding b) => c.kind == AIVillageChoiceKind.Upgrade && c.building == b;

// 경제
var s0 = Early();
var opening = new List<AIVillageBuilding>();
for (var c = Pick(s0); c.kind == AIVillageChoiceKind.Upgrade; c = Pick(s0)) { opening.Add(c.building); s0 = s0.Upgraded(c.building, rules); }
Check("첫날 밤에 한 건물에만 몰지 않는다: " + string.Join(",", opening), opening.Distinct().Count() >= 2);
Check("첫날 밤 골드를 초과하지 않는다", s0.gold >= 0);
var late = Early(); late.treeHP = 3000; late.gold = 2000;
Check("곧 끝날 판에서는 광산의 가치가 비용보다 낮다", AIVillagePlanner.UpgradeValue(late, AIVillageBuilding.Mine, rules, defaults) < 100);
var top = Early(); top.mine = 4;
Check("최고 레벨 건물은 가치가 없다", AIVillagePlanner.UpgradeValue(top, AIVillageBuilding.Mine, rules, defaults) == 0);
var poor = Early(); poor.gold = 99;
Check("골드가 부족하면 끝낸다", Pick(poor).kind == AIVillageChoiceKind.Done);

// 생존
var danger = Early(); danger.villageHP = 550; danger.nightDamage = 1500; danger.gold = 100;
Check("방벽 1단계로 넘길 수 있으면 방벽이 먼저다", Is(Pick(danger), AIVillageBuilding.Barrier));
danger.villageHP = 550; danger.gold = 300; danger.shield = 500;
Check("방벽 2단계가 필요하면 두 번 모두 방벽이다", Is(Pick(danger), AIVillageBuilding.Barrier)
    && Is(Pick(danger.Upgraded(AIVillageBuilding.Barrier, rules)), AIVillageBuilding.Barrier));
danger.gold = 299;
Check("두 번째 방벽을 살 수 없으면 방벽을 고르지 않는다", !Is(Pick(danger), AIVillageBuilding.Barrier));
var edge = Early(); edge.villageHP = 600; edge.shield = 900; edge.nightDamage = 1500;
Check("체력과 피해가 같으면 패배로 본다", AIVillagePlanner.DiesTonight(edge, rules));
edge.villageHP = 601;
Check("체력이 1 많으면 생존으로 본다", !AIVillagePlanner.DiesTonight(edge, rules));

// 상점
var escape = new AIShopItem { price = 100, plan = new AIPlanItem { cost = 2, multiplier = 0.5f } };
var end = Early(); end.treeHP = 900; end.firstTomorrow = true; end.gold = 100; end.villageHP = 5000;
Check("전제: 내일 첫 공격에 나무가 쓰러진다", AIVillagePlanner.TomorrowOutcome(end, rules) < 0);
Check("내일 지는 상황에서는 회피 아이템을 산다", Pick(end, new() { escape }).kind == AIVillageChoiceKind.Buy);
var full = end; full.freeSlots = 0;
Check("인벤토리가 가득 차면 사지도 새로고침하지도 않는다", Pick(full, new() { escape }).kind is AIVillageChoiceKind.Done or AIVillageChoiceKind.Upgrade);
var pricey = escape; pricey.price = 101;
Check("살 수 없는 아이템은 고르지 않는다", Pick(end, new() { pricey }).kind != AIVillageChoiceKind.Buy);
var heavy = escape; heavy.plan.cost = 7;
Check("하루 기력보다 비싼 아이템은 가치가 없다", AIVillagePlanner.ItemValue(end, heavy, rules, defaults) == 0);
var broke = end; broke.gold = 150; broke.treeHP = 800; broke.mine = broke.forge = broke.farm = broke.barrier = broke.shop = 1;
Check("내일 지는 상황에서는 새로고침한다", Pick(broke).kind == AIVillageChoiceKind.Reroll);
var hopeless = broke; hopeless.treeHP = 300;
Check("회피 아이템 하나로도 살 수 없으면 새로고침하지 않는다", Pick(hopeless).kind != AIVillageChoiceKind.Reroll);
broke.gold = 149;
Check("새로고침 뒤 아이템을 살 골드가 없으면 하지 않는다", Pick(broke).kind == AIVillageChoiceKind.Done);
Check("초반에는 새로고침하지 않는다", Pick(Early()).kind != AIVillageChoiceKind.Reroll);
var held = new AIShopItem { price = 100, shieldGain = 300, held = 1, plan = new AIPlanItem { cost = 2, multiplier = 1 } }; var fresh = held; fresh.held = 0;
Check("이미 가진 아이템은 가치가 낮다", AIVillagePlanner.ItemValue(Early(), held, rules, defaults) < AIVillagePlanner.ItemValue(Early(), fresh, rules, defaults));

// 임의 상황에서 항상 끝나고 골드를 초과하지 않는다.
var random = new Random(7); bool legal = true; int longest = 0;
for (int n = 0; n < 2000; n++)
{
    var s = Early(); s.gold = random.Next(0, 6000); s.treeHP = random.Next(1, 30000); s.villageHP = random.Next(1, 5000);
    s.mine = random.Next(5); s.forge = random.Next(5); s.shop = random.Next(5); s.farm = random.Next(5); s.barrier = random.Next(5);
    s.firstTomorrow = random.Next(2) == 0; s.freeSlots = random.Next(0, 9); s.goldIncome = rules.goldIncome[s.mine];
    int steps = 0, rolls = 0;
    for (; steps < 60; steps++)
    {
        var c = Pick(s, new() { escape, held }, 50 + 20 * rolls);
        if (c.kind == AIVillageChoiceKind.Done) break;
        if (c.kind == AIVillageChoiceKind.Upgrade) s = s.Upgraded(c.building, rules);
        else { s.gold -= c.cost; if (c.kind == AIVillageChoiceKind.Buy) s.freeSlots--; else rolls++; }
        legal &= s.gold >= 0 && s.freeSlots >= 0;
    }
    longest = Math.Max(longest, steps);
}
Check("임의 상황 2000개에서 골드와 칸을 초과하지 않는다", legal);
Check("임의 상황 2000개에서 60번 안에 끝난다: " + longest, longest < 60);
Console.WriteLine($"규칙 검사 {passed} 통과, {failed} 실패");
Environment.ExitCode = failed;

var clock = Stopwatch.StartNew();
Console.WriteLine(string.Join(" ", Run(60, 1, Policies.New(defaults), Policies.Old)) + $"  {clock.ElapsedMilliseconds} ms");

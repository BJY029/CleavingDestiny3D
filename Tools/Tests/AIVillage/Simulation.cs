// 실제 전투 판단(AICombatMath, AILastHitPlanner)을 함께 쓰는 두 AI가 마을 정책만 다르게 싸우는 축약 시뮬레이션.
// 훔치기, 연막, 미구현 아이템은 다루지 않는다. 수치는 GameSetting, VillageBalanceData, Item 에셋과 같다.
public enum ItemClass { Common, Hero, Rare, Legendary }

public sealed record Item(string Id, int Cost, ItemClass Class, float Mult = 1, float Heal = 0)
{
    public bool Escape => Heal > 0 || Mult < 1;
    public int Price => Class switch { ItemClass.Common => 100, ItemClass.Hero => 300, ItemClass.Rare => 600, _ => 1200 };
}

public sealed record Theme(string Name, float VillageHP, float Rate, int Gold, int GoldIncome, int MinAtk, int MaxAtk, int Energy, int MaxEnergy,
    float Tree, float Growth, float MaxDamage)
{
    public static readonly Theme[] All =
    {
        new("clear", 5000, .3f, 500, 100, 900, 1100, 5, 8, 30000, 500, 4000),
        new("fog", 4500, .2f, 600, 120, 950, 1250, 6, 9, 33000, 550, 5000),
        new("storm", 5500, .4f, 400, 80, 750, 1150, 5, 10, 27000, 450, 3500)
    };
    public AIVillageRules Rules()
    {
        int Bonus(int l) => (int)Math.Round(2f * l * (l + 3f) / 4f);
        var l = Enumerable.Range(0, 5).ToArray();
        return new AIVillageRules
        {
            maxLevel = 5,
            upgradeCost = new[] { 100, 200, 400, 800, 0 },
            goldIncome = l.Select(i => i == 0 ? GoldIncome : 50 * ((i + 1) * (i + 1) + i + 1)).ToArray(),
            energyIncome = l.Select(i => Math.Min(Energy, MaxEnergy) + Bonus(i)).ToArray(),
            armor = l.Select(i => i == 0 ? 0 : 100 << (i - 1)).ToArray(),
            minAtk = l.Select(i => MinAtk - 50 * i).ToArray(),
            maxAtk = l.Select(i => MaxAtk + 150 * i).ToArray()
        };
    }
}

public sealed class Side
{
    public int Index;
    public Action<Game, Side> Village = null!;
    public int[] Levels = new int[5];
    public int Gold, Energy, CarryOver, GoldIncome;
    public float HP, Barrier, NightMulti = 1, NextAttackMulti = 1, DefenceMulti = 1, RatePenalty;
    public List<Item> Items = new();
    public int Level(AIVillageBuilding b) => Levels[(int)b];
    // 통계
    public int Spent, Bought, Rerolls;
    public int[] NightLevels = new int[5];
}

public sealed class Game
{
    public static readonly Item[] Catalog =
    {
        new("1000", 2, ItemClass.Common, 1.5f), new("1001", 2, ItemClass.Common, .8f), new("1002", 4, ItemClass.Hero, 2), new("1003", 3, ItemClass.Hero, .5f),
        new("1004", 7, ItemClass.Rare, 0), new("1005", 5, ItemClass.Rare), new("1006", 4, ItemClass.Rare), new("1007", 8, ItemClass.Legendary),
        new("2000", 2, ItemClass.Common), new("2001", 5, ItemClass.Rare), new("2002", 6, ItemClass.Rare), new("2003", 8, ItemClass.Legendary),
        new("3000", 3, ItemClass.Rare, 1, 1000), new("3002", 0, ItemClass.Legendary), new("3003", 2, ItemClass.Legendary),
        new("4000", 2, ItemClass.Common), new("4001", 2, ItemClass.Common), new("4002", 3, ItemClass.Rare), new("4003", 3, ItemClass.Hero),
        new("4004", 5, ItemClass.Hero), new("4005", 5, ItemClass.Hero), new("4007", 4, ItemClass.Rare, 1, 2000), new("4008", 8, ItemClass.Legendary),
        new("4009", 6, ItemClass.Legendary)
    };
    public const int Waves = 3, Capacity = 8;

    public readonly Theme Theme;
    public readonly AIVillageRules Rules;
    public readonly Random Rng;
    public readonly Side[] Sides;
    public readonly int First;
    public float Tree;
    public int Day = 1, Wave;

    public Game(Theme theme, Random rng, int first, Action<Game, Side> a, Action<Game, Side> b)
    {
        Theme = theme; Rules = theme.Rules(); Rng = rng; First = first; Tree = theme.Tree;
        Sides = new[] { new Side { Index = 0, Village = a }, new Side { Index = 1, Village = b } };
        foreach (var s in Sides) { s.HP = theme.VillageHP; s.Gold = theme.Gold; s.GoldIncome = theme.GoldIncome; s.Energy = theme.Energy; }
    }

    public Side Other(Side s) => Sides[1 - s.Index];
    public float NightBase => Math.Min(Theme.MaxDamage, 1500 + Theme.Growth * (Day - 1));
    public float Armor(Side s) => Rules.armor[s.Level(AIVillageBuilding.Barrier)];

    /// <returns>이긴 쪽의 번호, 비기면 -1. byVillage는 마을 파괴로 끝났는지.</returns>
    public int Play(out bool byVillage)
    {
        byVillage = false;
        for (; Day < 12; Day++)
        {
            for (Wave = 0; Wave < Waves; Wave++)
                for (int turn = 0; turn < 2; turn++)
                {
                    var side = Sides[(First + turn) % 2];
                    Turn(side);
                    if (Tree <= 0) return 1 - side.Index;
                }
            foreach (var s in Sides) s.Village(this, s);
            bool dead0 = Night(Sides[0]), dead1 = Night(Sides[1]);
            if (dead0 || dead1) { byVillage = true; return dead0 && dead1 ? -1 : dead0 ? 1 : 0; }
            foreach (var s in Sides)
            {
                s.Gold += s.GoldIncome; s.Barrier = 0; s.NightMulti = 1; s.DefenceMulti = 1; s.RatePenalty = 0;
                int farm = s.Level(AIVillageBuilding.Farm);
                s.Energy = Math.Min(Rules.energyIncome[farm] + s.CarryOver, Theme.MaxEnergy + Rules.energyIncome[farm] - Rules.energyIncome[0]);
                s.CarryOver = 0;
            }
        }
        return -1;
    }

    private bool Night(Side s) => (s.HP -= Math.Max(0, NightBase * s.NightMulti - (s.Barrier + Armor(s)) * s.DefenceMulti)) <= 0;

    public List<Item> Roll(float common, float hero, float rare, float legendary)
    {
        float[] weights = { common, hero, rare, legendary };
        var pool = Catalog.ToList();
        var result = new List<Item>();
        for (int i = 0; i < 3; i++)
        {
            float total = 0; for (int c = 0; c < 4; c++) if (pool.Any(x => (int)x.Class == c)) total += weights[c];
            double roll = Rng.NextDouble() * total; int cls = -1;
            for (int c = 0; c < 4; c++) { if (!pool.Any(x => (int)x.Class == c)) continue; cls = c; roll -= weights[c]; if (roll < 0) break; }
            var choices = pool.Where(x => (int)x.Class == cls).ToList();
            var item = choices[Rng.Next(choices.Count)];
            result.Add(item); pool.Remove(item);
        }
        return result;
    }

    public List<Item> ShopRoll(int level)
    {
        int d = Math.Min(level, 4) + 1;
        float rare = .05f + d * .05f, hero = d >= 3 ? .02f + (d - 3) * .03f : 0, legendary = d >= 4 ? .01f + (d - 4) * .01f : 0;
        return Roll(1 - rare - hero - legendary, hero, rare, legendary);
    }

    public static List<AIPlanItem> PlanItems(IEnumerable<Item> items, int energy) => items
        .Where(i => i.Cost <= energy && (i.Mult != 1 || i.Heal > 0))
        .Select(i => new AIPlanItem { cost = i.Cost, multiplier = i.Mult, treeHeal = i.Heal }).ToList();

    public AIFighter Fighter(Side s, int energy, Item? exclude = null)
    {
        var items = new List<Item>(s.Items); if (exclude != null) items.Remove(exclude);
        int forge = s.Level(AIVillageBuilding.Forge);
        return AILastHitPlanner.BuildFighter(Rules.minAtk[forge], Rules.maxAtk[forge], energy, PlanItems(items, energy));
    }

    private AIAttackState State(Side s, float multiplier, float rate)
    {
        bool later = Wave < Waves - 1;
        var o = Other(s);
        bool oppToday = later || First == s.Index;
        return new AIAttackState
        {
            treeHP = Tree, minAtk = Rules.minAtk[s.Level(AIVillageBuilding.Forge)], maxAtk = Rules.maxAtk[s.Level(AIVillageBuilding.Forge)],
            multiplier = multiplier, overrideDamage = -1, conversionRate = rate, incomingDamage = NightBase * s.NightMulti,
            defence = s.Barrier + Armor(s), remainingAttacks = Waves - Wave,
            me = Fighter(s, later ? s.Energy : Rules.energyIncome[s.Level(AIVillageBuilding.Farm)]),
            opponent = Fighter(o, oppToday ? o.Energy : Rules.energyIncome[o.Level(AIVillageBuilding.Farm)])
        };
    }

    // AIItemEvaluator.HoldValue와 AIItemSelector의 축약판
    public float Hold(Side s, Item item)
    {
        float tree = Tree / Theme.Tree, deficit = 1 - s.HP / Theme.VillageHP;
        if (item.Escape) return 150 * (1 - tree) * (1 - tree);
        if (item.Mult > 1) return 100 * tree * tree;
        float defence = AICombatMath.DefenceDeficit(NightBase * s.NightMulti, s.Barrier + Armor(s));
        return item.Id switch
        {
            "3002" => 200,
            "2000" or "2001" or "2002" or "2003" => 100 * MathF.Pow((deficit + defence) / 2, 2),
            _ => 0
        };
    }

    private void Pick(Side s)
    {
        if (s.Items.Count >= Capacity) return;
        float Score(Item i)
        {
            float comfort = Math.Clamp((s.HP / Theme.VillageHP - .5f) * 2, 0, 1) * Math.Clamp((Tree / Theme.Tree - .5f) * 2, 0, 1);
            int same = Math.Min(3, s.Items.Count(x => x.Id == i.Id));
            float score = Hold(s, i) + i.Class switch { ItemClass.Common => 10, ItemClass.Hero => 30, ItemClass.Rare => 60, _ => 100 } - 120 * same * same / 9f;
            int max = Theme.MaxEnergy + Rules.energyIncome[s.Level(AIVillageBuilding.Farm)] - Rules.energyIncome[0];
            if (i.Id == "1007" || i.Cost > max) score -= 500; else if (i.Cost > s.Energy) score -= 80;
            if (i.Id is "4000" or "4001" or "4002") score += 100 * comfort;
            if (i.Id is "4004" or "4005" or "4008") score += 150 * (1 - Other(s).HP / Theme.VillageHP);
            return score;
        }
        s.Items.Add(Roll(50, 30, 20, 10).MaxBy(Score)!);
    }

    private void Turn(Side s)
    {
        Pick(s);
        float multiplier = s.NextAttackMulti, rate = Math.Max(0, Theme.Rate - s.RatePenalty);
        s.NextAttackMulti = 1;
        bool lastWave = Wave == Waves - 1;
        var used = new HashSet<string>();
        for (int guard = 0; guard < 8; guard++)
        {
            var state = State(s, multiplier, rate);
            bool endgame = AILastHitPlanner.IsEndgame(state);
            int spendable = !lastWave && endgame ? s.Energy - state.me.escapeCost : s.Energy;
            bool emergency = s.HP <= .2f * Theme.VillageHP || Tree <= .15f * Theme.Tree;
            int budget = emergency ? s.Energy : (int)Math.Ceiling((float)s.Energy / (Waves - Wave));
            Item? best = null; float bestScore = lastWave && s.CarryOver == 0 ? 5 : 30;
            foreach (var item in s.Items)
            {
                if (item.Cost > budget || (used.Contains(item.Id) && item.Id is "2001" or "4003" or "4004" or "4005" or "3003")) continue;
                float lastHit = 0, score = 0;
                if (item.Mult != 1 || item.Heal > 0)
                {
                    var after = state; after.multiplier *= item.Mult; after.treeHP += item.Heal;
                    after.me = Fighter(s, lastWave ? Rules.energyIncome[s.Level(AIVillageBuilding.Farm)] : s.Energy - item.Cost, item);
                    if (item.Mult <= 1) lastHit = AICombatMath.ScoreRescue(state, item.Mult, item.Heal, 300, 100);
                    bool canPay = item.Id != "4007" || s.HP - 500 > Math.Max(0, state.incomingDamage - state.defence);
                    if (lastHit <= 0 && endgame && canPay) lastHit = AILastHitPlanner.ScoreImprovement(state, after, 150, 100);
                    score = lastHit;
                    if (score <= 0 && item.Mult > 1 && !AILastHitPlanner.IsWorse(state, after))
                        score = AICombatMath.ScoreBoost(state, item.Mult, 100 * Math.Max(MathF.Pow(Tree / Theme.Tree, 2),
                            AICombatMath.VillageThreat(state.incomingDamage, state.defence, s.HP)));
                }
                else score = item.Id switch
                {
                    "4003" => AICombatMath.ScoreFinisher(state, Rules.minAtk[Other(s).Level(AIVillageBuilding.Forge)], 1.3f, 0, 150),
                    "3003" => lastWave && AICombatMath.CarryOverGain(s.Energy - 2, Rules.energyIncome[s.Level(AIVillageBuilding.Farm)],
                        Theme.MaxEnergy + Rules.energyIncome[s.Level(AIVillageBuilding.Farm)] - Rules.energyIncome[0]) is >= 2 and var gain ? 30 + gain : 0,
                    "2001" when multiplier < 1 => 0,
                    "2002" => s.Items.Count > 1 ? NightBase * s.NightMulti * .03f : 0,
                    "4004" or "4005" or "4008" => 150 * (1 - Other(s).HP / Theme.VillageHP),
                    "3002" or "2000" or "2001" or "2003" => Hold(s, item),
                    _ => 0
                };
                if (item.Cost > spendable && lastHit <= 0) continue;
                if (score > bestScore) { bestScore = score; best = item; }
            }
            if (best == null) break;
            s.Items.Remove(best); s.Energy -= best.Cost; used.Add(best.Id);
            multiplier *= best.Mult; Tree = Math.Min(Theme.Tree, Tree + best.Heal);
            var other = Other(s);
            switch (best.Id)
            {
                case "2000": s.Barrier += 250; break;
                case "2001": rate = 1; break;
                case "2002":
                    var sacrifice = s.Items.OrderBy(i => Hold(s, i)).First(); s.Items.Remove(sacrifice);
                    s.NightMulti *= 1 - (.3f + .1f * (int)sacrifice.Class); break;
                case "2003": float moved = other.Barrier * .3f; other.Barrier -= moved; s.Barrier += moved; break;
                case "3002": s.Energy += 3; break;
                case "3003": s.CarryOver = 1; break;
                case "4003": other.NextAttackMulti *= 1.3f; break;
                case "4004": other.DefenceMulti = .7f; break;
                case "4005": other.RatePenalty = .15f; break;
                case "4007": s.HP -= 500; break;
                case "4008": other.Barrier *= .5f; break;
            }
        }
        if (lastWave && s.CarryOver > 0) s.CarryOver = s.Energy;
        var final = State(s, multiplier, rate);
        int damage = AICombatMath.FinalDamage(AICombatMath.ChooseBaseDamage(final, Rng.Next(-50, 51)), multiplier);
        Tree -= damage; s.Barrier += damage * rate;
    }
}

public static class Policies
{
    // 수정 전 AIVillageUpgrader.CalculateScore와 상점 구매를 그대로 옮긴 것
    public static void Old(Game g, Side s)
    {
        float[] weight = { 1.2f, .8f, .7f, 1f, .9f };
        bool shopTried = false; List<Item>? offer = null;
        while (true)
        {
            int best = -1, bestScore = -1;
            float wave = 2f / 3f;
            for (int b = 0; b < 6; b++)
            {
                int score;
                if (b == 5) score = !shopTried && s.Items.Count < Game.Capacity && s.Gold > 400 ? (int)((1 - s.Items.Count / 8f) * 50) : 0;
                else
                {
                    int level = s.Levels[b], cost = g.Rules.upgradeCost[level];
                    if (cost <= 0 || cost > s.Gold) continue;
                    float v = 50 * weight[b];
                    int max = g.Theme.MaxEnergy + g.Rules.energyIncome[s.Levels[3]] - g.Rules.energyIncome[0];
                    v += (AIVillageBuilding)b switch
                    {
                        AIVillageBuilding.Mine => (1 - wave) * 60 + (level < 2 ? 50 : 0),
                        AIVillageBuilding.Farm => (1 - (float)s.Energy / max) * 40,
                        AIVillageBuilding.Forge => wave * 80 + Math.Clamp(g.Tree / 10000, 0, 1) * 40,
                        AIVillageBuilding.Shop => wave * 70 + (s.Gold > 1200 ? 30 : 0),
                        _ => Barrier()
                    };
                    float Barrier()
                    {
                        float hp = s.HP / g.Theme.VillageHP, night = Math.Max(0, g.NightBase * s.NightMulti - s.Barrier - g.Armor(s));
                        return (hp < .5f ? (1 - hp) * 150 : 0) + (night > 0 ? 50 : 0) + (night >= s.HP ? 200 : 0);
                    }
                    score = (int)Math.Max(0, v - level * 35);
                }
                if (score > bestScore) { bestScore = score; best = b; }
            }
            if (best < 0 || bestScore <= 0) return;
            if (best == 5)
            {
                offer ??= g.ShopRoll(s.Levels[2] + 1);
                var item = offer.FirstOrDefault(i => i.Price <= s.Gold);
                if (item == null) shopTried = true; else { Buy(s, item); offer.Remove(item); }
                continue;
            }
            Upgrade(g, s, (AIVillageBuilding)best);
        }
    }

    public static void Upgrade(Game g, Side s, AIVillageBuilding b)
    {
        int cost = g.Rules.upgradeCost[s.Level(b)];
        s.Gold -= cost; s.Spent += cost; s.Levels[(int)b]++;
        if (b == AIVillageBuilding.Mine) s.GoldIncome = g.Rules.goldIncome[s.Level(b)];
    }

    public static void Buy(Side s, Item item) { s.Gold -= item.Price; s.Spent += item.Price; s.Bought++; s.Items.Add(item); }

    public static AIVillageState Snapshot(Game g, Side s)
    {
        var o = g.Other(s);
        var r = g.Rules;
        float Average(Side x) => (r.minAtk[x.Levels[1]] + r.maxAtk[x.Levels[1]]) * .5f;
        return new AIVillageState
        {
            gold = s.Gold, mine = s.Levels[0], forge = s.Levels[1], shop = s.Levels[2], farm = s.Levels[3], barrier = s.Levels[4], goldIncome = s.GoldIncome,
            villageHP = s.HP, maxVillageHP = g.Theme.VillageHP, nightDamage = g.NightBase * s.NightMulti, damageGrowth = g.NightGrowth, maxNightDamage = g.NightCap,
            shield = s.Barrier, dailyShield = Average(s) * 3 * g.Theme.Rate, treeHP = g.Tree, dailyTreeDamage = (Average(s) + Average(o)) * 3 * 1.2f,
            firstTomorrow = g.First == s.Index, opponent = g.Fighter(o, r.energyIncome[o.Levels[3]]),
            items = Game.PlanItems(s.Items, int.MaxValue), freeSlots = Game.Capacity - s.Items.Count
        };
    }

    // 상점까지 포함한 새 정책. 실제 게임에서는 AIVillageUpgrader가 같은 순서로 진행한다.
    public static Action<Game, Side> New(AIVillageWeights w) => (g, s) =>
    {
        var offer = g.ShopRoll(s.Levels[2]);
        int rerolls = 0;
        while (true)
        {
            var state = Snapshot(g, s);
            var choice = AIVillagePlanner.Choose(state, g.Rules, w, offer.Select(i => new AIShopItem
            {
                price = i.Price, plan = new AIPlanItem { cost = i.Cost, multiplier = i.Mult, treeHeal = i.Heal },
                shieldGain = ShieldGain(g, s, i), held = s.Items.Count(x => x.Id == i.Id)
            }).ToList(), 50 + 20 * rerolls);
            if (choice.kind == AIVillageChoiceKind.Done) return;
            if (choice.kind == AIVillageChoiceKind.Upgrade) Upgrade(g, s, choice.building);
            else if (choice.kind == AIVillageChoiceKind.Buy) { Buy(s, offer[choice.item]); offer.RemoveAt(choice.item); }
            else { s.Gold -= 50 + 20 * rerolls++; s.Rerolls++; offer = g.ShopRoll(s.Levels[2]); }
        }
    };

    // 탐색용: 정해진 순서로 건물을 올리고(M F S A B), 남는 골드는 쓰지 않는다. strict면 다음 건물 값이 모일 때까지 기다린다.
    public static Action<Game, Side> Script(string order) => (g, s) =>
    {
        var done = new int[5];
        foreach (char c in order)
        {
            var b = (AIVillageBuilding)"MFSAB".IndexOf(c);
            if (done[(int)b]++ < s.Level(b)) continue;
            int cost = g.Rules.upgradeCost[s.Level(b)];
            if (cost <= 0) continue;
            if (cost > s.Gold) return;
            Upgrade(g, s, b);
        }
    };

    // 하룻밤에 더 막을 수 있는 예상 피해
    public static float ShieldGain(Game g, Side s, Item i)
    {
        float average = (g.Rules.minAtk[s.Levels[1]] + g.Rules.maxAtk[s.Levels[1]]) * .5f;
        return i.Id switch
        {
            "1000" or "1002" => average * (i.Mult - 1) * g.Theme.Rate, "2000" => i.Power, "2001" => average * (1 - g.Theme.Rate),
            "2002" => g.NightBase * (i.Power + .1f), "2003" => average * 3 * g.Theme.Rate * i.Power, _ => 0
        };
    }
}

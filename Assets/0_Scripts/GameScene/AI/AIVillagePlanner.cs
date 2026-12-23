using System;
using System.Collections.Generic;

//건물 레벨별 효과표. 인덱스는 내부 레벨(0부터)
public sealed class AIVillageRules
{
    public int maxLevel;
    public int[] upgradeCost;
    public int[] goldIncome;
    public int[] energyIncome;
    public int[] armor;
    public int[] minAtk;
    public int[] maxAtk;
}

public enum AIVillageBuilding { Mine, Forge, Shop, Farm, Barrier }

//마을 단계에 들어선 시점의 상황
public struct AIVillageState
{
    public int gold;
    public int mine, forge, shop, farm, barrier;
    public int goldIncome;

    public float villageHP;
    public float maxVillageHP;
    //오늘 밤과 그다음 밤에 들어올 피해, 피해 증가량의 상한
    public float nightDamage;
    public float damageGrowth;
    public float maxNightDamage;
    //이번 밤에만 적용되는 방어막
    public float shield;
    //하루 동안 공격으로 얻는 방어막 예상치
    public float dailyShield;

    public float treeHP;
    //하루 동안 두 플레이어가 나무에 가하는 예상 데미지
    public float dailyTreeDamage;

    //내일의 막타 수읽기
    public bool firstTomorrow;
    public AIFighter opponent;
    public IReadOnlyList<AIPlanItem> items;
    public int freeSlots;

    public int Level(AIVillageBuilding building) => building switch
    {
        AIVillageBuilding.Mine => mine,
        AIVillageBuilding.Forge => forge,
        AIVillageBuilding.Shop => shop,
        AIVillageBuilding.Farm => farm,
        _ => barrier
    };

    public AIVillageState Upgraded(AIVillageBuilding building, AIVillageRules rules)
    {
        AIVillageState next = this;
        next.gold -= rules.upgradeCost[Level(building)];
        switch (building)
        {
            case AIVillageBuilding.Mine: next.mine++; next.goldIncome = rules.goldIncome[next.mine]; break;
            case AIVillageBuilding.Forge: next.forge++; break;
            case AIVillageBuilding.Shop: next.shop++; break;
            case AIVillageBuilding.Farm: next.farm++; break;
            default: next.barrier++; break;
        }
        return next;
    }
}

//상점에 진열된 아이템 하나
public struct AIShopItem
{
    public int price;
    public AIPlanItem plan;
    //하룻밤에 더 막을 수 있는 예상 피해
    public float shieldGain;
    //이미 보유한 같은 아이템 수
    public int held;
}

public enum AIVillageChoiceKind { Done, Upgrade, Buy, Reroll }

public struct AIVillageChoice
{
    public AIVillageChoiceKind kind;
    public AIVillageBuilding building;
    public int item;
    public float value;
    public int cost;
}

//마을 판단에 사용하는 가중치. 값의 단위는 골드이며 Tools/Tests/AIVillage의 대량 대결로 정했다.
public struct AIVillageWeights
{
    public float income;         //앞으로 받을 골드 1의 현재 가치
    public float energyPerDay;   //기력 1을 하루 더 받는 가치
    public float attackRange;    //공격 범위 1을 하루 동안 넓히는 가치
    public float armor;          //여유가 있을 때 방벽 1이 하룻밤 막아 주는 가치
    public float armorInDanger;  //마을이 위험할 때의 가치
    public float shopLevel;      //상점 레벨 1의 하루 가치
    public float escapeItem;     //막타 회피 능력(최소 데미지 비율 1 감소)의 가치
    public float boostItem;      //추가 방어막 1의 가치
    public float rescue;         //내일의 수읽기 결과를 한 단계 개선하는 가치
    public float minRatio;       //가치/비용이 이보다 낮으면 사지 않는다

    public static AIVillageWeights Default => new AIVillageWeights
    {
        income = 1.6f, energyPerDay = 60f, attackRange = 1.2f, armor = 0.15f, armorInDanger = 1.4f, shopLevel = 150f,
        escapeItem = 300f, boostItem = 0.2f, rescue = 3000f, minRatio = 0.02f
    };
}

//마을 업그레이드와 상점 구매를 골드 대비 가치로 비교한다.
//Unity/Photon에 의존하지 않으므로 Tools/Tests/AIVillage에서 단독으로 검증한다.
public static class AIVillagePlanner
{
    public const int BuildingCount = 5;

    //나무가 쓰러질 때까지 남은 날 수
    public static float DaysLeft(in AIVillageState s) =>
        Math.Max(0.3f, s.treeHP / Math.Max(1f, s.dailyTreeDamage));

    //오늘 밤 이후, 골드를 쓰고 그 효과를 볼 수 있는 밤의 수
    public static float NightsLeft(in AIVillageState s) => Math.Max(0f, DaysLeft(s) - 0.5f);

    //지금 방벽으로 남은 밤을 모두 지낸 뒤의 마을 체력
    public static float ProjectedHP(in AIVillageState s, AIVillageRules rules)
    {
        float hp = s.villageHP, damage = s.nightDamage, armor = rules.armor[s.barrier];
        int nights = 1 + (int)Math.Ceiling(DaysLeft(s) - 0.5f);
        for (int night = 0; night < nights; night++)
        {
            hp -= Math.Max(0f, damage - armor - (night == 0 ? s.shield : s.dailyShield));
            damage = Math.Min(s.maxNightDamage, damage + s.damageGrowth);
        }
        return hp;
    }

    public static bool DiesTonight(in AIVillageState s, AIVillageRules rules) =>
        s.villageHP <= s.nightDamage - rules.armor[s.barrier] - s.shield;

    //남은 골드로 방벽을 더 올려 오늘 밤을 넘길 수 있는지
    private static bool CanSurviveTonight(AIVillageState s, AIVillageRules rules)
    {
        while (DiesTonight(s, rules))
        {
            if (s.barrier >= rules.maxLevel - 1 || rules.upgradeCost[s.barrier] > s.gold) return false;
            s = s.Upgraded(AIVillageBuilding.Barrier, rules);
        }
        return true;
    }

    //지금 할 수 있는 행동 중 비용 대비 가치가 가장 높은 것을 고른다. 살 만한 것이 없으면 골드를 남긴다.
    public static AIVillageChoice Choose(in AIVillageState s, AIVillageRules rules, in AIVillageWeights w,
        IReadOnlyList<AIShopItem> offer, int rerollCost)
    {
        var best = new AIVillageChoice { kind = AIVillageChoiceKind.Done };
        float bestRatio = w.minRatio;
        for (int i = 0; i < BuildingCount; i++)
        {
            var building = (AIVillageBuilding)i;
            int cost = rules.upgradeCost[s.Level(building)];
            if (cost <= 0 || cost > s.gold) continue;
            Consider(new AIVillageChoice { kind = AIVillageChoiceKind.Upgrade, building = building, cost = cost,
                value = UpgradeValue(s, building, rules, w) }, ref best, ref bestRatio);
        }
        for (int i = 0; i < offer.Count; i++)
        {
            if (offer[i].price > s.gold) continue;
            Consider(new AIVillageChoice { kind = AIVillageChoiceKind.Buy, item = i, cost = offer[i].price,
                value = ItemValue(s, offer[i], rules, w) }, ref best, ref bestRatio);
        }
        if (s.freeSlots > 0 && rerollCost + 100 <= s.gold)
            Consider(new AIVillageChoice { kind = AIVillageChoiceKind.Reroll, cost = rerollCost,
                value = RerollValue(s, rules, w) }, ref best, ref bestRatio);
        return best;
    }

    private static void Consider(AIVillageChoice choice, ref AIVillageChoice best, ref float bestRatio)
    {
        float ratio = choice.value / Math.Max(1, choice.cost);
        if (ratio <= bestRatio) return;
        bestRatio = ratio;
        best = choice;
    }

    //내일 막타에 몰리고 회피 아이템 하나로 벗어날 수 있을 때만 새로고침한다. 그 외의 새로고침은 손해다.
    private static float RerollValue(in AIVillageState s, AIVillageRules rules, in AIVillageWeights w)
    {
        if (TomorrowOutcome(s, rules) >= 0) return 0f;
        return TomorrowOutcome(WithItem(s, TypicalEscape), rules) >= 0 ? w.rescue * 0.15f : 0f;
    }

    //상점에서 기대할 수 있는 대표적인 회피 아이템(1003과 같은 성능)
    private static readonly AIPlanItem TypicalEscape = new AIPlanItem { cost = 3, multiplier = 0.5f };

    private static AIVillageState WithItem(AIVillageState s, AIPlanItem item)
    {
        s.items = new List<AIPlanItem>(s.items ?? Array.Empty<AIPlanItem>()) { item };
        return s;
    }

    //업그레이드 하나의 가치(골드)
    public static float UpgradeValue(in AIVillageState s, AIVillageBuilding building, AIVillageRules rules, in AIVillageWeights w)
    {
        int level = s.Level(building);
        if (level >= rules.maxLevel - 1) return 0f;
        AIVillageState next = s.Upgraded(building, rules);
        float days = DaysLeft(s);
        float value = 0f;
        switch (building)
        {
            case AIVillageBuilding.Mine:
                value = (next.goldIncome - s.goldIncome) * NightsLeft(s) * w.income;
                break;
            case AIVillageBuilding.Farm:
                value = (rules.energyIncome[level + 1] - rules.energyIncome[level]) * days * w.energyPerDay;
                break;
            case AIVillageBuilding.Forge:
                value = (rules.maxAtk[level + 1] - rules.maxAtk[level] + rules.minAtk[level] - rules.minAtk[level + 1]) * days * w.attackRange;
                break;
            case AIVillageBuilding.Shop:
                value = NightsLeft(s) * w.shopLevel;
                break;
            case AIVillageBuilding.Barrier:
                if (DiesTonight(s, rules)) return CanSurviveTonight(next, rules) ? 100000f : 0f;
                //예상 체력이 낮을수록 방벽의 가치가 커진다.
                float safety = Math.Max(0f, Math.Min(1f, ProjectedHP(s, rules) / (0.4f * s.maxVillageHP)));
                value = (rules.armor[level + 1] - rules.armor[level]) * days * (w.armorInDanger + (w.armor - w.armorInDanger) * safety);
                break;
        }
        return value + PlanGain(s, next, rules) * w.rescue;
    }

    //내일 첫 차례를 시작할 때의 수읽기 결과(-1 패배, 0 알 수 없음, 1 승리)
    public static int TomorrowOutcome(in AIVillageState s, AIVillageRules rules)
    {
        if (s.opponent.minAtk <= 0) return 0;
        AIFighter me = AILastHitPlanner.BuildFighter(rules.minAtk[s.forge], rules.maxAtk[s.forge],
            rules.energyIncome[s.farm], s.items ?? Array.Empty<AIPlanItem>());
        return s.firstTomorrow
            ? AILastHitPlanner.MoverOutcome((int)Math.Ceiling(s.treeHP), me, s.opponent)
            : -AILastHitPlanner.MoverOutcome((int)Math.Ceiling(s.treeHP), s.opponent, me);
    }

    private static int PlanGain(in AIVillageState before, in AIVillageState after, AIVillageRules rules) =>
        TomorrowOutcome(after, rules) - TomorrowOutcome(before, rules);

    //상점 아이템 하나의 가치(골드)
    public static float ItemValue(in AIVillageState s, in AIShopItem shopItem, AIVillageRules rules, in AIVillageWeights w)
    {
        AIPlanItem item = shopItem.plan;
        //인벤토리가 가득 찼거나 하루 기력으로 쓸 수 없는 아이템
        if (s.freeSlots <= 0 || item.cost > rules.energyIncome[s.farm]) return 0f;
        float days = DaysLeft(s);
        float value = shopItem.shieldGain * w.boostItem;
        bool escape = item.treeHeal > 0f || item.multiplier < 1f;
        if (escape)
        {
            //종반이 가까울수록 회피 아이템이 중요하다.
            float reduce = 1f - item.multiplier + item.treeHeal / Math.Max(1f, rules.minAtk[s.forge]);
            value += Math.Min(1.5f, reduce) * w.escapeItem / Math.Max(1f, days);
        }
        value /= 1f + shopItem.held;
        if (!escape && item.multiplier == 1f) return value;

        return value + PlanGain(s, WithItem(s, item), rules) * w.rescue;
    }
}

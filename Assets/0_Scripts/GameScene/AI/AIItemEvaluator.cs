using System.Collections.Generic;
using UnityEngine;

//아이템 선택/사용/희생에서 공통으로 사용하는 아이템 평가
public static class AIItemEvaluator
{
    //효과가 아직 구현되지 않아 사용해도 기력만 소모되는 아이템(콤보 수행)
    private static readonly HashSet<string> unimplementedItemIds = new HashSet<string> { "1007" };

    public static bool IsUnimplemented(ItemSO item) => unimplementedItemIds.Contains(item.itemId);

    //해당 상태 효과를 부여하는 아이템이면 정의를 반환, 아니면 null
    public static StatusSpec FindStatus(ItemSO item, string statusId)
    {
        foreach (var effect in item.effects)
        {
            if (effect.effectType == ItemEffect.AddStatus && effect.statusSpce != null && effect.statusSpce.statusId == statusId)
                return effect.statusSpce;
        }
        return null;
    }

    //사용한 턴의 내 공격 데미지에 곱해지는 배수. 데미지 배수 아이템이 아니면 false
    public static bool TryGetAttackMultiplier(ItemSO item, out float multiplier)
    {
        multiplier = 1f;
        bool found = false;
        foreach (var effect in item.effects)
        {
            if (effect.effectType != ItemEffect.AddStatus || effect.statusSpce == null) continue;
            switch (effect.statusSpce.statusId)
            {
                case "DMG_SHARPEN":
                case "DMG_DULL":
                case "DMG_DOUBLE":
                case "DMG_RUSTY":
                case "DMG_GREASED": //배수 0
                    multiplier *= effect.statusSpce.multiplier;
                    found = true;
                    break;
            }
        }
        return found;
    }

    //막타를 피할 때 쓰기 위해 남겨 둘 가치가 있는 아이템
    public static bool IsEscapeItem(ItemSO item) =>
        GetTreeHeal(item) > 0f || (TryGetAttackMultiplier(item, out float multiplier) && multiplier < 1f);

    //인벤토리와 기력으로 다음 턴에 할 수 있는 공격 능력을 구한다. excludeItemId는 이번에 사용할 아이템(1개만 제외)
    public static AIFighter BuildFighter(int minAtk, int maxAtk, int energy, float villageHP, string invStr, int invCap,
        string excludeItemId = null)
    {
        return AILastHitPlanner.BuildFighter(minAtk, maxAtk, energy, CollectPlanItems(energy, villageHP, invStr, invCap, excludeItemId));
    }

    //막타 수읽기에 영향을 주는 보유 아이템. energy로 사용할 수 없는 아이템은 제외한다.
    public static List<AIPlanItem> CollectPlanItems(int energy, float villageHP, string invStr, int invCap, string excludeItemId = null)
    {
        var items = new List<AIPlanItem>();
        foreach (var slot in ItemInfoSerializer.Decode(invStr, invCap))
        {
            if (slot.uniqueId <= 0) continue;
            if (slot.itemID == excludeItemId)
            {
                excludeItemId = null;
                continue;
            }
            ItemSO item = ItemDB.Instance.Get(slot.itemID);
            if (item == null || item.itemCost > energy) continue;

            AIPlanItem plan = ToPlanItem(item);
            if (plan.multiplier == 1f && plan.treeHeal <= 0f) continue;
            float villageCost = GetVillageCost(item);
            if (villageCost > 0f && villageCost >= villageHP) continue;
            items.Add(plan);
        }
        return items;
    }

    public static AIPlanItem ToPlanItem(ItemSO item)
    {
        TryGetAttackMultiplier(item, out float multiplier);
        return new AIPlanItem { cost = item.itemCost, multiplier = multiplier, treeHeal = GetTreeHeal(item) };
    }

    //아이템 하나로 하룻밤에 더 막을 수 있는 예상 피해
    public static float ExpectedShield(ItemSO item, float averageDamage, float conversionRate, float dailyShield, float nightDamage, RoomSetting room)
    {
        if (TryGetAttackMultiplier(item, out float multiplier))
            return averageDamage * Mathf.Max(0f, multiplier - 1f) * conversionRate;
        if (FindStatus(item, "DEF_SILVER") != null) return averageDamage * Mathf.Max(0f, 1f - conversionRate);
        if (item.itemId == "2002") return nightDamage * room.common_reduction_rate;
        return SumImmediate(item, ItemEffect.DeltaVillageShield)
            + SumImmediate(item, ItemEffect.TransferOpponentShieldPct) * dailyShield;
    }

    public static float GetTreeHeal(ItemSO item) => SumImmediate(item, ItemEffect.DeltaTreeUp);

    //나무 회복의 대가로 소모하는 마을 체력(헌납)
    public static float GetVillageCost(ItemSO item) => Mathf.Max(0f, -SumImmediate(item, ItemEffect.DeltaVillageHp));

    private static float SumImmediate(ItemSO item, ItemEffect type)
    {
        float sum = 0f;
        foreach (var effect in item.effects)
        {
            if (effect.effectType == type) sum += effect.floatValue1;
        }
        return sum;
    }

    //현재 상황에서 아이템을 보유할 가치. 이번 턴에 사용할지는 AIInventoryManager에서 별도로 판단한다.
    public static float HoldValue(ItemSO item, AIContext ctx, AIItemScoreTableSO table, PlayerSetting player, RoomSetting room)
    {
        if (IsUnimplemented(item)) return 0f;

        float treeRatio = ctx.curTreeHP / room.treeHP;
        float villageDeficit = 1f - ctx.curVillageHP / player.villageHP;
        float treeHealValue = table.healTreeMaxScore * Mathf.Pow(1f - treeRatio, 2f);
        float dmgTreeValue = table.dmgTreeMaxScore * Mathf.Pow(treeRatio, 2f);

        //분류(type)가 아닌 실제 효과를 기준으로 판단한다.
        if (TryGetAttackMultiplier(item, out float multiplier))
            return multiplier < 1f ? treeHealValue : dmgTreeValue;
        if (GetTreeHeal(item) > 0f) return treeHealValue;

        switch (item.type)
        {
            case ItemType.Heal:
                if (item.target == ItemTarget.SelfVillage)
                    return table.defVillageMaxScore * Mathf.Pow(villageDeficit, 2f);
                //기력 회복주 아이템
                if (item.itemId == "3002")
                {
                    var inv = ItemInfoSerializer.Decode(ctx.curInvStr, ctx.curInvCap);
                    if (ItemInfoSerializer.GetItemCostAvg(inv) < ctx.curEnergy + 3) return table.healEnergyScore;
                }
                return 0f;

            case ItemType.Defence:
                if (item.target != ItemTarget.SelfVillage) return 0f;
                float defenceDeficit = AICombatMath.DefenceDeficit(ctx.curTreeToxicDmg, ctx.TotalDefence);
                return table.defVillageMaxScore * Mathf.Pow((villageDeficit + defenceDeficit) / 2f, 2f);

            default:
                return 0f;
        }
    }
}

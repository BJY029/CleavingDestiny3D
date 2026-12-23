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

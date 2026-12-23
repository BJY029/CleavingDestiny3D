using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Photon.Pun;
using UnityEngine;
using Village;

//마을 단계에서 AI의 업그레이드와 상점 이용을 진행한다. 무엇을 할지는 AIVillagePlanner가 결정한다.
public class AIVillageUpgrader : AILogicModule
{
    //하루 동안 나무에 들어가는 데미지 중 아이템으로 늘어나는 비율
    private const float ItemDamageRatio = 1.2f;
    //규칙 변경 등으로 판단이 끝나지 않는 경우를 막는 상한
    private const int MaxActions = 60;

    private IVillageManager villageManager;
    private IVillageStatProvider statProvider;
    private VillageSceneManager villageSceneManager;

    private string[] shopOffer;
    private int shopOfferTurn = -1;
    private int rerollCount;

    private CancellationTokenSource villageCts;

    public async UniTask EnterVillage()
    {
        CancelVillage();
        villageCts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        CancellationToken token = villageCts.Token;

        try
        {
            await UniTask.WaitUntil(() => VillageSystem.Instance != null, cancellationToken: token);
            villageManager = VillageSystem.VillageLogic;
            statProvider = VillageSystem.VillageStat;
            if (villageSceneManager == null) villageSceneManager = FindFirstObjectByType<VillageSceneManager>();

            Debug.Log($"[AI {brain.MyActorNum}] 마을 업그레이드 단계 진입");
            await SpendGold(token);
            Debug.Log($"[AI {brain.MyActorNum}] 마을 업그레이드 완료");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            //판단에 실패해도 준비 완료를 알려 마을 단계가 멈추지 않게 한다.
            Debug.LogException(e);
        }

        if (villageSceneManager != null) villageSceneManager.SetPlayerReady(brain.MyActorNum, true);
    }

    //마을 단계가 끝나면 남은 행동을 중단한다.
    public void ExitVillage() => CancelVillage();

    private void OnDestroy() => CancelVillage();

    private void CancelVillage()
    {
        if (villageCts == null) return;
        villageCts.Cancel();
        villageCts.Dispose();
        villageCts = null;
    }

    private async UniTask SpendGold(CancellationToken token)
    {
        AIVillageRules rules = BuildRules();
        AIVillageWeights weights = AIVillageWeights.Default;
        PrepareShopOffer();

        for (int i = 0; i < MaxActions; i++)
        {
            AIContext context = brain.GetCurAIStat(brain.MyActorNum);
            AIVillageState state = BuildState(context, rules);
            List<AIShopItem> items = BuildShopItems(context, state, rules, out List<int> offerIndices);
            int rerollCost = statProvider.VillageBalance.GetShopReloadCost(rerollCount);

            AIVillageChoice choice = AIVillagePlanner.Choose(state, rules, weights, items, rerollCost);
            if (choice.kind == AIVillageChoiceKind.Done) return;
            if (!Execute(choice, state, offerIndices)) return;

            //골드 차감이 반영된 뒤 다음 행동을 판단한다.
            int goldBefore = state.gold;
            await UniTask.WhenAny(
                UniTask.WaitUntil(() => villageManager.GetMyGold(brain.MyActorNum) != goldBefore, cancellationToken: token),
                UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: token));
            token.ThrowIfCancellationRequested();
            if (villageManager.GetMyGold(brain.MyActorNum) == goldBefore) return;
        }
    }

    private bool Execute(in AIVillageChoice choice, in AIVillageState state, List<int> offerIndices)
    {
        int actor = brain.MyActorNum;
        switch (choice.kind)
        {
            case AIVillageChoiceKind.Upgrade:
                Debug.Log($"[AI {actor}] 업그레이드 선택: {choice.building} Lv{state.Level(choice.building) + 2} ({choice.cost}G, 가치 {choice.value:F0})");
                return villageManager.TryUpgradeLevel(ToVillageType(choice.building), actor);

            case AIVillageChoiceKind.Buy:
                int index = offerIndices[choice.item];
                Debug.Log($"[AI {actor}] Buying item: {shopOffer[index]} ({choice.cost}G, 가치 {choice.value:F0})");
                //AI도 MasterClient가 골드와 인벤토리를 함께 검증해 처리합니다.
                if (!InventoryAuthority.Instance.TryBuyShopItemForAI(actor, shopOffer[index])) return false;
                shopOffer[index] = null;
                return true;

            default:
                Debug.Log($"[AI {actor}] 상점 새로고침 ({choice.cost}G)");
                villageManager.AddGold(-choice.cost, actor);
                rerollCount++;
                RollShop();
                return true;
        }
    }

    // ---------- 상점 ----------

    //같은 마을 단계에 다시 들어온 경우 기존 목록과 새로고침 횟수를 유지한다.
    private void PrepareShopOffer()
    {
        int turn = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
        if (shopOffer != null && shopOfferTurn == turn) return;
        shopOfferTurn = turn;
        rerollCount = 0;
        RollShop();
    }

    private void RollShop()
    {
        //플레이어의 상점과 같은 레벨 기준을 사용한다.
        shopOffer = OfferAuthority.Instance == null ? Array.Empty<string>() : OfferAuthority.Instance.GetShopOffer(
            brain.MyActorNum, shopOfferTurn + 1, rerollCount, statProvider.GetVillageLevel(VillageType.Shop, brain.MyActorNum));
    }

    private List<AIShopItem> BuildShopItems(in AIContext context, in AIVillageState state, AIVillageRules rules, out List<int> offerIndices)
    {
        var items = new List<AIShopItem>();
        offerIndices = new List<int>();
        var inventory = ItemInfoSerializer.Decode(context.curInvStr, context.curInvCap);
        float averageDamage = (rules.minAtk[state.forge] + rules.maxAtk[state.forge]) * 0.5f;
        for (int i = 0; i < shopOffer.Length; i++)
        {
            if (string.IsNullOrEmpty(shopOffer[i]) || shopOffer[i] == "Error") continue;
            ItemSO item = ItemDB.Instance.Get(shopOffer[i]);
            if (item == null || AIItemEvaluator.IsUnimplemented(item)) continue;
            //나무 회복의 대가로 마을이 무너지는 아이템
            if (AIItemEvaluator.GetVillageCost(item) >= context.curVillageHP) continue;

            items.Add(new AIShopItem
            {
                price = statProvider.VillageBalance.GetItemPrice(item.itemClass),
                plan = AIItemEvaluator.ToPlanItem(item),
                shieldGain = AIItemEvaluator.ExpectedShield(item, averageDamage, playerSetting.barrierConversionRate,
                    state.dailyShield, state.nightDamage, roomSetting),
                held = ItemInfoSerializer.FindDuplicatedItem(inventory, item.itemId)
            });
            offerIndices.Add(i);
        }
        return items;
    }

    // ---------- 상황 정리 ----------

    private AIVillageRules BuildRules()
    {
        int count = statProvider.VillageBalance.MaxLevel;
        var rules = new AIVillageRules
        {
            maxLevel = count,
            upgradeCost = new int[count],
            goldIncome = new int[count],
            energyIncome = new int[count],
            armor = new int[count],
            minAtk = new int[count],
            maxAtk = new int[count]
        };
        for (int level = 0; level < count; level++)
        {
            rules.upgradeCost[level] = statProvider.GetLevelUpgradedCost(VillageType.Mine, level);
            rules.goldIncome[level] = level == 0 ? playerSetting.initialDayGoldIncome : statProvider.GetGoldIncomePerDay(level);
            rules.energyIncome[level] = Mathf.Min(statProvider.GetEnergyIncomePerDay(level), statProvider.GetMaxEnergy(level));
            rules.armor[level] = statProvider.GetBarrierArmor(level);
            (rules.minAtk[level], rules.maxAtk[level]) = statProvider.GetAxeRangeDamage(level);
        }
        return rules;
    }

    private AIVillageState BuildState(in AIContext context, AIVillageRules rules)
    {
        int actor = brain.MyActorNum;
        int opponent = PhotonNetwork.LocalPlayer.ActorNumber;
        int forge = statProvider.GetVillageLevel(VillageType.Forge, actor);
        int farm = statProvider.GetVillageLevel(VillageType.Farm, actor);
        float average = (rules.minAtk[forge] + rules.maxAtk[forge]) * 0.5f;
        float opponentAverage = (context.oppMinAtk + PhotonPropertyHelper.GetPlayerProp<int>(opponent, PlayerPropKeys.MaxAtkPow)) * 0.5f;
        int[] turnOrder = PhotonPropertyHelper.GetRoomProp<int[]>(RoomPropKeys.TurnOrder);
        var inventory = ItemInfoSerializer.Decode(context.curInvStr, context.curInvCap);

        return new AIVillageState
        {
            gold = villageManager.GetMyGold(actor),
            mine = statProvider.GetVillageLevel(VillageType.Mine, actor),
            forge = forge,
            shop = statProvider.GetVillageLevel(VillageType.Shop, actor),
            farm = farm,
            barrier = statProvider.GetVillageLevel(VillageType.Barrier, actor),
            goldIncome = PhotonPropertyHelper.GetPlayerProp(actor, PlayerPropKeys.DayGoldIncome, playerSetting.initialDayGoldIncome),

            villageHP = context.curVillageHP,
            maxVillageHP = playerSetting.villageHP,
            nightDamage = context.curTreeToxicDmg,
            damageGrowth = roomSetting.poisonDamageIncreasePerDay,
            maxNightDamage = roomSetting.maxPoisonDamage,
            shield = context.curVillageBarrier,
            dailyShield = average * context.maxWaveCnt * playerSetting.barrierConversionRate,

            treeHP = context.curTreeHP,
            dailyTreeDamage = (average + opponentAverage) * context.maxWaveCnt * ItemDamageRatio,

            firstTomorrow = turnOrder != null && turnOrder.Length > 0 && turnOrder[0] == actor,
            //상대의 마을 행동은 알 수 없으므로 현재 레벨의 내일 기력으로 가정한다.
            opponent = AIItemEvaluator.BuildFighter(context.oppMinAtk,
                PhotonPropertyHelper.GetPlayerProp<int>(opponent, PlayerPropKeys.MaxAtkPow),
                PhotonPropertyHelper.GetPlayerProp<int>(opponent, PlayerPropKeys.EnergyIncome), context.curOppVillageHp,
                context.curOppInvStr, PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.INV_CAPACITY(opponent))),
            //농장을 올리면 더 비싼 아이템도 쓸 수 있으므로 기력으로 미리 거르지 않는다.
            items = AIItemEvaluator.CollectPlanItems(int.MaxValue, context.curVillageHP, context.curInvStr, context.curInvCap),
            freeSlots = context.curInvCap - ItemInfoSerializer.GetItemCntInInv(inventory)
        };
    }

    private static VillageType ToVillageType(AIVillageBuilding building) => building switch
    {
        AIVillageBuilding.Mine => VillageType.Mine,
        AIVillageBuilding.Forge => VillageType.Forge,
        AIVillageBuilding.Shop => VillageType.Shop,
        AIVillageBuilding.Farm => VillageType.Farm,
        _ => VillageType.Barrier
    };
}

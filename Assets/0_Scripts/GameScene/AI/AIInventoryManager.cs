using UnityEngine;
using Cysharp.Threading.Tasks;
using System.Threading;
using UnityEngine.Rendering.Universal;
using System.Collections.Generic;

public class AIInventoryManager : AILogicModule
{
    [HideInInspector]
    public WorldInventory AIInv { get; set; }

    [Header("AI 아이템 사용 설정을 위한 점수표")]
    public AIItemScoreTableSO scoreTable;

    [Tooltip("아이템을 사용하기 위한 최소 점수 조건")]
    public float usageThreshold = 50f;

    [Tooltip("하루의 마지막 웨이브에 적용하는 최소 점수 조건. 남은 기력은 다음 날 사라지므로 낮게 둔다.")]
    public float endOfDayThreshold = 5f;

    public float useDelay = 1.2f;

    //전역 변수들
    string InvStr;
    int capacity;

    //희생 아이템 정보
    ItemSO SacrificeItem;
    int SacrificeUID;


    public async UniTask ProcessInventoryAsync(CancellationToken token, bool afterSecondSteal = false)
    {
        //NevMesh를 통해 이동 명령 보내기(비동기 처리)
        await brain.aINevMeshController.MoveToLocationAsync(LocationCommand.MY_INV, token);
#if UNITY_EDITOR
        await AIQAActionControl.CheckpointAsync(GetComponent<AIController>(),
            afterSecondSteal ? AIQAPhase.SecondInventoryReady : AIQAPhase.InventoryReady, token);
        if (AIQAActionControl.SkipNaturalInventory(brain.MyActorNum)) return;
#endif
        //이동 끝난 후
        Debug.Log($"[AI {brain.MyActorNum}] 인벤토리 아이템 사용 판단 시작");

        bool canUseMore = true;

        SacrificeItem = null;
        SacrificeUID = -1;
        //무한 루프 방지용 장치
        int safetyLoopCount = 0;
        int safetyLoopCountMax = playerSetting.inventoryCapacity;

        while (canUseMore && safetyLoopCount < safetyLoopCountMax)
        {
            safetyLoopCount++;

            await UniTask.Delay(System.TimeSpan.FromSeconds(useDelay), cancellationToken: token);

            //  1. 스냅샷 생성
            AIContext context = brain.GetCurAIStat(brain.MyActorNum);

            //  2. 기력 예산 편성
            int energyBudeget = CalcEnergyBudget(context);

            //  3. AI 인벤토리 가져오기
            InvStr = PhotonPropertyHelper.GetRoomProp<string>(ItemPropKeys.INV(brain.MyActorNum));
            capacity = PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.INV_CAPACITY(brain.MyActorNum));
            var InvSlots = ItemInfoSerializer.Decode(InvStr, capacity);

            ItemSO bestItemToUse = null;
            float threshold = AICombatMath.UsageThreshold(usageThreshold, endOfDayThreshold,
                !context.hasLaterTurnToday, WillCarryOverEnergy());
            float highestScore = threshold;
            //종반에는 다음 턴에 막타를 피할 기력을 남겨 둔다.
            int spendable = context.hasLaterTurnToday && AILastHitPlanner.IsEndgame(context.attack)
                ? context.curEnergy - context.attack.me.escapeCost : context.curEnergy;
#if UNITY_EDITOR
            var qaDecision = AIQADiagnostics.Begin(brain.MyActorNum, "인벤토리 사용", context, energyBudeget, threshold);
            int qaSelected = -1;
#endif

            //인벤토리를 돌아본다.
            foreach (var slot in InvSlots)
            {
                //Debug.Log($"{slot.itemID}");
                ItemSO item = ItemDB.Instance.Get(slot.itemID);
                if (item == null) continue;
#if UNITY_EDITOR
                var qaRow = qaDecision?.Add(item, slot.uniqueId);
                if (AIQAActionControl.ShouldReserveItem(item.itemId, slot.uniqueId))
                {
                    if (qaRow != null) qaRow.reason = "QA 사용 예약으로 보관 — 자연 판단 시험에서는 예약을 해제하세요";
                    continue;
                }
#endif


                //필터링 : 기력 부족으로 아예 사용 불가하면 패스
                if (item.itemCost > context.curEnergy)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = $"기력 부족: 비용 {item.itemCost} > 기력 {context.curEnergy}";
#endif
                    continue;
                }
                //필터링 : 위기 사항이 아닌데 이번 예산 기력을 넘어가면 pass, 기력 사용량이 0이면 통과
                if (item.itemCost > energyBudeget && item.itemCost > 0)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = $"예산 초과: 비용 {item.itemCost} > 예산 {energyBudeget}";
#endif
                    continue;
                }
                //필터링 : 제약 조건(턴 당 1회 등)에 걸리면 패스
                string usageBlock = ItemHandlingSystem.instance.GetItemUsageBlockReason(brain.MyActorNum, item.itemId);
                if (usageBlock != null)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = "사용 제한: " + usageBlock;
#endif
                    continue;
                }
                //필터링 : 기타 사용 불가 사유(중복 강화 잠금장치 등)에 걸리면 패스
                string authorityBlock = InventoryAuthority.Instance == null ? null :
                    InventoryAuthority.Instance.GetItemUseBlockReason(brain.MyActorNum, item, out _);
                if (authorityBlock != null)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = "사용 불가: " + authorityBlock;
#endif
                    continue;
                }


                //  4. 아이템 점수 계산(아이템 선택 로직과 동일한 알고리즘)
                // 예외 상황에 대한 처리 필요(희생 아이템인데 보유 아이템이 1개뿐인 경우 등)
                float utility = EvaluateUtilityCurves(item, context);
                float gimmick = EvaluateGimmicks(item, context);
                float dispel = EvaluateDispelItem(item, context);
                float score = utility + gimmick + dispel;
#if UNITY_EDITOR
                if (qaDecision != null) qaDecision.Score(qaRow, score, $"효용 {utility:F2} / 기믹 {gimmick:F2} / 정화 {dispel:F2}");
#endif

                //for check
                // if (item.itemId == "4003") score += 30000;
                //if (item.itemId == "4004") score += 30000;
                //if (item.itemId == "4005") score += 30000;

                Debug.Log($"이름 : {item.displayName_ID}, 점수 : {score}");

                //필터링 : 막타 회피용 기력을 침범하는 아이템. 막타와 관련된 아이템은 예외
                if (item.itemCost > 0 && item.itemCost > spendable && EvaluateLastHit(item, context) <= 0f)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = $"막타 회피용 기력 확보: 비용 {item.itemCost} > 여유 {spendable}";
#endif
                    continue;
                }
                //필터링 : 나중에 막타를 피하는 데 쓸 수 있는 도박 아이템은 기력이 남아도 헐값에 쓰지 않는다.
                if (score <= usageThreshold && AIItemEvaluator.FindStatus(item, "DMG_BLIND") != null)
                {
#if UNITY_EDITOR
                    if (qaRow != null) qaRow.reason = "막타 회피용으로 보관";
#endif
                    continue;
                }

                if (score > highestScore)
                {
                    highestScore = score;
                    bestItemToUse = item;
#if UNITY_EDITOR
                    if (qaDecision != null) qaSelected = qaDecision.candidates.Count - 1;
#endif
                }
            }

#if UNITY_EDITOR
            AIQADiagnostics.Publish(qaDecision, qaSelected);
#endif
            if (bestItemToUse != null)
            {
                Debug.Log($"[AI {brain.MyActorNum}] '{bestItemToUse.displayName_ID}' 사용! (점수 : {highestScore:F1}, 아이템 기력: {bestItemToUse.itemCost}");
                //구현 예정
                await ExecuteItemUsageAsync(bestItemToUse, token);
            }
            else
            {
                //만족하는 아이템이 없으면 그만 찾는다.
                Debug.Log($"[AI {brain.MyActorNum}] 더 이상 쓸만한 아이템이 없거나 기력을 아낍니다. 턴 종료. (가장 높은 점수 : {highestScore:F1})");
                canUseMore = false;
            }
        }
    }

    //남은 기력을 다음 날로 넘기는 아이템을 이미 사용했는지 판단. 보유만 한 경우는 그 아이템의 점수로 다른 후보와 비교된다.
    private bool WillCarryOverEnergy()
    {
        var buffs = ItemHandlingSystem.instance.GetStatusesByTags(brain.MyActorNum, TagMask.Positive);
        return buffs != null && buffs.Exists(status => status?.spec?.statusId == "REC_RESERVE");
    }

    //막타를 피하거나 상대에게 떠넘기는 데 도움이 되는 아이템의 점수. 관련이 없으면 0
    private float EvaluateLastHit(ItemSO item, AIContext ctx)
    {
        bool changesDamage = AIItemEvaluator.TryGetAttackMultiplier(item, out float multiplier);
        float treeHeal = AIItemEvaluator.GetTreeHeal(item);
        if (!changesDamage && treeHeal <= 0f) return 0f;

        AIAttackState after = StateAfterUse(item, ctx, multiplier, treeHeal);
        if (!changesDamage || multiplier < 1f)
        {
            float rescue = AICombatMath.ScoreRescue(ctx.attack, multiplier, treeHeal, scoreTable.rescueScore, scoreTable.rescuePartialScore);
            if (rescue > 0f)
            {
                //여러 방법으로 피할 수 있으면 이후가 유리한 쪽을 고른다.
                var outcome = AILastHitPlanner.Best(after);
                return outcome == AIPlanOutcome.Winning ? rescue + 50f : outcome == AIPlanOutcome.Losing ? rescue - 50f : rescue;
            }
        }

        //마을 체력을 소모한 뒤 오늘 밤을 버틸 수 없으면 사용하지 않는다.
        float cost = AIItemEvaluator.GetVillageCost(item);
        if (cost > 0f && ctx.curVillageHP - cost <= Mathf.Max(0f, ctx.curTreeToxicDmg - ctx.TotalDefence)) return 0f;

        return AILastHitPlanner.ScoreImprovement(ctx.attack, after, scoreTable.killCatchBonus, scoreTable.rescuePartialScore);
    }

    private static AIAttackState StateAfterUse(ItemSO item, AIContext ctx, float multiplier, float treeHeal)
    {
        AIAttackState after = ctx.attack;
        after.multiplier *= multiplier;
        after.treeHP += treeHeal;
        after.me = AIBrain.BuildNextFighter(ctx, ctx.curEnergy - item.itemCost, item.itemId);
        return after;
    }

    //현재 기력 기준 기력 에산 계산
    public int CalcEnergyBudget(AIContext ctx)
    {
        int remainTurns = Mathf.Max(1, roomSetting.maxWave - ctx.curWaveCnt);

        if (IsEmergency(ctx)) return ctx.curEnergy;

        return Mathf.CeilToInt((float)ctx.curEnergy / remainTurns);
    }

    //현재 위기상황 혹은 킬각 인지 판단
    private bool IsEmergency(AIContext ctx)
    {
        float villageHPRatio = ctx.curVillageHP / playerSetting.villageHP;
        float oppVillageHPRatio = ctx.curOppVillageHp / playerSetting.villageHP;
        float treeHPRatio = ctx.curTreeHP / roomSetting.treeHP;
        return (villageHPRatio <= scoreTable.EmgVillageHPRatio
            || treeHPRatio <= scoreTable.EmgTreeHpRatio
            || oppVillageHPRatio <= scoreTable.EmgVillageHPRatio);
    }

    //이번 턴에 아이템을 사용할 때의 효용 점수
    public float EvaluateUtilityCurves(ItemSO item, AIContext ctx)
    {
        if (AIItemEvaluator.IsUnimplemented(item)) return 0f;

        AIAttackState attack = ctx.attack;

        //공격 데미지 배수 아이템 : 이미 적용된 배수와 함께 판단해, 강화와 감소를 같이 사용하지 않는다.
        //감소/나무 회복 아이템은 막타와 관련이 있을 때만 사용하고, 그 전에는 보관한다.
        if (AIItemEvaluator.IsEscapeItem(item)) return EvaluateLastHit(item, ctx);
        if (AIItemEvaluator.TryGetAttackMultiplier(item, out float multiplier))
        {
            float lastHit = EvaluateLastHit(item, ctx);
            if (lastHit > 0f) return lastHit;
            if (AILastHitPlanner.IsWorse(attack, StateAfterUse(item, ctx, multiplier, 0f))) return 0f;

            //나무 체력이 줄었더라도 오늘 밤이 위험하면 방어력을 얻기 위해 사용한다.
            float need = Mathf.Max(Mathf.Pow(ctx.curTreeHP / roomSetting.treeHP, 2f),
                AICombatMath.VillageThreat(attack.incomingDamage, attack.defence, ctx.curVillageHP));
            return AICombatMath.ScoreBoost(attack, multiplier, scoreTable.dmgTreeMaxScore * need);
        }

        StatusSpec status = AIItemEvaluator.FindStatus(item, "GIM_TAUNT");
        if (status != null)
            return AICombatMath.ScoreFinisher(attack, ctx.oppMinAtk, status.multiplier, 0f, scoreTable.killCatchBonus);

        status = AIItemEvaluator.FindStatus(item, "DMG_TERMITE");
        if (status != null)
        {
            //마지막 웨이브에서는 상대 턴이 오기 전에 사라질 수 있다.
            if (ctx.curWaveCnt >= ctx.maxWaveCnt - 1) return 0f;
            return AICombatMath.ScoreFinisher(attack, ctx.oppMinAtk, 1f, (status.randMin + status.randMax) * 0.5f,
                scoreTable.killCatchBonus * 0.5f);
        }

        //기력 이월 : 하루의 마지막 턴에, 다른 아이템을 쓰고 남은 기력이 있을 때만 사용
        if (AIItemEvaluator.FindStatus(item, "REC_RESERVE") != null)
        {
            if (ctx.curWaveCnt < ctx.maxWaveCnt - 1) return 0f;
            int gain = AICombatMath.CarryOverGain(ctx.curEnergy - item.itemCost, ctx.curEnergyIncome, ctx.curMaxEnergy);
            return gain >= 2 ? usageThreshold + gain : 0f;
        }

        //은빛 가호 : 데미지를 줄인 턴에는 전환할 데미지가 적다.
        if (AIItemEvaluator.FindStatus(item, "DEF_SILVER") != null && attack.multiplier < 1f) return 0f;

        //희생 아이템
        if (item.itemId == "2002") return CalcSacrificeItemScore(ctx);

        return HoldValue(item, ctx);
    }

    public float HoldValue(ItemSO item, AIContext ctx)
    {
        return AIItemEvaluator.HoldValue(item, ctx, scoreTable, playerSetting, roomSetting);
    }

    public float EvaluateGimmicks(ItemSO item, AIContext ctx)
    {
        float gimmickScore = 0f;
        float villageHPRatio = ctx.curVillageHP / playerSetting.villageHP;
        float oppVillageHPRatio = ctx.curOppVillageHp / playerSetting.villageHP;
        float treeHPRatio = ctx.curTreeHP / roomSetting.treeHP;

        if (item.type != ItemType.Gimmick) return gimmickScore;
        //EvaluateUtilityCurves()에서 평가하는 아이템
        if (AIItemEvaluator.FindStatus(item, "DMG_TERMITE") != null) return gimmickScore;

        if (HasTag(item, TagMask.Positive) && ItemHandlingSystem.instance.HasDebuff(brain.MyActorNum))
        {
            gimmickScore += scoreTable.purifyBonus;
        }
        else if (HasTag(item, TagMask.Curse) || HasTag(item, TagMask.Negative))
        {
            if (item.target == ItemTarget.OpponentVillage)
            {
                float deficit = 1.0f - oppVillageHPRatio;
                gimmickScore += scoreTable.killCatchBonus * deficit;
            }
            else if (item.target == ItemTarget.OpponentTree)
            {
                float deficit = 1.0f - treeHPRatio;
                gimmickScore += scoreTable.killCatchBonus * Mathf.Pow(deficit, 2f);
            }
        }
        //TODO : 기력 도박 아이템 점수 부여 로직 구성
        //else if(item.itemId == "4006")
        else
        {
            //각 값이 50% 이상인 경우 유효한 점수 부여
            //50% 이하이면 점수 부여 안함
            float villageComfort = Mathf.Clamp01((villageHPRatio - 0.5f) * 2f);
            float treeComfort = Mathf.Clamp01((treeHPRatio - 0.5f) * 2f);

            float totalComfort = villageComfort * treeComfort;

            float totalScore = scoreTable.gimmicBonus * totalComfort;

            StatusSpec blind = AIItemEvaluator.FindStatus(item, "DMG_BLIND");
            if (blind != null)
                totalScore = AICombatMath.ScoreBlind(ctx.attack, blind.randMin, blind.randMax, totalScore, scoreTable.blindGambleScore);

            gimmickScore += totalScore;
        }

        return gimmickScore;
    }

    private float CalcSacrificeItemScore(AIContext context)
    {
        var InvSlots = ItemInfoSerializer.Decode(InvStr, capacity);
        int ItemsCnt = brain.GetPlayerItemCnt(brain.MyActorNum);
        if (ItemsCnt <= 1) return -999999f;

        ItemSO bestSacrifice = null;
        float lowerUtility = 9999f;

        //희생 아이템이 인벤토리에 2개 이상 존재하는 경우, 첫 번째 희생 아이템만 처리하도록 설정
        bool firstSacrficeItem = false;

        foreach (var slot in InvSlots)
        {
            ItemSO item = ItemDB.Instance.Get(slot.itemID);
            if (item == null) continue;

            if (slot.itemID == "2002" && !firstSacrficeItem)
            {
                firstSacrficeItem = true;
                continue;
            }
#if UNITY_EDITOR
            if (AIQAActionControl.ShouldReserveItem(item.itemId, slot.uniqueId)) continue;
#endif
            float utility = HoldValue(item, context);

            if (utility < lowerUtility)
            {
                lowerUtility = utility;
                bestSacrifice = item;

                //선택된 희생할 아이템 저장
                SacrificeItem = bestSacrifice;
                SacrificeUID = slot.uniqueId;
            }
        }

        if (bestSacrifice != null)
        {
            float reductionRate = GetSacrificeReductionRate(bestSacrifice.itemClass);
            float preventedDamage = context.curTreeToxicDmg * reductionRate;

            //점수 환산(ex 300 데미지 막아주면 30점 획득)
            float benefitScore = preventedDamage / 10f;

            float villageHPRatio = context.curVillageHP / playerSetting.villageHP;
            //체력이 40% 이하라면 점수 2배
            if (villageHPRatio < 0.4f)
            {
                benefitScore *= 2f;
            }

            benefitScore = benefitScore - (lowerUtility * 0.5f);

            return benefitScore;
        }
        return 0f;
    }

    private float GetSacrificeReductionRate(ItemClass itemClass)
    {
        return itemClass switch
        {
            ItemClass.Common => roomSetting.common_reduction_rate,
            ItemClass.Hero => roomSetting.hero_reduction_rate,
            ItemClass.Rare => roomSetting.rare_reduction_rate,
            ItemClass.Legendary => roomSetting.legendary_reduction_rate,
            _ => 0.0f
        };
    }

    private float EvaluateDispelItem(ItemSO item, AIContext ctx)
    {
        if (!IsDispelItem(item)) return 0f;

        TagMask targetTags = GetDispelTargetTags(item);

        if (targetTags == TagMask.None) return 0f;

        List<StatusInstance> removableStatuses = ItemHandlingSystem.instance.GetStatusesByTags(brain.MyActorNum, targetTags);

        if (removableStatuses == null || removableStatuses.Count == 0)
        {
            Debug.LogError("removableStatus is none!!!!!!");
            return -9999f;
        }

        float score = 0f;

        foreach (StatusInstance status in removableStatuses)
        {
            score += GetDebuffSeverityScore(status);
        }

        float villageHPRatio = ctx.curVillageHP / playerSetting.villageHP;
        float treeHPRatio = ctx.curTreeHP / roomSetting.treeHP;

        if (villageHPRatio <= 0.35f) score *= 1.8f;
        else if (villageHPRatio <= 0.5f) score *= 1.4f;

        if (treeHPRatio <= 0.3f) score *= 1.25f;

        score -= item.itemCost * 5f;

        return score;
    }

    private float GetDebuffSeverityScore(StatusInstance status)
    {
        if (status == null || status.spec == null) return 0f;

        float score = 0f;
        TagMask tags = status.spec.tags;

        if ((tags & TagMask.Negative) != 0) score += 25f;

        switch (status.spec.durationType)
        {
            case DurationType.ThisTurn:
                // 이번 턴에 바로 터지는 효과이므로 최우선 정화 대상
                score *= 2.0f;
                break;

            case DurationType.NextTurn:
                // 다음 턴에 터지는 효과이므로 높은 우선순위
                score *= 1.7f;
                break;

            case DurationType.Turns:
                {
                    // remainingTurns가 발동까지 남은 시간이라면 작을수록 위험
                    int remain = Mathf.Clamp(status.remainingTurns, 0, 5);
                    score *= 1f + (5 - remain) * 0.2f;
                    break;
                }

            case DurationType.UntilWaveEnd:
                // 웨이브 종료 시 터지는 효과.
                // 남은 웨이브 시간이 정확히 없다면 중간 이상 우선순위로 처리
                score *= 1.4f;
                break;
        }

        return score;
    }

    private bool HasTag(ItemSO item, TagMask targetTag)
    {
        foreach (var effect in item.effects)
        {
            if (effect.effectType == ItemEffect.AddStatus && effect.statusSpce != null)
            {
                if (effect.statusSpce.tags.HasFlag(targetTag)) return true;
            }
        }
        return false;
    }

    private async UniTask ExecuteItemUsageAsync(ItemSO item, CancellationToken token)
    {
        //희생 아이템인 경우
        if (item.itemId == "2002")
        {
            if (brain.GetPlayerItemCnt(brain.MyActorNum) <= 1) return;
            if (SacrificeItem == null || SacrificeUID == -1)
            {
                Debug.LogError("Sacrifice Item Info Error");
                return;
            }
            //ai 인벤토리에서의 아이템 소모 및 효과 적용
            AIInv.InteractSlotByAI(gameObject.GetComponent<AIController>(), item);
            await UniTask.Delay(1000, cancellationToken: token);
            //희생할 아이템 삭제
            ItemHandlingSystem.instance.ProcessSacrificeItem(brain.MyActorNum, SacrificeUID);
        }
        else
        {
            //ai 인벤토리에서의 아이템 소모 및 효과 적용
            AIInv.InteractSlotByAI(gameObject.GetComponent<AIController>(), item);
        }
        await UniTask.Delay(1000, cancellationToken: token);
    }

#if UNITY_EDITOR
    public static int FindOwnedQAItemIndex((int uniqueId, string itemID)[] slots, string itemId, int uid)
    {
        if (slots == null || string.IsNullOrEmpty(itemId)) return -1;
        return System.Array.FindIndex(slots, s => s.uniqueId > 0 && s.itemID == itemId && (uid <= 0 || s.uniqueId == uid));
    }

    // Only decision scoring/budget are bypassed. The ordinary slot -> authority path still validates use.
    public async UniTask<AIQAUseResult> TryUseForQAAsync(string itemId, int uid, int sacrificeUid, CancellationToken token)
    {
        int actor = brain.MyActorNum;
        int turn = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
        if (!AIQAActionControl.IsCurrent(actor, turn)) return AIQAUseResult.Rejected("현재 AI 낮 턴이 아님");
        if (ItemDB.Instance == null || InventoryAuthority.Instance == null || AIInv == null)
            return AIQAUseResult.Rejected("인벤토리 또는 권한 시스템 준비 안 됨");
        ItemSO item = ItemDB.Instance.Get(itemId);
        if (item == null) return AIQAUseResult.Rejected("등록되지 않은 아이템");
        string block = InventoryAuthority.Instance.GetItemUseBlockReason(actor, item, out int missing);
        if (block != null) return AIQAUseResult.Rejected($"{block} (부족 기력 {missing})");

        int cap = PhotonPropertyHelper.GetRoomProp<int>(ItemPropKeys.INV_CAPACITY(actor));
        string inv = PhotonPropertyHelper.GetRoomProp<string>(ItemPropKeys.INV(actor));
        var slots = ItemInfoSerializer.Decode(inv, cap);
        int index = FindOwnedQAItemIndex(slots, itemId, uid);
        if (index < 0) return AIQAUseResult.Rejected("AI가 해당 아이템/UID를 보유하지 않음 (자동 지급하지 않음)");
        int usedUid = slots[index].uniqueId;

        if (itemId == "2002")
        {
            if (sacrificeUid > 0 && !System.Array.Exists(slots, s => s.uniqueId == sacrificeUid && s.uniqueId != usedUid && !string.IsNullOrEmpty(s.itemID)))
                return AIQAUseResult.Rejected("제물 UID가 없거나 사용 본체와 같음");
            if (sacrificeUid <= 0)
            {
                float lowest = float.PositiveInfinity;
                var context = brain.GetCurAIStat(actor);
                foreach (var slot in slots)
                {
                    if (slot.uniqueId <= 0 || slot.uniqueId == usedUid) continue;
                    if (AIQAActionControl.ShouldReserveItem(slot.itemID, slot.uniqueId)) continue;
                    ItemSO candidate = ItemDB.Instance.Get(slot.itemID);
                    if (candidate == null) continue;
                    float score = HoldValue(candidate, context);
                    if (score < lowest) { lowest = score; sacrificeUid = slot.uniqueId; }
                }
            }
            if (sacrificeUid <= 0) return AIQAUseResult.Rejected("유효한 제물 없음");
        }

        bool applied = false;
        System.Action<int, int, string> onApplied = (a, u, id) =>
        {
            if (a == actor && u == usedUid && id == itemId) applied = true;
        };
        AIQAActionControl.ItemApplied += onApplied;
        try
        {
            token.ThrowIfCancellationRequested();
            if (!AIInv.TryInteractSlotForQA(GetComponent<AIController>(), index, item))
                return AIQAUseResult.Rejected("월드 슬롯과 실제 인벤토리가 일치하지 않음");
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!applied && Time.realtimeSinceStartup < deadline)
            {
                token.ThrowIfCancellationRequested();
                if (!AIQAActionControl.IsCurrent(actor, turn))
                    return new AIQAUseResult { uniqueId = usedUid, message = "요청 후 턴/경기 변경 — 완료 확인 불가, 자동 재시도 안 함" };
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            if (!applied) return new AIQAUseResult { uniqueId = usedUid, message = "요청 후 5초 내 권한 처리 완료 확인 불가 — 자동 재시도 안 함" };
            token.ThrowIfCancellationRequested();
            if (!AIQAActionControl.IsCurrent(actor, turn))
                return new AIQAUseResult { uniqueId = usedUid, message = "사용 처리 후 턴/경기 변경 — 후속 처리 중단" };
            if (itemId == "2002") ItemHandlingSystem.instance.ProcessSacrificeItem(actor, sacrificeUid);

            // Confirm authoritative removal as well as the effect callback; do not report a request as success.
            deadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                token.ThrowIfCancellationRequested();
                if (!AIQAActionControl.IsCurrent(actor, turn)) break;
                var latest = ItemInfoSerializer.Decode(PhotonPropertyHelper.GetRoomProp<string>(ItemPropKeys.INV(actor)), cap);
                bool usedRemoved = !System.Array.Exists(latest, s => s.uniqueId == usedUid);
                bool sacrificeRemoved = itemId != "2002" || !System.Array.Exists(latest, s => s.uniqueId == sacrificeUid);
                if (usedRemoved && sacrificeRemoved)
                    return new AIQAUseResult { confirmed = true, uniqueId = usedUid,
                        message = $"사용 확인 / UID {usedUid}" + (itemId == "2002" ? $" / 제물 UID {sacrificeUid}" : "") };
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
            return new AIQAUseResult { uniqueId = usedUid, message = "효과 처리 알림 수신, UID 소모 완료 확인 불가 — 자동 재시도 안 함" };
        }
        finally { AIQAActionControl.ItemApplied -= onApplied; }
    }
#endif

    private bool IsDispelItem(ItemSO item)
    {
        if (item == null || item.effects == null) return false;

        foreach (var effect in item.effects)
        {
            if (effect.effectType == ItemEffect.DispelStatusByTag) return true;
        }

        return false;
    }

    private TagMask GetDispelTargetTags(ItemSO item)
    {
        return TagMask.Negative;
    }
}

using UnityEngine;
using Photon.Pun;
using Photon.Realtime;

[System.Serializable]
public struct AIContext
{
    public int curEnergy;
    public int curMaxEnergy;

    public float curTreeHP;
    public float curTreeToxicDmg;
    public float curVillageHP;
    public float curOppVillageHp;
    public float curVillageBarrier;
    //마을 방벽 건물로 얻은 기본 방어력
    public float curBarrierArmor;

    public int curInvCap;
    public string curInvStr;
    public string curOppInvStr;

    public int maxWaveCnt;
    public int curWaveCnt;

    public int LockpickCnt;
    public int MyLockCnt;
    public int OppLockCnt;

    public int curEnergyIncome;
    public int oppMinAtk;
    //오늘 내 차례가 다시 오는지 여부
    public bool hasLaterTurnToday;
    public AIAttackState attack;

    //밤 피해를 막는 총 방어력
    public float TotalDefence => curVillageBarrier + curBarrierArmor;
}

//각 AI 모듈이 상속받을 기본 클래스
public abstract class AILogicModule : MonoBehaviour
{
    protected AIBrain brain;

    //날씨 테마에 따라 교체되는 현재 경기의 설정값
    protected PlayerSetting playerSetting => GameManager.Instance.playerDefaultSetting;
    protected RoomSetting roomSetting => GameManager.Instance.roomDefaultSetting;

    public virtual void Initialize(AIBrain brain)
    {
        this.brain = brain;
    }
}

//AI 중심 컨트롤러
public class AIBrain : MonoBehaviourPunCallbacks
{
    //AI 고유 번호
    public int MyActorNum { get; set; }

    //아이템 선택 모듈
    public AIItemSelector ItemSelector { get; private set; }
    //아이템 사용 모듈
    public AIInventoryManager InventoryManager { get; private set; }
    //마을 업그레이드 모듈
    public AIVillageUpgrader VillageUpgrader { get; private set; }
    //나무 타격 데미지 결정 모듈
    public AITreeAttacker TreeAttacker { get; private set; }

    public AINevMeshController aINevMeshController { get; private set; }

    public AIItemActionManager ItemActionManager { get; private set; }

    public AIBranchCollector BranchCollector { get; private set; }

    private int prevEnergy;
    private int prevMaxEnergy;

    //각 모듈 찾아서 연결 후 초기화
    public void InitializeBrain(int actorNum)
    {
        MyActorNum = actorNum;

        prevEnergy = PhotonPropertyHelper.GetPlayerProp<int>(MyActorNum, PlayerPropKeys.Energy);
        prevMaxEnergy = PhotonPropertyHelper.GetPlayerProp<int>(MyActorNum, PlayerPropKeys.MaxEnergy);

        ItemSelector = GetComponent<AIItemSelector>();
        ItemSelector?.Initialize(this);

        InventoryManager = GetComponent<AIInventoryManager>();
        InventoryManager?.Initialize(this);

        VillageUpgrader = GetComponent<AIVillageUpgrader>();
        VillageUpgrader?.Initialize(this);

        TreeAttacker = GetComponent<AITreeAttacker>();
        TreeAttacker?.Initialize(this);

        aINevMeshController = GetComponent<AINevMeshController>();
        aINevMeshController?.Initialize(this);

        ItemActionManager = GetComponent<AIItemActionManager>();
        ItemActionManager?.Initialize(this);

        BranchCollector = GetComponent<AIBranchCollector>();
        BranchCollector?.Initialize(this);
    }

    //ActNum의 인벤토리 내 아이템 개수 반환
    public int GetPlayerItemCnt(int ActNum)
    {
        int ItemsCnt = -1;

        if (PlayerManager.Instance.PlayersInv.TryGetValue((ActNum), out WorldInventory MyInv))
        {
            ItemsCnt = MyInv.GetItemCnt();
        }
        else
        {
            Debug.LogError($"Failed to count {ActNum}'s Inv Item Count");
            return -1;
        }
        return ItemsCnt;
    }

    public AIContext GetCurAIStat(int aiNum)
    {
        var props = PhotonNetwork.CurrentRoom.CustomProperties;

        AIContext context = new AIContext();

        context.curTreeHP = GetValue<float>(props, RoomPropKeys.TreeHP);
        context.curInvCap = GetValue<int>(props, ItemPropKeys.INV_CAPACITY(aiNum));
        context.curInvStr = GetValue<string>(props, ItemPropKeys.INV(aiNum));
        context.curOppInvStr = GetValue<string>(props, ItemPropKeys.INV(PhotonNetwork.LocalPlayer.ActorNumber));
        context.maxWaveCnt = GetValue<int>(props, RoomPropKeys.MaxWaveCnt);
        context.curWaveCnt = GetValue<int>(props, RoomPropKeys.CurrentWave);
        context.LockpickCnt = GetValue<int>(props, ItemPropKeys.LOCKPICK(aiNum));
        context.MyLockCnt = GetValue<int>(props, ItemPropKeys.LOCKCNT(aiNum));

        string attachedKey = $"_{aiNum}";
        context.curVillageHP = GetValue<float>(props, PlayerPropKeys.VillageHP + attachedKey);
        context.curVillageBarrier = GetValue<float>(props, PlayerPropKeys.VillageBarrier + attachedKey);
        context.curBarrierArmor = GetValue<float>(props, PlayerPropKeys.BarrierArmor + attachedKey);
        //날짜별 증가량과 희생 아이템 등의 피해 감소를 반영한, 오늘 밤 실제로 들어올 데미지
        context.curTreeToxicDmg = TreeStatus.Instance.getTreeAtkPow()
            * GetValue<float>(props, PlayerPropKeys.TreeAtkMulti + attachedKey);
        context.curEnergy = GetValue<int>(props, PlayerPropKeys.Energy + attachedKey);
        context.curMaxEnergy = GetValue<int>(props, PlayerPropKeys.MaxEnergy + attachedKey);
        context.curEnergyIncome = GetValue<int>(props, PlayerPropKeys.EnergyIncome + attachedKey);

        int OppActNum = PhotonNetwork.LocalPlayer.ActorNumber;
        context.curOppVillageHp = PhotonPropertyHelper.GetPlayerProp<float>(OppActNum, PlayerPropKeys.VillageHP);
        context.OppLockCnt = GetValue<int>(props, ItemPropKeys.LOCKCNT(OppActNum));
        context.oppMinAtk = PhotonPropertyHelper.GetPlayerProp<int>(OppActNum, PlayerPropKeys.MinAtkPow);

        var (multiplier, overrideDamage, conversionRate) = PreviewAttack(aiNum);
        context.attack = new AIAttackState
        {
            treeHP = context.curTreeHP,
            minAtk = GetValue<int>(props, PlayerPropKeys.MinAtkPow + attachedKey),
            maxAtk = GetValue<int>(props, PlayerPropKeys.MaxAtkPow + attachedKey),
            multiplier = multiplier,
            overrideDamage = Mathf.RoundToInt(overrideDamage),
            conversionRate = conversionRate,
            incomingDamage = context.curTreeToxicDmg,
            defence = context.TotalDefence,
            remainingAttacks = Mathf.Max(1, context.maxWaveCnt - context.curWaveCnt)
        };
        context.hasLaterTurnToday = context.curWaveCnt < context.maxWaveCnt - 1;
        context.attack.me = BuildNextFighter(context, context.curEnergy);

        //상대의 다음 턴이 내일이면 기력은 일일 수급량으로 바뀐다.
        int[] turnOrder = GetValue<int[]>(props, RoomPropKeys.TurnOrder);
        bool opponentActsToday = context.hasLaterTurnToday || (turnOrder != null && turnOrder.Length > 0 && turnOrder[0] == aiNum);
        context.attack.opponent = AIItemEvaluator.BuildFighter(context.oppMinAtk,
            PhotonPropertyHelper.GetPlayerProp<int>(OppActNum, PlayerPropKeys.MaxAtkPow),
            PhotonPropertyHelper.GetPlayerProp<int>(OppActNum, opponentActsToday ? PlayerPropKeys.Energy : PlayerPropKeys.EnergyIncome),
            context.curOppVillageHp, context.curOppInvStr, GetValue<int>(props, ItemPropKeys.INV_CAPACITY(OppActNum)));
        return context;
    }

    //이번 턴이 끝난 뒤, 내 다음 턴의 공격 능력. excludeItemId는 이번에 사용할 아이템
    public static AIFighter BuildNextFighter(in AIContext context, int energyAfterUse, string excludeItemId = null)
    {
        return AIItemEvaluator.BuildFighter(context.attack.minAtk, context.attack.maxAtk,
            context.hasLaterTurnToday ? energyAfterUse : context.curEnergyIncome,
            context.curVillageHP, context.curInvStr, context.curInvCap, excludeItemId);
    }

    //현재 적용된 상태들을 소모하지 않고 이번 공격의 배수/덮어쓰기/전환율을 조회한다.
    private (float multiplier, float overrideDamage, float conversionRate) PreviewAttack(int aiNum)
    {
        var ctx = new EffectContext(ItemHandlingSystem.instance._rng, null);
        var dmg = new DamagePacket
        {
            attackerNum = aiNum,
            isBasicAttack = true,
            baseDamage = 1
        };
        return ItemHandlingSystem.instance._damageResolver.ResolveRatio(dmg, ctx);
    }

    public override void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable Changed)
    {
        string attachedKey = $"_{MyActorNum}";
#if UNITY_EDITOR
        if (Changed.ContainsKey(PlayerPropKeys.TreeAtkMulti + attachedKey) ||
            Changed.ContainsKey(PlayerPropKeys.VillageBarrier + attachedKey) ||
            Changed.ContainsKey(PlayerPropKeys.BarrierArmor + attachedKey) ||
            Changed.ContainsKey(PlayerPropKeys.BarrierConversionRate + attachedKey))
            AIQADiagnostics.RecordCombat(MyActorNum, "전투 수치 반영", "AI 룸 프로퍼티 변경 반영 시점");
#endif

        bool hasEnergy = Changed.TryGetValue(PlayerPropKeys.Energy + attachedKey, out var eng);
        bool hasMaxEnergy = Changed.TryGetValue(PlayerPropKeys.MaxEnergy + attachedKey, out var Meng);

        if (hasEnergy || hasMaxEnergy)
        {
            int currentEnergy = hasEnergy ? PhotonPropertyHelper.GetHashtableValue<int>(Changed, PlayerPropKeys.Energy + attachedKey) : PhotonPropertyHelper.GetPlayerProp<int>(MyActorNum, PlayerPropKeys.Energy);
            int currentMaxEnergy = hasMaxEnergy ? PhotonPropertyHelper.GetHashtableValue<int>(Changed, PlayerPropKeys.MaxEnergy + attachedKey) : PhotonPropertyHelper.GetPlayerProp<int>(MyActorNum, PlayerPropKeys.MaxEnergy);

            int energyDiff = currentEnergy - prevEnergy;

            if (energyDiff > 0) AI_SetEnergyVFX(MyActorNum);

            prevEnergy = currentEnergy;
            prevMaxEnergy = currentMaxEnergy;
        }

        bool hasBarrier = Changed.TryGetValue(PlayerPropKeys.VillageBarrier + attachedKey, out var bar);
        bool hasArmor = Changed.TryGetValue(PlayerPropKeys.BarrierArmor + attachedKey, out var amo);

        if (hasBarrier || hasArmor)
        {
            float currentBarrier = hasBarrier ? PhotonPropertyHelper.GetHashtableValue<float>(Changed, PlayerPropKeys.VillageBarrier + attachedKey) : PhotonPropertyHelper.GetPlayerProp<float>(MyActorNum, PlayerPropKeys.VillageBarrier);
            float currentArmor = hasArmor ? PhotonPropertyHelper.GetHashtableValue<float>(Changed, PlayerPropKeys.BarrierArmor + attachedKey) : PhotonPropertyHelper.GetPlayerProp<float>(MyActorNum, PlayerPropKeys.BarrierArmor);

            AI_SetVillageShieldVFX(MyActorNum, currentArmor + currentBarrier);
        }


        if (Changed.TryGetValue(PlayerPropKeys.TotalDamage + attachedKey, out var dmg))
        {

        }

        if (Changed.TryGetValue(PlayerPropKeys.VillageHP + attachedKey, out var hp))
        {

        }

        if (Changed.TryGetValue(PlayerPropKeys.TreeAtkMulti + attachedKey, out var mult))
        {

        }
    }

    public void AI_SetVillageShieldVFX(int actorNum, float barrier)
    {
        PlayerStatus.Instance.RPC_SetVillageShieldVFX(actorNum, barrier);
    }

    public void AI_SetEnergyVFX(int aiNum)
    {
        if (!PlayerObjectRegistry.TryGet(aiNum, out AIController ac))
        {
            Debug.LogWarning($"[ItemVFXController] AIController not found. ActorNumber={aiNum}");
            return;
        }

        GameVFXManager.Instance.Play("EnergyUp", ac.EffectPoints.Foot);
    }

    private T GetValue<T>(ExitGames.Client.Photon.Hashtable prop, string key)
    {
        return PhotonPropertyHelper.GetHashtableValue<T>(prop, key);
    }
}

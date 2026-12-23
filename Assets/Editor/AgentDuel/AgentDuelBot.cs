using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Village;

//에이전트 대신 플레이어를 맡는 내장 봇. 외부 응답을 기다리지 않으므로 여러 경기를 빠르게 돌릴 수 있다.
//종반은 게임 AI와 같은 수읽기를 사용하고, 그 외에는 단순한 우선순위로 행동한다.
public static partial class AgentDuel
{
    private static readonly string[] offerPriority =
        { "2002", "1003", "3000", "2001", "1002", "4004", "1000", "2000", "1001", "4007", "1004", "4005", "1006", "4003" };
    private static readonly string[] defensiveItems = { "2002", "2001", "2000", "2003" };
    private static readonly VillageType[] upgradePriority =
        { VillageType.Mine, VillageType.Barrier, VillageType.Forge, VillageType.Farm };

    private static int pendingUid;
    private static double nextBotAction;
    private static double pendingSince;

    //0이면 자동 진행 중이 아님
    private static int AutoMatches
    {
        get => SessionState.GetInt(Prefix + "AutoMatches", 0);
        set => SessionState.SetInt(Prefix + "AutoMatches", value);
    }
    private static int UntilTree
    {
        get => SessionState.GetInt(Prefix + "UntilTree", 0);
        set => SessionState.SetInt(Prefix + "UntilTree", value);
    }
    //다음 자동 경기로 이어지는 중
    private static bool Continuing
    {
        get => SessionState.GetBool(Prefix + "Continuing", false);
        set => SessionState.SetBool(Prefix + "Continuing", value);
    }
    private static string Results
    {
        get => SessionState.GetString(Prefix + "Results", "");
        set => SessionState.SetString(Prefix + "Results", value);
    }

    public static bool AutoRunning => AutoMatches > 0;
    public static void ResetAuto()
    {
        AutoMatches = 0;
        Results = "";
    }

    public static void StartAuto(int matches, int untilTree, float speed)
    {
        if (matches < 1) throw new ArgumentException("matches는 1 이상이어야 합니다.");
        if (!Active)
        {
            Results = "";
            Start(speed);
        }
        AutoMatches = matches;
        UntilTree = untilTree;
    }

    private static void DriveAuto(Phase phase)
    {
        if (!AutoRunning) return;
        if (phase == Phase.Over)
        {
            Results += $"패자 {Name(Room<int>(RoomPropKeys.MatchLoserActor))} | {Room<string>(RoomPropKeys.MatchResultReason)}"
                + $" | Day {Room<int>(RoomPropKeys.CurrentDay)} | {Time.realtimeSinceStartup:F0}초 | {System.IO.Path.GetFileName(LogPath)}\n";
            AutoMatches--;
            Continuing = AutoRunning;
            //마지막 경기는 결과 화면에 남겨 에이전트가 확인할 수 있게 한다.
            if (Continuing) EditorApplication.isPlaying = false;
            return;
        }
        if (EditorApplication.timeSinceStartup < nextBotAction) return;
        if (phase == Phase.MyTurn)
        {
            if (UntilTree > 0 && Room<float>(RoomPropKeys.TreeHP) <= UntilTree) AutoMatches = 0;
            else PlayTurn();
        }
        else if (phase == Phase.Village) PlayVillage();
        nextBotAction = EditorApplication.timeSinceStartup + 0.05d;
    }

    //Play Mode가 끝난 뒤 다음 경기를 시작한다.
    private static bool ContinueAuto()
    {
        if (!Continuing) return false;
        if (!AutoRunning)
        {
            Continuing = false;
            return false;
        }
        EditorApplication.delayCall += StartNextMatch;
        return true;
    }

    private static void StartNextMatch()
    {
        try
        {
            //첫 경기를 시작할 때 저장하지 않은 씬이 없음을 확인했으므로, 지금의 변경은 Play Mode를 오가며 생긴 것이다.
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (UnityEngine.SceneManagement.SceneManager.sceneCount == 1 && scene.isDirty && !string.IsNullOrEmpty(scene.path))
                UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scene.path);
            Start(Speed);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Results += "다음 경기를 시작하지 못함: " + e.Message + "\n";
            AutoMatches = 0;
            Continuing = false;
            RestoreEditorSettings();
        }
    }

    private static void PlayTurn()
    {
        if (AwaitingSacrifice)
        {
            if (SacrificeOpen) Sacrifice(CheapestSlot());
            return;
        }
        //사용한 아이템이 인벤토리에서 사라질 때까지 기다린다.
        if (pendingUid > 0 && HasUid(pendingUid) && EditorApplication.timeSinceStartup - pendingSince < 3d) return;
        pendingUid = 0;

        string[] offer = Offer();
        if (offer.Length > 0)
        {
            PickOffer(offer.OrderBy(id => (Array.IndexOf(offerPriority, id) + 100) % 100).First());
            return;
        }

        AIAttackState state = BotState();
        int slot = ChooseItem(state);
        if (slot >= 0)
        {
            pendingSince = EditorApplication.timeSinceStartup;
            pendingUid = UseItem(slot);
            return;
        }
        int damage = AICombatMath.ChooseBaseDamage(state, 0f);
        Attack(100f * (damage - state.minAtk) / Mathf.Max(1, state.maxAtk - state.minAtk), 5f);
    }

    private static void PlayVillage()
    {
        var stat = VillageSystem.VillageStat;
        foreach (var type in upgradePriority)
        {
            int cost = stat.GetLevelUpgradedCost(type, stat.GetVillageLevel(type));
            if (cost <= 0 || cost > VillageSystem.VillageLogic.GetMyGold()) continue;
            Upgrade(type);
            return;
        }
        LeaveVillage();
    }

    private static AIAttackState BotState(string usedItemId = null, float multiplier = 1f, float treeHeal = 0f)
    {
        var combat = AIQACombatSnapshot.Capture(Me);
        int wave = Room<int>(RoomPropKeys.CurrentWave), waves = Room<int>(RoomPropKeys.MaxWaveCnt);
        bool later = wave < waves - 1;
        bool opponentToday = later || Room<int[]>(RoomPropKeys.TurnOrder)[0] == Me;
        int cost = usedItemId == null ? 0 : ItemDB.Instance.Get(usedItemId).itemCost;
        return new AIAttackState
        {
            treeHP = Room<float>(RoomPropKeys.TreeHP) + treeHeal,
            minAtk = Prop<int>(Me, PlayerPropKeys.MinAtkPow),
            maxAtk = Prop<int>(Me, PlayerPropKeys.MaxAtkPow),
            multiplier = combat.damageMultiplier * multiplier,
            overrideDamage = combat.hasRandomOverride ? combat.overrideMax : -1,
            conversionRate = combat.effectiveConversionRate,
            incomingDamage = TreeStatus.Instance.getTreeAtkPow() * Prop<float>(Me, PlayerPropKeys.TreeAtkMulti),
            defence = combat.barrier + combat.armor,
            remainingAttacks = Mathf.Max(1, waves - wave),
            me = BotFighter(Me, later ? Prop<int>(Me, PlayerPropKeys.Energy) - cost : Prop<int>(Me, PlayerPropKeys.EnergyIncome), usedItemId),
            opponent = BotFighter(Opponent, Prop<int>(Opponent, opponentToday ? PlayerPropKeys.Energy : PlayerPropKeys.EnergyIncome))
        };
    }

    private static AIFighter BotFighter(int actor, int energy, string usedItemId = null) => AIItemEvaluator.BuildFighter(
        Prop<int>(actor, PlayerPropKeys.MinAtkPow), Prop<int>(actor, PlayerPropKeys.MaxAtkPow), energy,
        Prop<float>(actor, PlayerPropKeys.VillageHP), Room<string>(ItemPropKeys.INV(actor)),
        Room<int>(ItemPropKeys.INV_CAPACITY(actor)), usedItemId);

    private static int ChooseItem(in AIAttackState state)
    {
        bool lastWave = state.remainingAttacks == 1;
        int energy = Prop<int>(Me, PlayerPropKeys.Energy);
        int reserved = !lastWave && AILastHitPlanner.IsEndgame(state) ? state.me.escapeCost : 0;
        float shortage = state.incomingDamage - state.defence;
        var slots = Slots(Me);
        int best = -1;
        float bestScore = 0f;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].uid <= 0) continue;
            var item = ItemDB.Instance.Get(slots[i].itemId);
            if (InventoryAuthority.Instance.GetItemUseBlockReason(Me, item, out _) != null) continue;

            float score = 0f;
            bool changesDamage = AIItemEvaluator.TryGetAttackMultiplier(item, out float multiplier);
            float heal = AIItemEvaluator.GetTreeHeal(item);
            if (changesDamage || heal > 0f)
            {
                AIAttackState after = BotState(item.itemId, multiplier, heal);
                if (multiplier <= 1f) score = AICombatMath.ScoreRescue(state, multiplier, heal, 300f, 100f);
                if (score <= 0f) score = AILastHitPlanner.ScoreImprovement(state, after, 150f, 100f);
                if (score <= 0f && multiplier > 1f && !AILastHitPlanner.IsWorse(state, after) && energy - item.itemCost >= reserved)
                    score = AICombatMath.ScoreBoost(state, multiplier, 40f);
            }
            else if (energy - item.itemCost >= reserved)
            {
                if (defensiveItems.Contains(item.itemId))
                    score = shortage > 0f && (item.itemId != "2002" || slots.Count(s => s.uid > 0) > 1) ? 60f : 0f;
                else if (item.itemId == "4004" || item.itemId == "4005") score = lastWave ? 30f : 0f;
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    private static int CheapestSlot()
    {
        var slots = Slots(Me);
        return Enumerable.Range(0, slots.Length).Where(i => slots[i].uid > 0)
            .OrderBy(i => AIItemEvaluator.IsEscapeItem(ItemDB.Instance.Get(slots[i].itemId)))
            .ThenBy(i => ItemDB.Instance.Get(slots[i].itemId).itemClass).First();
    }
}

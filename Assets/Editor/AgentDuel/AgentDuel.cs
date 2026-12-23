using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Photon.Pun;
using UnityEditor;
using UnityEngine;
using Village;

//외부 에이전트(LLM 등)가 사람 플레이어 자리에서 실제 AI 모드를 플레이하기 위한 Editor 전용 드라이버.
//게임 규칙은 재구현하지 않고, 사람이 조작할 때와 같은 요청 함수만 호출한다.
//명령은 AgentDuelCommands, 사용법은 Docs/AGENT_DUEL.md 참고.
[InitializeOnLoad]
public static partial class AgentDuel
{
    public enum Phase { Idle, Starting, Waiting, MyTurn, Village, Over }

    public const float DefaultSpeed = 10f;
    private const float MaxSpeed = 20f;
    private const string Prefix = "CleavingDestiny.AgentDuel.";
    private const string LobbyScenePath = "Assets/Scenes/LobbyScene.unity";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;

    //대전 결과가 사용자의 전적/보상에 남지 않도록 막는 필드
    private static readonly FieldInfo statsRecorded = typeof(MatchResultManager).GetField("hasRecordedMatchStats", Private);
    private static readonly FieldInfo rewardSubmitting = typeof(GameSessionRewardManager).GetField("isSubmitting", Private);

    private static readonly MethodInfo clickSolo = typeof(ButtonController).GetMethod("OnClickPlayWithAI", Private);
    private static readonly MethodInfo moveToTree = typeof(PlayerController).GetMethod("MoveToTreeAttackPosition", Private);
    private static readonly MethodInfo beginStrike = typeof(PlayerController).GetMethod("BeginCommittedStrike", Private);
    private static readonly FieldInfo strikeDamage = typeof(PlayerController).GetField("damage", Private);
    private static readonly MethodInfo lockSuccess = typeof(LockpickController).GetMethod("HandleLocalSuccess", Private);
    private static readonly FieldInfo treeHpHidden = typeof(TreeCanvasController).GetField("isTreeHPHidden", Private);
    private static readonly FieldInfo reinforcedRate = typeof(AIItemActionManager).GetField("reinforcedLockPassRateMultiplier", Private);

    //배속을 무시하고 실제 시간으로 기다리는 연출. 대전 중인 인스턴스의 값만 바꾸므로 씬과 프리팹에는 남지 않는다.
    private static readonly (Type type, string field)[] realtimeWaits =
    {
        (typeof(GameStarter), "mapIntroductionDuration"), (typeof(GameStarter), "turnResultDisplayDuration"),
        (typeof(TurnManager), "timeChangeDelay"), (typeof(GamePrepareCanvasController), "showGameResultDuration")
    };
    private const float ShortWait = 0.1f;

    private static readonly List<string> events = new();
    private static double lobbyReadyAt = -1;
    private static bool soloRequested;
    private static int lastDecision;
    private static int attackTurn = -1;
    private static double villageReadyAt = -1;
    private static bool villageLeft;
    private static bool resultLogged;

    //상점은 마을 페이즈마다 새로 열린다(ShopUI와 동일).
    private static int shopNonce;
    private static int shopReloads;
    private static string[] shopItems;
    private static int purchaseRequest;
    private static bool? purchaseResult;
    private static OfferAuthority subscribedOffer;
    private static InventoryAuthority subscribedInventory;

    static AgentDuel()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += OnLog;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    public static bool Active
    {
        get => SessionState.GetBool(Prefix + "Active", false);
        private set => SessionState.SetBool(Prefix + "Active", value);
    }

    private static float Speed => SessionState.GetFloat(Prefix + "Speed", DefaultSpeed);
    private static string LogPath => SessionState.GetString(Prefix + "Log", "");
    private static int Me => PhotonNetwork.LocalPlayer.ActorNumber;
    private static int Opponent => PlayerManager.Instance.AIActNum;
    private static PlayerController Player => PlayerManager.Instance.LocalPlayerObj.GetComponent<PlayerController>();

    // ---------- 시작 / 종료 ----------

    public static void Start(float speed)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("이미 Play Mode입니다. 먼저 종료하세요.");
        var missing = new (string name, MemberInfo member)[]
        {
            ("전적 기록 차단", statsRecorded), ("보상 정산 차단", rewardSubmitting), ("솔로 시작", clickSolo),
            ("공격 위치 이동", moveToTree), ("공격", beginStrike), ("공격 데미지", strikeDamage), ("자물쇠 해제", lockSuccess),
            ("강화 자물쇠 확률", reinforcedRate), ("나무 체력 가림", treeHpHidden)
        }.Where(x => x.member == null).Select(x => x.name).ToArray();
        //특히 계정 보호 필드가 사라졌다면 시작하지 않는다.
        if (missing.Length > 0) throw new InvalidOperationException("게임 코드가 바뀌어 연결할 수 없음: " + string.Join(", ", missing));

        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                throw new InvalidOperationException("저장하지 않은 씬이 있습니다. 먼저 저장하거나 되돌리세요.");

        string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/AgentDuel"));
        Directory.CreateDirectory(directory);
        SessionState.SetString(Prefix + "Log", Path.Combine(directory, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log"));
        SessionState.SetFloat(Prefix + "Speed", Mathf.Clamp(speed, 1f, MaxSpeed));
        if (!Continuing)
        {
            SessionState.SetBool(Prefix + "PrevCapture", AIQADiagnostics.CaptureEnabled);
            SessionState.SetBool(Prefix + "PrevMute", EditorUtility.audioMasterMute);
        }
        EditorUtility.audioMasterMute = true;
        Continuing = false;
        AIQADiagnostics.CaptureEnabled = true;

        UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene =
            AssetDatabase.LoadAssetAtPath<SceneAsset>(LobbyScenePath);
        Active = true;
        EditorApplication.isPlaying = true;
    }

    public static void Stop()
    {
        AutoMatches = 0;
        EditorApplication.isPlaying = false;
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (!Active || change != PlayModeStateChange.EnteredEditMode) return;
        Active = false;
        if (ContinueAuto()) return;
        RestoreEditorSettings();
    }

    private static void RestoreEditorSettings()
    {
        AIQADiagnostics.CaptureEnabled = SessionState.GetBool(Prefix + "PrevCapture", false);
        EditorUtility.audioMasterMute = SessionState.GetBool(Prefix + "PrevMute", false);
        UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene = null;
    }

    // ---------- 매 프레임 ----------

    private static void Update()
    {
        if (!Active || !EditorApplication.isPlaying) return;
        try { Drive(); }
        catch (Exception e)
        {
            Record("[드라이버 오류] " + e);
            Stop();
        }
    }

    private static void Drive()
    {
        if (!soloRequested) { StartFromLobby(); return; }
        if (!Mathf.Approximately(Time.timeScale, Speed)) Time.timeScale = Speed;
        ShortenRealtimeWaits();
        if (!PhotonNetwork.InRoom) return;

        BlockAccountWrites();
        CollectDecisions();
        if (GameStarter.instance == null) return;

        if (GameStarter.instance.CurrentPhase == GameStartPhase.TurnSelection) PickStick();

        Subscribe();
        Phase phase = CurrentPhase();
        //에이전트가 생각하는 시간은 턴/마을 제한 시간에 포함하지 않는다.
        if (phase == Phase.MyTurn && attackTurn != TurnIndex && TimeManager.instance.TurnTimerActivated)
            TimeManager.instance.PauseMainTurnTimerForMiniGame();
        if (InVillage) HoldVillage();
        else
        {
            villageReadyAt = -1;
            villageLeft = false;
            shopItems = null;
            //AI가 마을 행동을 마쳤는지 알 수 있도록, 낮 동안 지난 밤의 준비 완료 표시를 지운다.
            if (phase == Phase.MyTurn && Prop<bool>(Opponent, PlayerPropKeys.PlayerVillageReady))
                PhotonPropertyHelper.SetPlayerProp(Opponent, PlayerPropKeys.PlayerVillageReady, false);
        }
        if (phase == Phase.Over && !resultLogged)
        {
            resultLogged = true;
            Record($"[결과] 패자={Name(Room<int>(RoomPropKeys.MatchLoserActor))} 사유={Room<string>(RoomPropKeys.MatchResultReason)}");
        }
        DriveAuto(phase);
    }

    private static void StartFromLobby()
    {
        var buttons = ButtonController.Instance;
        if (buttons == null || GameManager.Instance == null || SceneLoader.Instance == null || AudioManager.Instance == null) return;
        if (lobbyReadyAt < 0) lobbyReadyAt = EditorApplication.timeSinceStartup;
        //온라인 접속이 끝나면 바로, 접속하지 못해도 4초 뒤에는 시작한다.
        double waited = EditorApplication.timeSinceStartup - lobbyReadyAt;
        if (waited < 0.5d || (waited < 4d && !PhotonNetwork.InLobby)) return;
        soloRequested = true;
        clickSolo.Invoke(buttons, null);
    }

    private static void ShortenRealtimeWaits()
    {
        foreach (var (type, field) in realtimeWaits)
        {
            var info = type.GetField(field, Private);
            if (info == null) continue;
            foreach (var target in UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None))
                if ((float)info.GetValue(target) > ShortWait) info.SetValue(target, ShortWait);
        }
    }

    private static void BlockAccountWrites()
    {
        rewardSubmitting.SetValue(null, true);
        if (MatchResultManager.Instance != null) statsRecorded.SetValue(MatchResultManager.Instance, true);
    }

    private static void PickStick()
    {
        var owners = Room<int[]>(StickGameRoomKeys.StickOwner);
        if (owners == null || owners.Contains(Me)) return;
        int[] free = Enumerable.Range(0, owners.Length).Where(i => owners[i] == -1).ToArray();
        if (free.Length > 0) StickGameController.Instance.OnClickStick(free[UnityEngine.Random.Range(0, free.Length)]);
    }

    private static bool InVillage => Room<bool>(RoomPropKeys.IsVillageUpgradePhase)
        && Room<GamePhaseValue>(RoomPropKeys.GamePhase) == GamePhaseValue.NIGHT_VILLAGE;

    private static void HoldVillage()
    {
        if (VillageSystem.Instance == null || villageLeft) return;
        if (villageReadyAt < 0)
        {
            villageReadyAt = EditorApplication.timeSinceStartup;
            shopNonce = shopReloads = 0;
            shopItems = null;
        }
        var time = Room<Vector2>(RoomPropKeys.VillageUpgradeStartEndTime);
        if (time.y - (float)PhotonNetwork.Time < 60f)
            PhotonPropertyHelper.SetRoomProp(RoomPropKeys.VillageUpgradeStartEndTime,
                new Vector2((float)PhotonNetwork.Time, (float)PhotonNetwork.Time + 600f));
    }

    private static void Subscribe()
    {
        if (OfferAuthority.Instance != null && subscribedOffer != OfferAuthority.Instance)
        {
            subscribedOffer = OfferAuthority.Instance;
            subscribedOffer.OnShopRerollReceived += (actor, nonce, items) => { if (actor == Me && nonce == shopNonce) shopItems = items; };
        }
        if (InventoryAuthority.Instance != null && subscribedInventory != InventoryAuthority.Instance)
        {
            subscribedInventory = InventoryAuthority.Instance;
            subscribedInventory.OnShopPurchaseResult += (actor, request, _, ok) => { if (actor == Me && request == purchaseRequest) purchaseResult = ok; };
        }
    }

    public static Phase CurrentPhase()
    {
        if (!Active) return Phase.Idle;
        if (!EditorApplication.isPlaying || !soloRequested || !PhotonNetwork.InRoom || GameStarter.instance == null) return Phase.Starting;
        if (MatchResultManager.Instance != null && MatchResultManager.Instance._isResultResolved) return Phase.Over;
        if (GameStarter.instance.CurrentPhase != GameStartPhase.MainGame || PlayerManager.Instance == null
            || !PlayerManager.Instance.succeedToPreapreGame || PlayerManager.Instance.LocalPlayerObj == null) return Phase.Starting;

        if (InVillage)
            //AI의 업그레이드가 끝나기 전에 마을을 떠나 AI 턴을 끊지 않는다.
            return !villageLeft && villageReadyAt >= 0 && (Prop<bool>(Opponent, PlayerPropKeys.PlayerVillageReady)
                || EditorApplication.timeSinceStartup - villageReadyAt > 5d)
                ? Phase.Village : Phase.Waiting;

        var time = TimeManager.instance;
        bool myTurn = Room<GamePhaseValue>(RoomPropKeys.GamePhase) == GamePhaseValue.DAY
            && Room<int>(RoomPropKeys.CurrentTurnActor) == Me
            && !TurnManager.Instance.isVillagePhase
            && attackTurn != TurnIndex
            && (time.TurnTimerActivated || time.TurnTimerPaused);
        return myTurn ? Phase.MyTurn : Phase.Waiting;
    }

    // ---------- 행동 ----------

    private static void Require(Phase phase)
    {
        if (CurrentPhase() != phase) throw new InvalidOperationException($"지금은 할 수 없는 행동입니다. 현재 단계: {CurrentPhase()}");
    }

    public static void PickOffer(string itemId)
    {
        Require(Phase.MyTurn);
        if (!Offer().Contains(itemId)) throw new ArgumentException($"제안에 없는 아이템: {itemId}");
        ItemOfferCanvasController.instance.SelectedItem(itemId);
        Record($"[나] 제안 선택: {ItemName(itemId)}");
    }

    public static int UseItem(int slot)
    {
        Require(Phase.MyTurn);
        var (uid, itemId) = Slot(Me, slot);
        var item = ItemDB.Instance.Get(itemId);
        string blocked = InventoryAuthority.Instance.GetItemUseBlockReason(Me, item, out int missing);
        if (blocked != null) throw new InvalidOperationException($"사용 불가: {Ui(blocked, missing)}");
        AwaitingSacrifice = itemId == "2002";
        WorldSlot(Me, slot).OnInteract(Player);
        Record($"[나] 아이템 사용: {ItemName(itemId)}");
        return uid;
    }

    //제물 바치기를 사용한 뒤 아직 제물을 고르지 않은 상태
    public static bool AwaitingSacrifice { get; private set; }

    public static bool HasUid(int uid) => Slots(Me).Any(s => s.uid == uid);

    public static bool SacrificeOpen => ItemSelectionController.instance.IsItemSelectionActivated;

    public static void Sacrifice(int slot)
    {
        var (uid, itemId) = Slot(Me, slot);
        ItemSelectionController.instance.ItemSelected(Me, uid);
        AwaitingSacrifice = false;
        Record($"[나] 제물: {ItemName(itemId)}");
    }

    //자물쇠 미니게임은 조작 타이밍 싸움이므로, 게임 AI와 같은 확률로 성패를 정한다.
    public static bool Steal(int slot)
    {
        Require(Phase.MyTurn);
        var (_, itemId) = Slot(Opponent, slot);
        if (ItemHandlingSystem.instance.HasLockPick(Me) <= 0) throw new InvalidOperationException("락픽이 없습니다.");
        if (Slots(Me).All(s => s.uid > 0)) throw new InvalidOperationException("인벤토리가 가득 찼습니다.");

        var rates = UnityEngine.Object.FindFirstObjectByType<AIItemActionManager>();
        float chance = Mathf.Pow(rates.baseLockPassRate, Room<int>(ItemPropKeys.LOCKCNT(Opponent)));
        if (Room<bool>(ItemPropKeys.REINFORCED_LOCK(Opponent))) chance *= (float)reinforcedRate.GetValue(rates);

        var barrier = PlayerManager.Instance.PlayersInv[Opponent].InvBarrier;
        var minigame = LockpickController.instance;
        barrier.OnInteract(Player);
        if (!minigame.IsGameActive()) throw new InvalidOperationException("자물쇠 미니게임을 시작하지 못했습니다.");
        bool success = UnityEngine.Random.value <= chance;
        if (success)
        {
            while (minigame.IsGameActive()) lockSuccess.Invoke(minigame, null);
            WorldSlot(Opponent, slot).OnInteract(Player);
            barrier.RevokePermission();
        }
        else minigame.HandleLocalFail();
        Record($"[나] 훔치기 {(success ? "성공" : "실패")}: {ItemName(itemId)} (확률 {chance:P0})");
        return success;
    }

    //ratio: 게이지 위치(0=최소, 100=최대), error: 게이지를 멈추는 조작 오차
    public static void Attack(float ratio, float error)
    {
        Require(Phase.MyTurn);
        float actual = Mathf.Clamp(ratio + UnityEngine.Random.Range(-error, error), 0f, 100f);
        int min = Prop<int>(Me, PlayerPropKeys.MinAtkPow), max = Prop<int>(Me, PlayerPropKeys.MaxAtkPow);
        int damage = min + Mathf.RoundToInt((max - min) * (actual / 100f));

        attackTurn = TurnIndex;
        if (TimeManager.instance.TurnTimerPaused) TimeManager.instance.ResumeMainTurnTimerAfterMiniGame();
        var player = Player;
        ItemOfferCanvasController.instance.Close();
        moveToTree.Invoke(player, null);
        strikeDamage.SetValue(player, damage);
        beginStrike.Invoke(player, new object[] { false, false });
        if (!ItemHandlingSystem.instance.AttackState.Committed)
        {
            attackTurn = -1;
            throw new InvalidOperationException("공격이 거절되었습니다.");
        }
        Record($"[나] 공격: 게이지 {ratio:F0} → 실제 {actual:F0} (원본 데미지 {damage})");
    }

    public static void Upgrade(VillageType type)
    {
        Require(Phase.Village);
        if (!VillageSystem.VillageLogic.TryUpgradeLevel(type)) throw new InvalidOperationException("골드가 부족하거나 최대 레벨입니다.");
        Record($"[나] 업그레이드: {type} → Lv{VillageSystem.VillageStat.GetVillageLevel(type) + 1}");
    }

    //처음 여는 것은 무료, 이후는 새로고침 비용 지불
    public static void OpenShop(bool reload)
    {
        Require(Phase.Village);
        if (!reload && shopNonce > 0) return;
        if (reload && shopNonce > 0)
        {
            int cost = VillageSystem.VillageStat.VillageBalance.GetShopReloadCost(shopReloads);
            if (VillageSystem.VillageLogic.GetMyGold() < cost) throw new InvalidOperationException("새로고침 골드 부족");
            VillageSystem.VillageLogic.AddGold(-cost);
            shopReloads++;
        }
        shopItems = null;
        shopNonce++;
        OfferAuthority.Instance.RequestShopReroll(Me, shopNonce);
    }

    public static bool ShopReady => shopItems != null;

    public static void Buy(string itemId)
    {
        Require(Phase.Village);
        int index = shopItems == null ? -1 : Array.IndexOf(shopItems, itemId);
        if (index < 0) throw new ArgumentException($"상점에 없는 아이템: {itemId}");
        purchaseResult = null;
        purchaseRequest++;
        InventoryAuthority.Instance.RequestBuyShopItem(Me, itemId, purchaseRequest, shopNonce);
        if (purchaseResult != true) throw new InvalidOperationException("구매 실패(골드 부족 또는 인벤토리 가득 참)");
        shopItems[index] = null;
        Record($"[나] 구매: {ItemName(itemId)}");
    }

    public static void LeaveVillage()
    {
        Require(Phase.Village);
        villageLeft = true;
        TurnManager.Instance.villageSceneManager.SetPlayerReady(Me, true);
        Record("[나] 마을 종료");
    }

    // ---------- 상태 출력 ----------

    public static string Describe()
    {
        var text = new StringBuilder();
        foreach (string line in events) text.AppendLine(line);
        events.Clear();
        Phase phase = CurrentPhase();
        if (Results.Length > 0) text.Append("[자동 경기 결과]\n" + Results);
        text.AppendLine($"=== {(AutoRunning ? "Auto, " : "")}{phase} ===");
        if (phase is Phase.Idle or Phase.Starting) return text.ToString();

        text.AppendLine($"Day {Room<int>(RoomPropKeys.CurrentDay)} Wave {Room<int>(RoomPropKeys.CurrentWave) + 1}/{Room<int>(RoomPropKeys.MaxWaveCnt)}"
            + $" | 선공 {Name(Room<int[]>(RoomPropKeys.TurnOrder)[0])} | 테마 {Room<string>(GameStartRoomKeys.ThemeID)}"
            + $" | 나무 {(TreeHpHidden ? "?(연막)" : Room<float>(RoomPropKeys.TreeHP).ToString("F0"))}/{Room<float>(RoomPropKeys.TreeMaxHP):F0} | 오늘 밤 나무 공격 {TreeStatus.Instance.getTreeAtkPow():F0}");
        if (phase == Phase.Over) return text.ToString();
        DescribePlayer(text, Me);
        DescribePlayer(text, Opponent);

        if (phase == Phase.MyTurn)
        {
            text.AppendLine("[내 인벤토리]");
            DescribeSlots(text, Me, true);
            text.AppendLine("[AI 인벤토리]");
            DescribeSlots(text, Opponent, false);
            text.AppendLine("[제안]");
            foreach (string id in Offer()) text.AppendLine("  " + ItemLine(ItemDB.Instance.Get(id)));
        }
        else if (phase == Phase.Village) DescribeVillage(text);
        return text.ToString();
    }

    private static void DescribePlayer(StringBuilder text, int actor)
    {
        var combat = AIQACombatSnapshot.Capture(actor);
        text.AppendLine($"[{Name(actor)}] 마을 {Prop<float>(actor, PlayerPropKeys.VillageHP):F0} | 방어 {combat.barrier:F0}+{combat.armor:F0}"
            + $" | 지금 상태로 밤이 오면 피해 {combat.expectedVillageDamageAfterPending:F0}"
            + $" | 기력 {Prop<int>(actor, PlayerPropKeys.Energy)}/{Prop<int>(actor, PlayerPropKeys.MaxEnergy)}(+{Prop<int>(actor, PlayerPropKeys.EnergyIncome)}/일)"
            //상대의 공격력 범위는 게임 화면에 나오지 않는다.
            + (actor == Me ? $" | 공격 {Prop<int>(actor, PlayerPropKeys.MinAtkPow)}~{Prop<int>(actor, PlayerPropKeys.MaxAtkPow)}" : " | 공격")
            + $" x{combat.damageMultiplier:0.##}"
            + (combat.hasRandomOverride ? $" (원본 {combat.overrideMin} 또는 {combat.overrideMax})" : "")
            + $" | 방어 전환 {combat.effectiveConversionRate:P0}"
            + $" | 락픽 {Room<int>(ItemPropKeys.LOCKPICK(actor))} 자물쇠 {Room<int>(ItemPropKeys.LOCKCNT(actor))}{(Room<bool>(ItemPropKeys.REINFORCED_LOCK(actor)) ? "(강화)" : "")}");
        foreach (var status in ItemHandlingSystem.instance.GetQAStatuses().Where(s => s.ownerActorNum == actor))
            text.AppendLine($"    상태 {status.spec.statusId} (남은 턴 {status.remainingTurns})");
    }

    private static void DescribeSlots(StringBuilder text, int actor, bool mine)
    {
        var slots = Slots(actor);
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].uid <= 0) continue;
            var item = ItemDB.Instance.Get(slots[i].itemId);
            string blocked = mine ? InventoryAuthority.Instance.GetItemUseBlockReason(actor, item, out int missing) is { } reason
                ? $" [불가: {Ui(reason, missing)}]" : "" : "";
            text.AppendLine($"  slot {i}: {ItemLine(item)}{blocked}");
        }
        text.AppendLine($"  ({slots.Count(s => s.uid > 0)}/{slots.Length})");
    }

    private static void DescribeVillage(StringBuilder text)
    {
        var stat = VillageSystem.VillageStat;
        text.AppendLine($"[마을] 골드 {VillageSystem.VillageLogic.GetMyGold()} (+{Prop<int>(Me, PlayerPropKeys.DayGoldIncome)}/일)");
        foreach (var type in new[] { VillageType.Mine, VillageType.Forge, VillageType.Shop, VillageType.Farm, VillageType.Barrier })
        {
            int level = stat.GetVillageLevel(type);
            int cost = stat.GetLevelUpgradedCost(type, level);
            string next = type switch
            {
                VillageType.Mine => $"일일 골드 {stat.GetGoldIncomePerDay(level + 1)}",
                VillageType.Forge => $"공격 {stat.GetAxeRangeDamage(level + 1).min}~{stat.GetAxeRangeDamage(level + 1).max}",
                VillageType.Farm => $"기력 {stat.GetEnergyIncomePerDay(level + 1)}/일, 최대 {stat.GetMaxEnergy(level + 1)}",
                VillageType.Barrier => $"기본 방어 {stat.GetBarrierArmor(level + 1)}",
                _ => "희귀 아이템 확률 증가"
            };
            text.AppendLine(cost > 0 ? $"  {type} Lv{level + 1} → {cost}G: {next}" : $"  {type} Lv{level + 1} (최대)");
        }
        text.AppendLine("[내 인벤토리]");
        DescribeSlots(text, Me, false);
        if (shopItems == null) { text.AppendLine("[상점] 아직 열지 않음 (shop)"); return; }
        text.AppendLine($"[상점] 새로고침 {stat.VillageBalance.GetShopReloadCost(shopReloads)}G");
        foreach (string id in shopItems)
        {
            var item = ItemDB.Instance.Get(id);
            if (item != null) text.AppendLine($"  {stat.VillageBalance.GetItemPrice(item.itemClass)}G {ItemLine(item)}");
        }
    }

    // ---------- 기록 ----------

    //공격과 아이템 사용은 양쪽 모두 볼 수 있는 정보만 대전 중에 보여주고, AI의 판단 점수는 파일에만 남긴다.
    private static void CollectDecisions()
    {
        foreach (var decision in AIQADiagnostics.History)
        {
            if (decision.sequence <= lastDecision) continue;
            lastDecision = decision.sequence;
            if (decision.resolvedAttack is { finalDamage: > 0 } or { multiplier: 0f, originalDamage: > 0 })
            {
                var attack = decision.resolvedAttack;
                Record($"[{Name(decision.actor)}] 공격 결과: {attack.originalDamage} x{attack.multiplier:0.##} = {attack.finalDamage}, 방어막 +{attack.convertedBarrier:F0}", decision.wave);
            }
            else if (decision.phase == "아이템 사용 후")
            {
                string id = decision.summary.Split(' ')[0];
                if (decision.actor != Me) Record($"[{Name(decision.actor)}] 아이템 사용: {ItemName(id)}", decision.wave);
            }
            else if (decision.candidates.Count > 0)
            {
                WriteLog($"    (AI 판단) {decision.phase} 기준 {decision.threshold} 예산 {decision.budget}: " + string.Join(" / ",
                    decision.candidates.Select((c, i) => $"{(i == decision.selectedIndex ? "★" : "")}{ItemName(c.itemId)} {(c.scored ? c.score.ToString("F0") : "-")} {c.reason}")));
            }
        }
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if (!Active || !EditorApplication.isPlaying) return;
        if (type is LogType.Error or LogType.Exception or LogType.Assert)
        {
            Record($"[{type}] {message.Split('\n')[0]}");
            WriteLog(stack);
        }
        else if (message.StartsWith("[AI ") && (message.Contains("업그레이드 선택") || message.Contains("Buying item") || message.Contains("상점 새로고침") || message.Contains("락픽")
            || message.Contains("Turn time ended")))
            WriteLog("    " + message);
    }

    //wave를 주면 기록 시점이 아니라 그 일이 일어난 웨이브로 표시한다.
    private static void Record(string line, int wave = -1)
    {
        string stamped = PhotonNetwork.InRoom
            ? $"D{Room<int>(RoomPropKeys.CurrentDay)}W{(wave < 0 ? Room<int>(RoomPropKeys.CurrentWave) : wave) + 1} {line}" : line;
        events.Add(stamped);
        WriteLog($"{Time.realtimeSinceStartup,6:F1}s " + stamped + (PhotonNetwork.InRoom ? $"  | 나무 {Room<float>(RoomPropKeys.TreeHP):F0}" : ""));
    }

    private static void WriteLog(string line)
    {
        if (!string.IsNullOrEmpty(LogPath)) File.AppendAllText(LogPath, line + "\n");
    }

    // ---------- 조회 ----------

    private static bool TreeHpHidden => TreeCanvasController.Instance != null && (bool)treeHpHidden.GetValue(TreeCanvasController.Instance);
    private static int TurnIndex => Room<int>(RoomPropKeys.TurnIndex);
    private static T Room<T>(string key) => PhotonPropertyHelper.GetRoomProp<T>(key);
    private static T Prop<T>(int actor, string key) => PhotonPropertyHelper.GetPlayerProp<T>(actor, key);
    private static string Name(int actor) => actor == Me ? "나" : actor == -1 ? "없음" : "AI";
    private static string Ui(string key, int value) => Plain(LocalizationManager.Instance.GetFormatText(CSV_Type.UI, key, value));
    private static string Plain(string text) => Regex.Replace(text ?? "", "<.*?>", "").Replace("\r", "").Replace("\n", " ");

    private static string ItemName(string id)
    {
        var item = ItemDB.Instance.Get(id);
        return item == null ? id : $"{Plain(LocalizationManager.Instance.GetText(CSV_Type.Item, item.displayName_ID))}({id})";
    }

    private static string ItemLine(ItemSO item) => item == null ? "?"
        : $"{ItemName(item.itemId)} [{item.itemClass}] 기력 {item.itemCost}: {Plain(ItemStatusText.GetItemDescription(item))}";

    private static string[] Offer()
    {
        string offer = Room<string>(ItemPropKeys.OFFER(Me));
        return string.IsNullOrEmpty(offer) || offer == ERROR.FULL_INV.ToString() ? Array.Empty<string>() : offer.Split('|');
    }

    private static (int uid, string itemId)[] Slots(int actor) =>
        ItemInfoSerializer.Decode(Room<string>(ItemPropKeys.INV(actor)), Room<int>(ItemPropKeys.INV_CAPACITY(actor)));

    //아이템 ID(네 자리) 또는 슬롯 번호를 슬롯 번호로 바꾼다.
    public static int ResolveSlot(string value)
    {
        int number = int.Parse(value.Trim());
        if (number < 1000) return number;
        int slot = Array.FindIndex(Slots(Me), s => s.uid > 0 && s.itemId == value.Trim());
        return slot >= 0 ? slot : throw new ArgumentException($"보유하지 않은 아이템: {value}");
    }

    private static (int uid, string itemId) Slot(int actor, int slot)
    {
        var slots = Slots(actor);
        if (slot < 0 || slot >= slots.Length || slots[slot].uid <= 0) throw new ArgumentException($"빈 슬롯: {slot}");
        return slots[slot];
    }

    private static WorldInventorySlot WorldSlot(int actor, int slot) =>
        PlayerManager.Instance.PlayersInv[actor].GetComponentsInChildren<WorldInventorySlot>(true).First(s => s.slotIndex == slot);
}

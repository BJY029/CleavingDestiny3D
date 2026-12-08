using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Photon.Pun;
using Photon.Realtime;
using Potan.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using Village.Outside;

public class MatchResultManager : MonoBehaviourPunCallbacks
{
    //싱글턴
    public static MatchResultManager Instance;
    //경기 결과 결정 여부
    public bool _isResultResolved { get; private set; } = false;
    //경기 결과 이유
    private MatchResultReason _lastResaon = MatchResultReason.None;
    private float delay = 3.0f;
    private string aiAttachedKey;
    private bool hasStartedEndPresentation;
    private bool hasRecordedMatchStats;
    private bool hasDepartedOpponent;
    private int departedOpponentActor;
    private string departedOpponentName;
    private int departedOpponentDamageDealt;
    private int departedOpponentDamageReceived;
    private int departedOpponentItemsUsed;
    private int departedOpponentGoldSpent;

    [SerializeField] private GameEndedCanvasController gameEndedCanvasController;
    [SerializeField] private CanvasGroup GameCanvasCG;


    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        else
            Instance = this;
    }

    void Start()
    {
        if (GameManager.Instance != null && GameManager.Instance.isSoloPlay && PlayerManager.Instance != null)
        {
            aiAttachedKey = $"_{PlayerManager.Instance.AIActNum}";
        }
    }


    //초기화자
    private bool IsInitializer() => PhotonNetwork.IsMasterClient;

    //Room Property 감지
    public override void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged)
    {
        //나무 체력이 변경된 경우
        if (propertiesThatChanged.ContainsKey(RoomPropKeys.TreeHP) && IsInitializer())
        {
            //게임 종료 확인
            TryResolveResultByTreeHP();
        }

        //게임 Phase가 END로 변경된 경우
        if (propertiesThatChanged.ContainsKey(RoomPropKeys.GamePhase))
        {
            GamePhaseValue phase = PhotonPropertyHelper.GetRoomProp<GamePhaseValue>(RoomPropKeys.GamePhase);
            if (phase == GamePhaseValue.END)
            {
                //다른 클라이언트들에게 게임 종료 처리
                AnnounceResultFromRoomProp();
            }
        }

        if (GameManager.Instance.isSoloPlay)
        {
            //밤 페이즈의 나무 공격인 경우, 해당 처리를 하지 않기 위해 설정
            bool IsTreeBulkDamage = PhotonPropertyHelper.GetRoomProp<bool>(RoomPropKeys.IsTreeBulkDamage);
            //마을 체력이 변경되었고, 밤에 발생한 일괄 데미지가 아닌 경우
            if (propertiesThatChanged.ContainsKey(PlayerPropKeys.VillageHP + aiAttachedKey) && !IsTreeBulkDamage)
            {
                Debug.Log("Not a bulk damage");
                //게임 종료 확인
                TryResolveResultByVillageHP();
            }
        }
    }

    //플레이어 프로퍼티 감지
    public override void OnPlayerPropertiesUpdate(Player targetPlayer, ExitGames.Client.Photon.Hashtable changedProps)
    {
        if (!IsInitializer() || _isResultResolved) return;

        //밤 페이즈의 나무 공격인 경우, 해당 처리를 하지 않기 위해 설정
        bool IsTreeBulkDamage = PhotonPropertyHelper.GetRoomProp<bool>(RoomPropKeys.IsTreeBulkDamage);
        //마을 체력이 변경되었고, 밤에 발생한 일괄 데미지가 아닌 경우
        if (changedProps.ContainsKey(PlayerPropKeys.VillageHP) && !IsTreeBulkDamage)
        {
            Debug.Log("Not a bulk damage");
            //게임 종료 확인
            TryResolveResultByVillageHP();
        }
    }

    //나무 체력 기반 게임 종료 확인
    public bool TryResolveResultByTreeHP()
    {
        if (!IsInitializer() || _isResultResolved) return false;

        //현재 나무 체력
        float CurTreeHP = PhotonPropertyHelper.GetRoomProp<float>(RoomPropKeys.TreeHP);
        Debug.Log("CurrentTreeHP : " + CurTreeHP);
        //0 이상인 경우 종료가 아님
        if (CurTreeHP > 0f) return false;

        //게임 종료 처리, 패배한 플레이어의 번호 가져오기
        int LostActor = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentTurnActor);
        //패배 처리 설정 
        TrySetMatchResult(LostActor, MatchResultReason.TreeDestroyed);

        return true;
    }

    //마을 체력 기반 게임 종료 확인
    public bool TryResolveResultByVillageHP()
    {
        if (!IsInitializer() || _isResultResolved) return false;

        //만약 아직 각 플레이어들의 프로퍼티 설정이 끝나지 않은 경우, 실행하지 않음
        if (!isAllPlayerInit()) return false;

        //각 플레이어들의 마을 체력 프로퍼티를 확인하여, 0 이하인 플레이어들을 받아온다.
        List<(int ActorNum, float VillageHP)> destroyedVillage = PhotonNetwork.PlayerList
        .Select(p => (ActorNumber: p.ActorNumber, VillageHP: PhotonPropertyHelper.GetPlayerProp<float>(p.ActorNumber, PlayerPropKeys.VillageHP)))
        .Where(p => p.VillageHP <= 0f)
        .ToList();

        if (GameManager.Instance.isSoloPlay)
        {
            float aiVillageHP = PhotonPropertyHelper.GetPlayerProp<float>(PlayerManager.Instance.AIActNum, PlayerPropKeys.VillageHP);
            if (aiVillageHP <= 0f)
            {
                destroyedVillage.Add((PlayerManager.Instance.AIActNum, aiVillageHP));
            }
        }

        //만약 마을이 파괴된 플레이어가 없는 경우
        if (destroyedVillage.Count == 0) return false;
        //마을이 파괴된 플레이어가 1명 있는 경우
        if (destroyedVillage.Count == 1)
        {
            int LostActor = destroyedVillage[0].ActorNum;
            TrySetMatchResult(LostActor, MatchResultReason.VillageDestroyed);
        }
        //마을이 파괴된 플레이어가 2명 이상인 경우, 무승부로 처리
        else
        {
            //무승부 판별
            if (Mathf.Approximately(destroyedVillage[0].VillageHP, destroyedVillage[1].VillageHP))
                TrySetMatchResult(-1, MatchResultReason.Draw);
            else //체력이 그나마 덜 깎인 플레이어 우승 처리
            {
                int LostActor =
                    destroyedVillage[0].VillageHP > destroyedVillage[1].VillageHP
                    ? destroyedVillage[1].ActorNum : destroyedVillage[0].ActorNum;
                TrySetMatchResult(LostActor, MatchResultReason.VillageDestroyed);
            }
        }

        return true;
    }

    //모든 플레이어 프로퍼티가 초기화되었는지 확인
    private bool isAllPlayerInit()
    {
        bool ready = PhotonNetwork.PlayerList.All(p => p.CustomProperties.TryGetValue(PlayerPropKeys.IsReady, out var v) && (bool)v);

        if (!ready) return false;

        //싱글 플레이 모드인 경우
        if (GameManager.Instance.isSoloPlay)
        {
            //room 프로퍼티 가져와서
            var roomProps = PhotonNetwork.CurrentRoom.CustomProperties;
            foreach (var kvp in PlayerManager.Instance.Players)
            {
                //ai 플레이어 찾고
                int actNum = kvp.Value.actorNumber;
                Player p = PhotonNetwork.CurrentRoom.GetPlayer(actNum);

                if (p == null)  //p == ai 플레이어
                {
                    string aiKey = $"{PlayerPropKeys.IsReady}_{actNum}";
                    //프로퍼티 값 확인
                    if (!roomProps.TryGetValue(aiKey, out var v) || !(bool)v)
                    {
                        return false;
                    }
                }
            }
        }
        return true;
    }

    //게임 종료 처리 수행
    public void TrySetMatchResult(int LoserActorNum, MatchResultReason reason)
    {
        if (!IsInitializer() || _isResultResolved) return;

        //현재까지 진행된 턴 수 받아오기
        int resolveTurnIndex = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex);
        //프로퍼티 설정
        var ht = new ExitGames.Client.Photon.Hashtable
        {
            {RoomPropKeys.MatchLoserActor, LoserActorNum},
            {RoomPropKeys.MatchResultReason, reason.ToString()},
            {RoomPropKeys.MatchResolveTurnIndex, resolveTurnIndex},
            {RoomPropKeys.GamePhase, GamePhaseValue.END}, //해당 값도 업데이트 되면서 동시에 다른 클라에게 게임 종료 전파됨
        };
        PhotonNetwork.CurrentRoom.SetCustomProperties(ht);

        //게임 종료 설정
        _isResultResolved = true;
        _lastResaon = reason;

        //주운 나뭇가지 저장(중간 탈주시 인정안함)
        GameSessionRewardManager.ConfirmRewards(LoserActorNum);
        RecordLocalMatchStats(LoserActorNum, reason, resolveTurnIndex);

        BeginEndPresentation(LoserActorNum, reason, resolveTurnIndex);
    }

    //게임 상테가 END로 변경되면 각 클라에게 호출될 함수
    private void AnnounceResultFromRoomProp()
    {
        if (_isResultResolved) return;

        //각 프로퍼티 가져온다.
        int LoserActor = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.MatchLoserActor);
        string reasonStr = PhotonPropertyHelper.GetRoomProp<string>(RoomPropKeys.MatchResultReason);
        int resolvedTurn = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.MatchResolveTurnIndex);

        //실제 해당되는 Enum이 있는지 확인
        //있으면, out 으로  reason이 반환되며, 없으면 조건문 내에서 NONE으로 설정됨
        if (!Enum.TryParse(reasonStr, out MatchResultReason reason))
        {
            reason = MatchResultReason.None;
        }

        _lastResaon = reason;
        _isResultResolved = true;

        //주운 나뭇가지 저장(중간 탈주시 인정안함)
        GameSessionRewardManager.ConfirmRewards(LoserActor);
        RecordLocalMatchStats(LoserActor, reason, resolvedTurn);

        BeginEndPresentation(LoserActor, reason, resolvedTurn);
    }

    public void RecordAbandonLoss()
    {
        if (_isResultResolved || hasRecordedMatchStats) return;
        if (!PhotonNetwork.InRoom || PhotonNetwork.LocalPlayer == null) return;

        int currentTurn = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.TurnIndex, 0);
        RecordLocalMatchStats(PhotonNetwork.LocalPlayer.ActorNumber, MatchResultReason.PlayerLeft, currentTurn);
    }

    public static bool TryResolveCurrentStatMode(out GameStatMode mode)
    {
        if (GameManager.Instance != null && GameManager.Instance.isTutorial)
        {
            mode = default;
            return false;
        }

        if ((GameManager.Instance != null && GameManager.Instance.isSoloPlay) || PhotonNetwork.OfflineMode)
        {
            mode = GameStatMode.SoloAI;
            return true;
        }

        var roomProps = PhotonNetwork.CurrentRoom?.CustomProperties;
        if (roomProps != null && roomProps[PlayWithFriendPanelManager.FriendRoomProperty] is true)
        {
            mode = GameStatMode.FriendMatch;
            return true;
        }

        mode = GameStatMode.QuickMatch;
        return true;
    }

    public void CacheDepartedOpponent(Player otherPlayer)
    {
        if (otherPlayer == null) return;

        hasDepartedOpponent = true;
        departedOpponentActor = otherPlayer.ActorNumber;
        departedOpponentName = GameManager.ResolvePlayerNickname(otherPlayer);

        var props = otherPlayer.CustomProperties;
        departedOpponentDamageDealt = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeDamage, 0));
        departedOpponentDamageReceived = Mathf.Max(0, Mathf.RoundToInt(PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeDamageReceived, 0f)));
        departedOpponentItemsUsed = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.ItemsUsedCount, 0));
        departedOpponentGoldSpent = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeGoldSpent, 0));
    }

    private void ResolveOpponentInfo(
        int localActor,
        GameStatMode mode,
        out string opponentName,
        out bool opponentIsAI,
        out int dmgDealt,
        out int dmgReceived,
        out int itemsUsed,
        out int goldSpent)
    {
        opponentName = string.Empty;
        opponentIsAI = false;
        dmgDealt = 0;
        dmgReceived = 0;
        itemsUsed = 0;
        goldSpent = 0;

        foreach (Player p in PhotonNetwork.PlayerList)
        {
            if (p == null || p.ActorNumber == localActor) continue;

            opponentName = GameManager.ResolvePlayerNickname(p);
            opponentIsAI = false;
            var props = p.CustomProperties;
            dmgDealt = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeDamage, 0));
            dmgReceived = Mathf.Max(0, Mathf.RoundToInt(PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeDamageReceived, 0f)));
            itemsUsed = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.ItemsUsedCount, 0));
            goldSpent = Mathf.Max(0, PhotonPropertyHelper.GetHashtableValue(props, PlayerPropKeys.CumulativeGoldSpent, 0));
            return;
        }

        if (PlayerManager.Instance != null && PlayerManager.Instance.Players != null)
        {
            foreach (var kvp in PlayerManager.Instance.Players)
            {
                if (kvp.Key == localActor) continue;

                RuntimePlayerInfo info = kvp.Value;
                if (info.isAI)
                {
                    opponentName = string.IsNullOrEmpty(info.playerName) ? "Bot" : info.playerName;
                    opponentIsAI = true;
                    dmgDealt = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(info.actorNumber, PlayerPropKeys.CumulativeDamage, 0));
                    dmgReceived = Mathf.Max(0, Mathf.RoundToInt(PhotonPropertyHelper.GetPlayerProp<float>(info.actorNumber, PlayerPropKeys.CumulativeDamageReceived, 0f)));
                    itemsUsed = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(info.actorNumber, PlayerPropKeys.ItemsUsedCount, 0));
                    goldSpent = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(info.actorNumber, PlayerPropKeys.CumulativeGoldSpent, 0));
                    return;
                }

                if (hasDepartedOpponent && departedOpponentActor == info.actorNumber)
                {
                    opponentName = departedOpponentName ?? string.Empty;
                    opponentIsAI = false;
                    dmgDealt = departedOpponentDamageDealt;
                    dmgReceived = departedOpponentDamageReceived;
                    itemsUsed = departedOpponentItemsUsed;
                    goldSpent = departedOpponentGoldSpent;
                    return;
                }

                opponentName = info.playerName ?? string.Empty;
                opponentIsAI = false;
                return;
            }
        }

        if (hasDepartedOpponent)
        {
            opponentName = departedOpponentName ?? string.Empty;
            opponentIsAI = false;
            dmgDealt = departedOpponentDamageDealt;
            dmgReceived = departedOpponentDamageReceived;
            itemsUsed = departedOpponentItemsUsed;
            goldSpent = departedOpponentGoldSpent;
            return;
        }

        if (mode == GameStatMode.SoloAI)
        {
            opponentName = "Bot";
            opponentIsAI = true;
        }
    }

    private void RecordLocalMatchStats(int loserActorNum, MatchResultReason reason, int resolvedTurnIndex)
    {
        if (hasRecordedMatchStats) return;
        if (!PhotonNetwork.InRoom || PhotonNetwork.LocalPlayer == null) return;
        if (!TryResolveCurrentStatMode(out GameStatMode mode)) return;

        int localActor = PhotonNetwork.LocalPlayer.ActorNumber;
        MatchResultType result = loserActorNum == -1
            ? MatchResultType.Draw
            : loserActorNum == localActor ? MatchResultType.Loss : MatchResultType.Win;

        hasRecordedMatchStats = true;

        double startTime = PhotonPropertyHelper.GetRoomProp<double>(RoomPropKeys.MatchStartTime, -1d);
        int playTimeSeconds = startTime > 0d
            ? Mathf.Max(0, (int)Math.Round(PhotonNetwork.Time - startTime))
            : 0;

        ResolveOpponentInfo(
            localActor,
            mode,
            out string opponentName,
            out bool opponentIsAI,
            out int opponentDamageDealt,
            out int opponentDamageReceived,
            out int opponentItemsUsed,
            out int opponentGoldSpent);

        var snapshot = new MatchStatsSnapshot
        {
            mode = mode,
            result = result,
            reason = reason,
            playedAtUnixSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            damageDealt = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(localActor, PlayerPropKeys.CumulativeDamage, 0)),
            damageReceived = Mathf.Max(0, Mathf.RoundToInt(PhotonPropertyHelper.GetPlayerProp<float>(localActor, PlayerPropKeys.CumulativeDamageReceived, 0f))),
            itemsUsed = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(localActor, PlayerPropKeys.ItemsUsedCount, 0)),
            goldSpent = Mathf.Max(0, PhotonPropertyHelper.GetPlayerProp<int>(localActor, PlayerPropKeys.CumulativeGoldSpent, 0)),
            playTimeSeconds = playTimeSeconds,
            roundsPlayed = Mathf.Max(0, PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentDay, 1)),
            opponentName = opponentName,
            opponentIsAI = opponentIsAI,
            opponentDamageDealt = opponentDamageDealt,
            opponentDamageReceived = opponentDamageReceived,
            opponentItemsUsed = opponentItemsUsed,
            opponentGoldSpent = opponentGoldSpent,
        };

        SaveManager.Initialize();
        PlayerProfile.RecordMatchStats(snapshot);
        SaveManager.Save();
    }

    private void BeginEndPresentation(int loserActorNum, MatchResultReason reason, int turnIndex)
    {
        if (hasStartedEndPresentation) return;

        hasStartedEndPresentation = true;

        GameCanvasCG.alpha = 0;
        if (TimeManager.instance != null) TimeManager.instance.AbortTurnTimer();

        AIController[] aiControllers = UnityEngine.Object.FindObjectsByType<AIController>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        foreach (AIController ai in aiControllers)
        {
            ai.StopForMatchEnd();
        }

        if (MatchEndEffectController.instance == null)
        {
            ShowEndGameUI(loserActorNum, reason, turnIndex);
            return;
        }

        MatchEndEffectController.instance.Play(loserActorNum, reason, () => ShowEndGameUI(loserActorNum, reason, turnIndex));
    }


    private void ShowEndGameUI(int LoserActorNum, MatchResultReason reason, int turnIndex)
    {
        MatchResultType result = MatchResultType.None;
        if (LoserActorNum == -1)
        {
            result = MatchResultType.Draw;
        }
        else
        {
            result = PhotonNetwork.LocalPlayer.ActorNumber == LoserActorNum ? MatchResultType.Loss : MatchResultType.Win;
        }


        gameEndedCanvasController.SetGameEndedCanvas(result, _lastResaon);

        DevLog.Log($"<color=green>[MatchResult]</color> State : {result}, Loser : Player{LoserActorNum}, Reason : {reason}, TurnCnt : {turnIndex}");
    }

}

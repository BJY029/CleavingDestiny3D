using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Photon.Pun;

public class GameEndedCanvasController : MonoBehaviour
{
    private void OnEnable() => GameSessionRewardManager.RewardStateChanged += RefreshReward;
    private void OnDisable() => GameSessionRewardManager.RewardStateChanged -= RefreshReward;

    private void RefreshReward()
    {
        RefreshCoinReward();
        if (EarnedBranchCountText == null) return;
        EarnedBranchCountText.text = GameSessionRewardManager.RewardError ??
            (GameSessionRewardManager.IsRewardPending ? LocalizationManager.Instance.GetText(CSV_Type.UI, "UI_Reward_Pending") :
                GameSessionRewardManager.LastEarnedBranchCount.ToString());
    }

    private void RefreshCoinReward()
    {
        bool confirmed = GameSessionRewardManager.IsRewardConfirmed;
        if (EarnedCoinCountText != null)
            EarnedCoinCountText.text = confirmed ? GameSessionRewardManager.LastEarnedCoins.ToString("N0") : "-";

        if (FirstWinBonusText == null) return;
        int bonus = GameSessionRewardManager.LastFirstWinBonusCoins;
        bool showBonus = confirmed && bonus > 0;
        FirstWinBonusText.gameObject.SetActive(showBonus);
        if (showBonus)
            FirstWinBonusText.text = LocalizationManager.Instance.GetFormatText(
                CSV_Type.UI, "UI_Result_FirstWinBonus", bonus.ToString("N0"));
    }

    private void Awake()
    {
        GameEndedPanel.SetActive(false);
    }

    [Header("Other Canvases")]
    public GameObject Canvases;

    [Header("UIs")]
    public GameObject GameEndedPanel;
    public TextMeshProUGUI WinLoseText;
    public TextMeshProUGUI ReasonText;

    [Header("Stats UI")]
    public TextMeshProUGUI StatsText; // 유니티 에디터에서 전용 텍스트 컴포넌트 할당용 (헤더 또는 전체 출력용)

    [Header("Stats UI (1:1 Left/Right)")]
    public TextMeshProUGUI LeftPlayerStatsText;  // 로컬 플레이어 (나)
    public TextMeshProUGUI RightPlayerStatsText; // 상대 플레이어 (적 또는 AI)

    [Header("Earned Branchs")]
    public TextMeshProUGUI EarnedBranchCountText;

    [Header("Earned Coins")]
    public TextMeshProUGUI EarnedCoinCountText;
    public TextMeshProUGUI FirstWinBonusText;

    //게임 종료 UI 출력
    public void SetGameEndedCanvas(MatchResultType state, MatchResultReason reason)
    {
        //기존 다른 캔버스 크기 0으로 설정(안보이게 설정)
        // Canvases.transform.localScale = Vector3.zero;
        Canvases.SetActive(false);
        //승패 UI 캔버스켜기
        GameEndedPanel.SetActive(true);

        string reasonStr = LocalizationManager.Instance.GetText(CSV_Type.UI, state == MatchResultType.Draw ? "UI_ResultReason_Draw" : $"UI_ResultReason_{state}_{reason}");
        WinLoseText.text = LocalizationManager.Instance.GetText(CSV_Type.UI, $"UI_Result_{state}");
        ReasonText.text = reasonStr;

        // 진행 시간 및 라운드 헤더 빌드
        string matchHeader = BuildMatchHeaderString();

        // 1:1 경기 통계 조립 (나 vs 상대)
        int localActor = PhotonNetwork.LocalPlayer.ActorNumber;
        string leftStats = "";
        string rightStats = "";

        if (PlayerManager.Instance != null && PlayerManager.Instance.Players != null)
        {
            foreach (var kvp in PlayerManager.Instance.Players)
            {
                if (kvp.Key == localActor)
                {
                    leftStats = GetPlayerStatsString(kvp.Key, kvp.Value);
                }
                else
                {
                    rightStats = GetPlayerStatsString(kvp.Key, kvp.Value);
                }
            }
        }

        if (LeftPlayerStatsText != null) LeftPlayerStatsText.text = leftStats;
        if (RightPlayerStatsText != null) RightPlayerStatsText.text = rightStats;
        if (StatsText != null) StatsText.text = matchHeader;
        RefreshReward();

        // 플레이어 입력 비활성화 (움직임 및 카메라 회전 방지)
        if (KeyInteractManager.Instance != null)
        {
            KeyInteractManager.Instance.SetPlayerActionsEnabled(false);
        }

        // 마우스 커서 활성화
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private string BuildMatchHeaderString()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();

        // 1. 경과 시간 계산
        double startTime = PhotonPropertyHelper.GetRoomProp<double>(RoomPropKeys.MatchStartTime, -1);
        if (startTime > 0)
        {
            double elapsed = PhotonNetwork.Time - startTime;
            int minutes = (int)(elapsed / 60);
            int seconds = (int)(elapsed % 60);
            sb.Append(LocalizationManager.Instance.GetFormatText(CSV_Type.UI, "UI_Result_PlayTime", $"{minutes:00}:{seconds:00}"));
        }
        else
        {
            sb.Append(LocalizationManager.Instance.GetText(CSV_Type.UI, "UI_Result_PlayTimeUnknown"));
        }

        // 2. 경과 라운드 (일차)
        int currentDay = PhotonPropertyHelper.GetRoomProp<int>(RoomPropKeys.CurrentDay, 1);
        sb.Append("  |  ").Append(LocalizationManager.Instance.GetFormatText(CSV_Type.UI, "UI_Result_Round", currentDay));

        return sb.ToString();
    }

    private string GetPlayerStatsString(int actorNum, RuntimePlayerInfo info)
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();

        string displayName = info.playerName;
        if (info.isAI)
        {
            displayName += " (AI)";
        }
        else if (actorNum == PhotonNetwork.LocalPlayer.ActorNumber)
        {
            displayName += $" ({LocalizationManager.Instance.GetText(CSV_Type.UI, "UI_Stat_Me")})";
        }

        int dmgDealt = PhotonPropertyHelper.GetPlayerProp<int>(actorNum, PlayerPropKeys.CumulativeDamage, 0);
        float dmgReceived = PhotonPropertyHelper.GetPlayerProp<float>(actorNum, PlayerPropKeys.CumulativeDamageReceived, 0f);
        int itemsUsed = PhotonPropertyHelper.GetPlayerProp<int>(actorNum, PlayerPropKeys.ItemsUsedCount, 0);
        int goldSpent = PhotonPropertyHelper.GetPlayerProp<int>(actorNum, PlayerPropKeys.CumulativeGoldSpent, 0);

        sb.AppendLine($"<b>{displayName}</b>");
        AppendStat(sb, "UI_Result_DamageDealt", dmgDealt.ToString("N0"));
        AppendStat(sb, "UI_Result_DamageReceived", dmgReceived.ToString("F0"));
        AppendStat(sb, "UI_Result_ItemsUsed", itemsUsed);
        AppendStat(sb, "UI_Result_GoldSpent", goldSpent.ToString("N0"));

        return sb.ToString();
    }

    private static void AppendStat(System.Text.StringBuilder sb, string id, object value) =>
        sb.Append("  • ").AppendLine(LocalizationManager.Instance.GetFormatText(CSV_Type.UI, id, value));

    //나가기 버튼 클릭 시 호출될 함수
    public void OnClickExitButton()
    {
        if (GameExitHandler.Instance != null)
        {
            GameExitHandler.Instance.RequestLeaveGame();
        }
    }
}

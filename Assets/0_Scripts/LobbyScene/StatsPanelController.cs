using System;
using System.Collections.Generic;
using PrimeTween;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum StatsTabFilter
{
    All = 0,
    QuickMatch = 1,
    FriendMatch = 2,
    SoloAI = 3,
}

public class StatsPanelController : MonoBehaviour
{
    private static readonly Color WinColor = new Color(0.322f, 0.780f, 0.533f, 1f);
    private static readonly Color LossColor = new Color(0.875f, 0.369f, 0.369f, 1f);
    private static readonly Color DrawColor = new Color(0.608f, 0.651f, 0.722f, 1f);

    private static readonly Color ActiveTabBgColor = new Color(0.086f, 0.133f, 0.220f, 0.85f);
    private static readonly Color InactiveTabBgColor = new Color(0.051f, 0.082f, 0.141f, 0.45f);
    private static readonly Color ActiveTabTextColor = new Color(0.914f, 0.824f, 0.333f, 1f);
    private static readonly Color InactiveTabTextColor = new Color(0.722f, 0.698f, 0.651f, 1f);

    private static readonly Color StrongValueColor = new Color(0.953f, 0.937f, 0.902f, 1f);
    private static readonly Color MutedValueColor = new Color(0.608f, 0.639f, 0.690f, 1f);

    private const float EntranceDuration = 0.18f;
    private const float MeterTweenDuration = 0.24f;

    [Header("Panel Motion")]
    [SerializeField] private CanvasGroup panelCanvasGroup;
    [SerializeField] private RectTransform panelRectTransform;

    [Header("Mode Tabs (All, QuickMatch, FriendMatch, SoloAI)")]
    [SerializeField] private Button tabAllButton;
    [SerializeField] private Button tabQuickMatchButton;
    [SerializeField] private Button tabFriendMatchButton;
    [SerializeField] private Button tabSoloAIButton;
    [SerializeField] private Image tabAllBg;
    [SerializeField] private Image tabQuickMatchBg;
    [SerializeField] private Image tabFriendMatchBg;
    [SerializeField] private Image tabSoloAIBg;
    [SerializeField] private GameObject tabAllGlow;
    [SerializeField] private GameObject tabQuickMatchGlow;
    [SerializeField] private GameObject tabFriendMatchGlow;
    [SerializeField] private GameObject tabSoloAIGlow;
    [SerializeField] private TextMeshProUGUI tabAllLabel;
    [SerializeField] private TextMeshProUGUI tabQuickMatchLabel;
    [SerializeField] private TextMeshProUGUI tabFriendMatchLabel;
    [SerializeField] private TextMeshProUGUI tabSoloAILabel;

    [Header("Career Summary")]
    [SerializeField] private TextMeshProUGUI totalMatchesText;
    [SerializeField] private TextMeshProUGUI recordBreakdownText;
    [SerializeField] private TextMeshProUGUI winRateValueText;
    [SerializeField] private Image winRateFillImage;
    [SerializeField] private TextMeshProUGUI damageDealtValueText;
    [SerializeField] private TextMeshProUGUI damageReceivedValueText;
    [SerializeField] private TextMeshProUGUI itemsUsedValueText;
    [SerializeField] private TextMeshProUGUI goldSpentValueText;
    [SerializeField] private TextMeshProUGUI playTimeValueText;

    [Header("Recent Matches")]
    [SerializeField] private TextMeshProUGUI historyCountText;
    [SerializeField] private ScrollRect historyScrollRect;
    [SerializeField] private RectTransform historyContentRoot;
    [SerializeField] private TextMeshProUGUI emptyHistoryText;
    [SerializeField] private MatchHistoryItemUI historyItemPrefab;

    [Header("Match Detail")]
    [SerializeField] private GameObject detailContentRoot;
    [SerializeField] private TextMeshProUGUI detailEmptyText;
    [SerializeField] private TextMeshProUGUI detailTitleText;
    [SerializeField] private TextMeshProUGUI detailMetaText;
    [SerializeField] private TextMeshProUGUI detailReasonText;
    [SerializeField] private TextMeshProUGUI detailSelfHeaderText;
    [SerializeField] private TextMeshProUGUI detailOpponentHeaderText;
    [SerializeField] private TextMeshProUGUI detailSelfDamageDealtText;
    [SerializeField] private TextMeshProUGUI detailSelfDamageReceivedText;
    [SerializeField] private TextMeshProUGUI detailSelfItemsUsedText;
    [SerializeField] private TextMeshProUGUI detailSelfGoldSpentText;
    [SerializeField] private TextMeshProUGUI detailOppDamageDealtText;
    [SerializeField] private TextMeshProUGUI detailOppDamageReceivedText;
    [SerializeField] private TextMeshProUGUI detailOppItemsUsedText;
    [SerializeField] private TextMeshProUGUI detailOppGoldSpentText;
    [SerializeField] private Image detailSelfDamageDealtBar;
    [SerializeField] private Image detailOppDamageDealtBar;
    [SerializeField] private Image detailSelfDamageReceivedBar;
    [SerializeField] private Image detailOppDamageReceivedBar;
    [SerializeField] private Image detailSelfItemsUsedBar;
    [SerializeField] private Image detailOppItemsUsedBar;
    [SerializeField] private Image detailSelfGoldSpentBar;
    [SerializeField] private Image detailOppGoldSpentBar;

    private readonly List<MatchHistoryItemUI> itemPool = new();
    private readonly List<Tween> meterTweens = new();
    private Sequence entranceSequence;
    private IReadOnlyList<MatchHistoryEntry> currentHistory = Array.Empty<MatchHistoryEntry>();
    private StatsTabFilter currentTab = StatsTabFilter.All;
    private int selectedMatchIndex = 0;

    private void Awake()
    {
        BindTabButton(tabAllButton, StatsTabFilter.All);
        BindTabButton(tabQuickMatchButton, StatsTabFilter.QuickMatch);
        BindTabButton(tabFriendMatchButton, StatsTabFilter.FriendMatch);
        BindTabButton(tabSoloAIButton, StatsTabFilter.SoloAI);
    }

    private void OnEnable()
    {
        SaveManager.Initialize();
        PlayerProfile.OnStatsChanged += RefreshAll;
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged += RefreshAll;

        selectedMatchIndex = 0;
        RefreshAll();
        PlayEntrance();
    }

    private void OnDisable()
    {
        PlayerProfile.OnStatsChanged -= RefreshAll;
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged -= RefreshAll;

        StopMotion();
    }

    public void SelectTab(StatsTabFilter tab)
    {
        currentTab = tab;
        selectedMatchIndex = 0;
        RefreshAll();

        if (historyScrollRect != null)
            historyScrollRect.verticalNormalizedPosition = 1f;
    }

    public void RefreshAll()
    {
        StopMeterTweens();
        UpdateTabVisuals();
        RefreshSummary();
        RefreshHistory();
    }

    private void PlayEntrance()
    {
        if (entranceSequence.isAlive)
            entranceSequence.Stop();

        if (panelCanvasGroup == null && panelRectTransform == null) return;

        if (panelCanvasGroup != null)
            panelCanvasGroup.alpha = 0f;
        if (panelRectTransform != null)
            panelRectTransform.anchoredPosition = new Vector2(0f, -12f);

        var seq = Sequence.Create(useUnscaledTime: true);
        if (panelCanvasGroup != null)
            seq.Group(Tween.Alpha(panelCanvasGroup, 1f, EntranceDuration, Ease.OutCubic, useUnscaledTime: true));
        if (panelRectTransform != null)
            seq.Group(Tween.UIAnchoredPositionY(panelRectTransform, 0f, EntranceDuration, Ease.OutCubic, useUnscaledTime: true));
        entranceSequence = seq;
    }

    private void StopMotion()
    {
        if (entranceSequence.isAlive)
            entranceSequence.Stop();
        StopMeterTweens();
    }

    private void StopMeterTweens()
    {
        for (int i = 0; i < meterTweens.Count; i++)
        {
            if (meterTweens[i].isAlive)
                meterTweens[i].Stop();
        }
        meterTweens.Clear();
    }

    private void AnimateFill(Image fillImage, float targetFill)
    {
        if (fillImage == null) return;

        float clamped = Mathf.Clamp01(targetFill);
        if (!gameObject.activeInHierarchy)
        {
            fillImage.fillAmount = clamped;
            return;
        }

        float start = fillImage.fillAmount;
        if (Mathf.Approximately(start, clamped))
        {
            fillImage.fillAmount = clamped;
            return;
        }

        Tween tween = Tween.Custom(start, clamped, MeterTweenDuration, val =>
        {
            if (fillImage != null)
                fillImage.fillAmount = val;
        }, Ease.OutCubic, useUnscaledTime: true);
        meterTweens.Add(tween);
    }

    private void BindTabButton(Button btn, StatsTabFilter tab)
    {
        if (btn == null) return;
        btn.onClick.RemoveAllListeners();
        btn.onClick.AddListener(() =>
        {
            if (AudioManager.Instance != null)
                AudioManager.Instance.PlaySfx2D("ui_button");
            SelectTab(tab);
        });
    }

    private void UpdateTabVisuals()
    {
        SetTabVisual(tabAllBg, tabAllGlow, tabAllLabel, currentTab == StatsTabFilter.All);
        SetTabVisual(tabQuickMatchBg, tabQuickMatchGlow, tabQuickMatchLabel, currentTab == StatsTabFilter.QuickMatch);
        SetTabVisual(tabFriendMatchBg, tabFriendMatchGlow, tabFriendMatchLabel, currentTab == StatsTabFilter.FriendMatch);
        SetTabVisual(tabSoloAIBg, tabSoloAIGlow, tabSoloAILabel, currentTab == StatsTabFilter.SoloAI);
    }

    private static void SetTabVisual(Image bg, GameObject indicator, TextMeshProUGUI label, bool active)
    {
        if (bg != null)
            bg.color = active ? ActiveTabBgColor : InactiveTabBgColor;
        if (indicator != null)
            indicator.SetActive(active);
        if (label != null)
            label.color = active ? ActiveTabTextColor : InactiveTabTextColor;
    }

    private void RefreshSummary()
    {
        ModeStatsRecord record = currentTab == StatsTabFilter.All
            ? PlayerProfile.GetTotalStats()
            : PlayerProfile.GetStats((GameStatMode)(currentTab - 1));

        if (totalMatchesText != null)
            totalMatchesText.text = LocFormat(CSV_Type.UI, "UI_Stat_TotalMatches", "{0}전", record.TotalMatches);

        if (recordBreakdownText != null)
        {
            string format = Loc(CSV_Type.UI, "UI_Stat_RecordBreakdown", "{0}승  {1}패  {2}무");
            string coloredW = $"<color=#52C788>{record.wins}</color>";
            string coloredL = $"<color=#DF5E5E>{record.losses}</color>";
            string coloredD = $"<color=#9BA6B8>{record.draws}</color>";
            recordBreakdownText.text = SafeFormat(format, coloredW, coloredL, coloredD);
        }

        if (winRateValueText != null)
            winRateValueText.text = record.TotalMatches > 0 ? $"{record.WinRate * 100f:0.0}%" : "—";

        AnimateFill(winRateFillImage, record.TotalMatches > 0 ? Mathf.Clamp01(record.WinRate) : 0f);

        if (damageDealtValueText != null)
            damageDealtValueText.text = record.totalDamageDealt.ToString("N0");

        if (damageReceivedValueText != null)
            damageReceivedValueText.text = record.totalDamageReceived.ToString("N0");

        if (itemsUsedValueText != null)
            itemsUsedValueText.text = record.totalItemsUsed.ToString("N0");

        if (goldSpentValueText != null)
            goldSpentValueText.text = $"{record.totalGoldSpent:N0} G";

        if (playTimeValueText != null)
            playTimeValueText.text = FormatDuration(record.totalPlayTimeSeconds);
    }

    private void RefreshHistory()
    {
        currentHistory = currentTab == StatsTabFilter.All
            ? PlayerProfile.GetRecentMatches()
            : PlayerProfile.GetRecentMatches((GameStatMode)(currentTab - 1));

        int count = currentHistory != null ? currentHistory.Count : 0;

        if (historyCountText != null)
            historyCountText.text = $"{count} / {PlayerStatsData.MaxRecentMatches}";

        if (emptyHistoryText != null)
            emptyHistoryText.gameObject.SetActive(count == 0);

        if (count == 0)
            selectedMatchIndex = -1;
        else if (selectedMatchIndex < 0 || selectedMatchIndex >= count)
            selectedMatchIndex = 0;

        EnsurePoolSize(count);

        for (int i = 0; i < itemPool.Count; i++)
        {
            MatchHistoryItemUI row = itemPool[i];
            if (row == null) continue;

            if (i >= count)
            {
                row.gameObject.SetActive(false);
                continue;
            }

            row.gameObject.SetActive(true);
            MatchHistoryEntry entry = currentHistory[i];
            int rowIndex = i;

            row.Bind(
                entry,
                i == selectedMatchIndex,
                GetResultLabel(entry.result),
                GetResultColor(entry.result),
                GetModeLabel(entry.mode),
                FormatOpponentName(entry),
                $"{LocFormat(CSV_Type.UI, "UI_Stat_RoundFormat", "{0}일차", entry.roundsPlayed)} · {FormatDuration(entry.playTimeSeconds)}",
                FormatTimestamp(entry.playedAtUnixSeconds),
                () => SelectMatch(rowIndex));
        }

        if (historyContentRoot != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(historyContentRoot);

        RefreshDetailPanel();
    }

    private void EnsurePoolSize(int requiredCount)
    {
        if (historyItemPrefab == null || historyContentRoot == null) return;

        while (itemPool.Count < requiredCount)
        {
            MatchHistoryItemUI instance = Instantiate(historyItemPrefab, historyContentRoot);
            instance.gameObject.SetActive(false);
            itemPool.Add(instance);
        }
    }

    private void SelectMatch(int index)
    {
        if (currentHistory == null || index < 0 || index >= currentHistory.Count) return;

        selectedMatchIndex = index;
        for (int i = 0; i < currentHistory.Count && i < itemPool.Count; i++)
        {
            if (itemPool[i] != null)
                itemPool[i].SetSelected(i == selectedMatchIndex);
        }

        StopMeterTweens();
        AnimateFill(winRateFillImage, GetCurrentWinRateTarget());
        RefreshDetailPanel();
    }

    private float GetCurrentWinRateTarget()
    {
        ModeStatsRecord record = currentTab == StatsTabFilter.All
            ? PlayerProfile.GetTotalStats()
            : PlayerProfile.GetStats((GameStatMode)(currentTab - 1));
        return record.TotalMatches > 0 ? Mathf.Clamp01(record.WinRate) : 0f;
    }

    private void RefreshDetailPanel()
    {
        bool hasSelection = currentHistory != null && selectedMatchIndex >= 0 && selectedMatchIndex < currentHistory.Count;

        if (detailContentRoot != null)
            detailContentRoot.SetActive(hasSelection);
        if (detailEmptyText != null)
            detailEmptyText.gameObject.SetActive(!hasSelection);

        if (!hasSelection) return;

        MatchHistoryEntry entry = currentHistory[selectedMatchIndex];
        string resultColorHex = ColorUtility.ToHtmlStringRGB(GetResultColor(entry.result));
        string resultLabel = GetResultLabel(entry.result);
        string modeLabel = GetModeLabel(entry.mode);
        string roundLabel = LocFormat(CSV_Type.UI, "UI_Stat_RoundFormat", "{0}일차", entry.roundsPlayed);
        string durationLabel = FormatDuration(entry.playTimeSeconds);
        string opponentDisplay = FormatOpponentName(entry);

        if (detailTitleText != null)
            detailTitleText.text = $"<color=#{resultColorHex}>{resultLabel}</color>   vs {opponentDisplay}";

        if (detailMetaText != null)
            detailMetaText.text = $"{modeLabel} · {roundLabel} · {durationLabel}";

        if (detailReasonText != null)
            detailReasonText.text = GetReasonLabel(entry.result, entry.reason);

        if (detailSelfHeaderText != null)
            detailSelfHeaderText.text = Loc(CSV_Type.UI, "UI_Stat_Me", "나");

        if (detailOpponentHeaderText != null)
            detailOpponentHeaderText.text = opponentDisplay;

        MatchParticipantStats self = entry.selfStats ?? new MatchParticipantStats();
        MatchParticipantStats opp = entry.opponentStats ?? new MatchParticipantStats();

        ApplyComparisonPair(self.damageDealt, opp.damageDealt, detailSelfDamageDealtText, detailOppDamageDealtText, detailSelfDamageDealtBar, detailOppDamageDealtBar);
        ApplyComparisonPair(self.damageReceived, opp.damageReceived, detailSelfDamageReceivedText, detailOppDamageReceivedText, detailSelfDamageReceivedBar, detailOppDamageReceivedBar);
        ApplyComparisonPair(self.itemsUsed, opp.itemsUsed, detailSelfItemsUsedText, detailOppItemsUsedText, detailSelfItemsUsedBar, detailOppItemsUsedBar);
        ApplyComparisonPair(self.goldSpent, opp.goldSpent, detailSelfGoldSpentText, detailOppGoldSpentText, detailSelfGoldSpentBar, detailOppGoldSpentBar, " G");
    }

    private void ApplyComparisonPair(
        int selfVal,
        int oppVal,
        TextMeshProUGUI selfText,
        TextMeshProUGUI oppText,
        Image selfBar,
        Image oppBar,
        string suffix = "")
    {
        if (selfText != null)
        {
            selfText.text = $"{selfVal:N0}{suffix}";
            selfText.color = selfVal >= oppVal ? StrongValueColor : MutedValueColor;
        }

        if (oppText != null)
        {
            oppText.text = $"{oppVal:N0}{suffix}";
            oppText.color = oppVal >= selfVal ? StrongValueColor : MutedValueColor;
        }

        int maxVal = Mathf.Max(selfVal, oppVal);
        float selfRatio = maxVal > 0 ? (float)selfVal / maxVal : 0f;
        float oppRatio = maxVal > 0 ? (float)oppVal / maxVal : 0f;

        AnimateFill(selfBar, selfRatio);
        AnimateFill(oppBar, oppRatio);
    }

    private string FormatOpponentName(MatchHistoryEntry entry)
    {
        if (entry == null) return Loc(CSV_Type.UI, "UI_Stat_OpponentFallback", "상대");
        string name = string.IsNullOrWhiteSpace(entry.opponentName)
            ? Loc(CSV_Type.UI, "UI_Stat_OpponentFallback", "상대")
            : entry.opponentName;
        return entry.opponentIsAI && name.IndexOf("(AI)", StringComparison.OrdinalIgnoreCase) < 0
            ? $"{name} (AI)"
            : name;
    }

    private string GetResultLabel(MatchResultType result)
    {
        return result switch
        {
            MatchResultType.Win => Loc(CSV_Type.UI, "UI_Stat_WinShort", "승리"),
            MatchResultType.Loss => Loc(CSV_Type.UI, "UI_Stat_LossShort", "패배"),
            MatchResultType.Draw => Loc(CSV_Type.UI, "UI_Stat_DrawShort", "무승부"),
            _ => "—"
        };
    }

    private static Color GetResultColor(MatchResultType result)
    {
        return result switch
        {
            MatchResultType.Win => WinColor,
            MatchResultType.Loss => LossColor,
            _ => DrawColor
        };
    }

    private string GetModeLabel(GameStatMode mode)
    {
        return mode switch
        {
            GameStatMode.QuickMatch => Loc(CSV_Type.UI, "UI_Stat_Tab_QuickMatch", "온라인 대전"),
            GameStatMode.FriendMatch => Loc(CSV_Type.UI, "UI_Stat_Tab_FriendMatch", "친구와 대전"),
            GameStatMode.SoloAI => Loc(CSV_Type.UI, "UI_Stat_Tab_SoloAI", "AI와 대전"),
            _ => mode.ToString()
        };
    }

    private string GetReasonLabel(MatchResultType result, MatchResultReason reason)
    {
        if (result == MatchResultType.Draw || reason == MatchResultReason.Draw)
            return Loc(CSV_Type.UI, "UI_ResultReason_Draw", "두 마을이 동시에 무너졌습니다.");

        if (result == MatchResultType.Loss && reason == MatchResultReason.PlayerLeft)
            return Loc(CSV_Type.UI, "UI_ResultReason_Loss_PlayerLeft", "경기 중 퇴장했습니다.");

        if (reason == MatchResultReason.None)
            return string.Empty;

        string key = $"UI_ResultReason_{result}_{reason}";
        return Loc(CSV_Type.UI, key, reason.ToString());
    }

    private static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds < 0) totalSeconds = 0;
        long hours = totalSeconds / 3600;
        long minutes = (totalSeconds % 3600) / 60;
        long seconds = totalSeconds % 60;
        return hours > 0 ? $"{hours}:{minutes:00}:{seconds:00}" : $"{minutes:00}:{seconds:00}";
    }

    private static string FormatTimestamp(long unixSeconds)
    {
        if (unixSeconds <= 0) return "—";
        DateTime local = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime;
        return local.ToString("MM-dd HH:mm");
    }

    private static string Loc(CSV_Type table, string id, string fallback)
    {
        if (LocalizationManager.Instance != null && LocalizationManager.Instance.IsLoaded)
        {
            string value = LocalizationManager.Instance.GetText(table, id);
            if (!string.IsNullOrEmpty(value) && value != id)
                return value;
        }
        return fallback;
    }

    private static string LocFormat(CSV_Type table, string id, string fallbackFormat, params object[] args)
    {
        string format = Loc(table, id, fallbackFormat);
        return SafeFormat(format, args);
    }

    private static string SafeFormat(string format, params object[] args)
    {
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }
}

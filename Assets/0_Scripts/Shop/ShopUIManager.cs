using UnityEngine;
using TMPro;
using System;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using Option;
using PrimeTween;

public class ShopUIManager : MonoBehaviour
{
    private enum ShopTab { Axe, Character, Emote }

    public static ShopUIManager Instance;

    // StatsPanelController의 탭/등장 연출과 동일한 값
    private static readonly Color ActiveTabBgColor = new Color(0.086f, 0.133f, 0.220f, 0.85f);
    private static readonly Color InactiveTabBgColor = new Color(0.051f, 0.082f, 0.141f, 0.45f);
    private static readonly Color ActiveTabTextColor = new Color(0.914f, 0.824f, 0.333f, 1f);
    private static readonly Color InactiveTabTextColor = new Color(0.722f, 0.698f, 0.651f, 1f);
    private const float EntranceDuration = 0.18f;
    private const float EntranceOffsetY = -12f;

    [Header("Shop Button")]
    [SerializeField] private Button AxeShopButton;
    [SerializeField] private Button CharacterShopButton;
    [SerializeField] private Button emoteShopButton;
    [SerializeField] private GameObject axeTabIndicator;
    [SerializeField] private GameObject characterTabIndicator;
    [SerializeField] private GameObject emoteTabIndicator;
    [SerializeField] private TextMeshProUGUI axeTabLabel;
    [SerializeField] private TextMeshProUGUI characterTabLabel;
    [SerializeField] private TextMeshProUGUI emoteTabLabel;

    [Header("Branch Info")]
    [SerializeField] private TextMeshProUGUI branchCountText;

    [Header("Gold Info")]
    [SerializeField] private TextMeshProUGUI goldCountText;

    [Header("MainShop")]
    [SerializeField] private GameObject BackGround;
    [SerializeField] private GameObject AxeShop;
    [SerializeField] private GameObject CharacterShop;
    [SerializeField] private GameObject emoteShop;
    [SerializeField] private RectTransform panelRectTransform;
    [SerializeField] private CanvasGroup panelCanvasGroup;

    [Header("Exit")]
    [FormerlySerializedAs("AxeShopExitBtn")]
    [SerializeField] private Button exitButton;

    public bool IsShopOpen => BackGround != null && BackGround.activeSelf;

    private UGSManager wallet;
    private Sequence entranceSequence;

    private void UpdateCoinBalance()
    {
        if (goldCountText != null) goldCountText.text = wallet != null && wallet.IsWalletReady && wallet.PlayerData.TryGetValue("coins", out int coins) ? coins.ToString("N0") : "—";
    }

    private void OnEnable()
    {
        PlayerProfile.OnBranchCountChanged += UpdateBranchCount;
        wallet = UGSManager.Instance;
        wallet.WalletChanged += UpdateCoinBalance;
        UpdateCoinBalance();

        UpdateBranchCount(PlayerProfile.BranchCount);
        //UpdateGoldCount(PlayerProfile.GoldCount);
    }

    private void OnDisable()
    {
        PlayerProfile.OnBranchCountChanged -= UpdateBranchCount;
        if (wallet != null) wallet.WalletChanged -= UpdateCoinBalance;
        if (entranceSequence.isAlive) entranceSequence.Stop();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        ShowTab(ShopTab.Axe);

        exitButton.onClick.AddListener(ExitShopUI);

        AxeShopButton.onClick.AddListener(() => SelectTab(ShopTab.Axe));
        CharacterShopButton.onClick.AddListener(() => SelectTab(ShopTab.Character));
        emoteShopButton.onClick.AddListener(() => SelectTab(ShopTab.Emote));
    }

    private void OnDestroy()
    {
        KeyInteractManager.Instance?.RemoveMenuAction(ExitShopUI);
    }

    private void Update()
    {
        // 옵션창이 활성화되어 있다면 옵션창에 우선권 양보
        if (OptionManager.Instance != null && OptionManager.Instance.IsOptionMenuActive())
            return;

        if (IsShopOpen && WasEscapePressed())
        {
            ExitShopUI();
        }
    }

    private bool WasEscapePressed()
    {
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            return true;

        if (Input.GetKeyDown(KeyCode.Escape))
            return true;

        return false;
    }

    private void UpdateBranchCount(int count)
    {
        branchCountText.text = count.ToString("N0");
    }

    private void UpdateGoldCount(int count)
    {
        goldCountText.text = count.ToString();
    }

    public void EnterShopUI()
    {
        BackGround.SetActive(true);
        PlayEntrance();
        KeyInteractManager.Instance?.PushMenuAction(ExitShopUI);
    }

    public void ExitShopUI()
    {
        if (entranceSequence.isAlive) entranceSequence.Stop();
        if (BackGround != null)
        {
            BackGround.SetActive(false);
        }
        AudioManager.Instance?.PlaySfx2D("ui_button");
        KeyInteractManager.Instance?.RemoveMenuAction(ExitShopUI);
    }

    private void SelectTab(ShopTab tab)
    {
        AudioManager.Instance?.PlaySfx2D("ui_button");
        ShowTab(tab);
    }

    private void ShowTab(ShopTab tab)
    {
        AxeShop.SetActive(tab == ShopTab.Axe);
        CharacterShop.SetActive(tab == ShopTab.Character);
        emoteShop.SetActive(tab == ShopTab.Emote);

        SetTabVisual(AxeShopButton, axeTabIndicator, axeTabLabel, tab == ShopTab.Axe);
        SetTabVisual(CharacterShopButton, characterTabIndicator, characterTabLabel, tab == ShopTab.Character);
        SetTabVisual(emoteShopButton, emoteTabIndicator, emoteTabLabel, tab == ShopTab.Emote);
    }

    private static void SetTabVisual(Button tab, GameObject indicator, TextMeshProUGUI label, bool active)
    {
        tab.interactable = !active;
        tab.image.color = active ? ActiveTabBgColor : InactiveTabBgColor;
        indicator.SetActive(active);
        label.color = active ? ActiveTabTextColor : InactiveTabTextColor;
    }

    private void PlayEntrance()
    {
        if (entranceSequence.isAlive) entranceSequence.Stop();

        panelCanvasGroup.alpha = 0f;
        panelRectTransform.anchoredPosition = new Vector2(0f, EntranceOffsetY);

        entranceSequence = Sequence.Create(useUnscaledTime: true)
            .Group(Tween.Alpha(panelCanvasGroup, 1f, EntranceDuration, Ease.OutCubic, useUnscaledTime: true))
            .Group(Tween.UIAnchoredPositionY(panelRectTransform, 0f, EntranceDuration, Ease.OutCubic, useUnscaledTime: true));
    }
}

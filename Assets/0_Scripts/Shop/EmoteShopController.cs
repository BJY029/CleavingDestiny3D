using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 이모트 목록, 구매, 드래그 앤 드롭 장착을 처리한다. 구매/로딩 흐름은 CharacterShopController와 같다.
public class EmoteShopController : MonoBehaviour
{
    private const string Currency = "coins";

    [Header("Data")]
    [SerializeField] private EmoteCatalogSO catalog;

    [Header("List")]
    [SerializeField] private EmoteShopItemUI itemPrefab;
    [SerializeField] private Transform contentRoot;

    [Header("Wheel")]
    [SerializeField] private EmoteShopWheelUI wheel;
    [SerializeField] private Image dragIcon;

    [Header("Preview")]
    [SerializeField] private EmotePreviewPopup preview;

    [Header("Selection")]
    [SerializeField] private Image selectedIcon;
    [SerializeField] private TextMeshProUGUI selectedName;
    [SerializeField] private TextMeshProUGUI selectedState;
    [SerializeField] private GameObject selectedCoinIcon;
    [SerializeField] private Button buyButton;

    [Header("Status")]
    [SerializeField] private TextMeshProUGUI statusText;
    [SerializeField] private Button retryButton;

    private readonly List<EmoteShopItemUI> itemUIs = new();
    private UGSManager ugs;
    private bool isBuilt, isBuying, isLoading;
    // 비동기 대기 중 탭이 닫히거나 다시 열렸는지 구분하는 번호
    private int activation;

    private EmoteSO selected;
    private EmoteSO dragged;
    private int dragSourceSlot = -1;
    private int dragPointerId;

    public bool IsShopReady { get; private set; }
    public bool IsBusy => !isActiveAndEnabled || isBuying || isLoading || !IsShopReady;
    public EmoteSO Selected => selected;

    private void Awake()
    {
        buyButton.onClick.AddListener(() => TryPurchase(selected));
        retryButton.onClick.AddListener(RetryLoad);
        dragIcon.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        ugs = UGSManager.Instance;
        ugs.WalletChanged += HandleWalletChanged;
        PlayerProfile.OnEmoteLoadoutChanged += RefreshAll;
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged += RefreshAll;

        selected = null;
        BuildShop();
        LoadShop(false);
    }

    private void OnDisable()
    {
        activation++;
        IsShopReady = false;
        EndDrag();
        preview.Hide();

        if (ugs != null) ugs.WalletChanged -= HandleWalletChanged;
        PlayerProfile.OnEmoteLoadoutChanged -= RefreshAll;
        if (LocalizationManager.Instance != null)
            LocalizationManager.Instance.OnLanguageChanged -= RefreshAll;
    }

    #region Load
    public void RetryLoad() => LoadShop(true);

    private async void LoadShop(bool refreshWallet)
    {
        if (isLoading || isBuying) return;

        int token = ++activation;
        isLoading = true;
        IsShopReady = false;
        SetStatus("Shop_Loading", false);
        RefreshAll();

        try
        {
            await ugs.LoadShopDataAsync(refreshWallet);
            if (this == null || !isActiveAndEnabled || token != activation) return;

            IsShopReady = catalog != null && catalog.Emotes.Count > 0 && ugs.IsWalletReady;
            SyncOwnership();
            SortItems();
            SetStatus(IsShopReady ? "" : "EmoteShop_ConfigError", !IsShopReady);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (this != null && isActiveAndEnabled && token == activation)
                SetStatus("Shop_LoadFailed", true);
        }
        finally
        {
            if (this != null)
            {
                isLoading = false;
                if (isActiveAndEnabled)
                {
                    if (token != activation) LoadShop(false);
                    else RefreshAll();
                }
            }
        }
    }

    private void BuildShop()
    {
        if (isBuilt || catalog == null || itemPrefab == null || contentRoot == null) return;

        foreach (EmoteSO emote in catalog.Emotes)
        {
            if (emote == null) continue;
            var item = Instantiate(itemPrefab, contentRoot);
            item.Initialize(emote, this);
            itemUIs.Add(item);
        }

        wheel.Initialize(this);
        isBuilt = true;
    }

    // 보유한 이모트를 먼저, 나머지는 가격순으로 표시한다. 같은 조건이면 카탈로그 순서를 유지한다.
    private void SortItems()
    {
        var sorted = itemUIs
            .OrderBy(item => Owns(item.Emote) ? 0 : 1)
            .ThenBy(item => Owns(item.Emote) ? 0 : TryGetPrice(item.Emote, out var price) ? price.Price : int.MaxValue)
            .ToList();
        for (int i = 0; i < sorted.Count; i++)
            sorted[i].transform.SetSiblingIndex(i);
    }

    private void HandleWalletChanged()
    {
        SyncOwnership();
        RefreshAll();
    }

    private void SyncOwnership()
    {
        if (ugs != null && ugs.IsWalletReady && PlayerProfile.RemoveUnownedEmotes(catalog))
            SaveManager.Save();
    }
    #endregion

    #region State
    public bool Owns(EmoteSO emote) => emote != null && PlayerProfile.OwnsEmote(catalog, emote.EmoteId);

    // 장착하지 않았다면 -1
    public int GetSlot(EmoteSO emote) => Owns(emote) ? PlayerProfile.GetEmoteSlot(catalog, emote.EmoteId) : -1;

    public EmoteSO GetEquipped(int slot) => PlayerProfile.GetEquippedEmote(catalog, slot);

    public bool TryGetPrice(EmoteSO emote, out AxeShopPrice price)
    {
        price = null;
        return emote != null && IsShopReady && ugs.TryGetSkinPrice(emote.EmoteId, out price) && price.Currency == Currency;
    }

    public bool CanPurchase(EmoteSO emote) => !IsBusy && emote != null && !Owns(emote) &&
        TryGetPrice(emote, out var price) &&
        ugs.PlayerData.TryGetValue(Currency, out int coins) && coins >= price.Price;
    #endregion

    #region Purchase
    public async void TryPurchase(EmoteSO emote)
    {
        if (!CanPurchase(emote)) return;

        int token = activation;
        isBuying = true;
        SetStatus("Shop_Purchasing", false);
        RefreshAll();

        try
        {
            var result = await ugs.PurchaseSkinAsync(emote.EmoteId);
            if (this == null || !isActiveAndEnabled) return;

            switch (result.status)
            {
                case "purchased":
                    SetStatus("EmoteShop_PurchaseComplete", false);
                    AudioManager.Instance?.PlaySfx2D("CoinPurchase");
                    break;
                case "already_owned":
                    SetStatus("EmoteShop_AlreadyOwned", false);
                    break;
                case "insufficient_funds":
                    SetStatus("Shop_NotEnoughCoins", false);
                    break;
                default:
                    SetStatus("Shop_NoSaleInfo", false);
                    break;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            // 응답만 유실됐을 수 있으므로 서버의 실제 보유 목록으로 결과를 확인한다.
            try
            {
                await ugs.LoadPlayerData();
                if (this != null && isActiveAndEnabled)
                    SetStatus(Owns(emote) ? "Shop_PurchaseRecovered" : "Shop_PurchaseFailed", false);
            }
            catch (Exception refreshError)
            {
                Debug.LogException(refreshError);
                if (this != null)
                {
                    IsShopReady = false;
                    if (isActiveAndEnabled) SetStatus("Shop_VerificationFailed", true);
                }
            }
        }
        finally
        {
            if (this != null)
            {
                isBuying = false;
                if (isActiveAndEnabled)
                {
                    if (token != activation) RetryLoad();
                    else RefreshAll();
                }
            }
        }
    }
    #endregion

    #region Preview
    // 구매 여부와 관계없이 보여 준다. 드래그 중에는 휠을 가리지 않도록 띄우지 않는다.
    public void BeginHover(EmoteShopItemUI item)
    {
        if (dragged == null) preview.Show(item.Emote, (RectTransform)item.transform);
    }

    public void EndHover(EmoteShopItemUI item) => preview.Leave(item.Emote);
    #endregion

    #region Equip
    public void HandleItemClicked(EmoteSO emote)
    {
        AudioManager.Instance?.PlaySfx2D("ui_button");
        Select(emote);
    }

    // 보유 이모트를 선택한 상태라면 그 슬롯에 장착하고, 아니면 슬롯의 이모트를 선택한다.
    public void HandleSlotClicked(int slot)
    {
        EmoteSO equipped = GetEquipped(slot);
        if (Owns(selected) && selected != equipped)
        {
            if (TryEquip(selected, slot)) Select(null);
        }
        else if (equipped != null)
        {
            HandleItemClicked(equipped);
        }
    }

    public bool TryEquip(EmoteSO emote, int slot)
    {
        if (IsBusy || emote == null || !PlayerProfile.EquipEmote(catalog, emote.EmoteId, slot)) return false;

        SaveManager.Save();
        AudioManager.Instance?.PlaySfx2D("EquipItem");
        SetStatus("EmoteShop_Equipped", false);
        return true;
    }

    private void TryUnequip(int slot)
    {
        if (IsBusy || !PlayerProfile.UnequipEmote(catalog, slot)) return;

        SaveManager.Save();
        AudioManager.Instance?.PlaySfx2D("ui_button");
        SetStatus("EmoteShop_Removed", false);
    }

    // sourceSlot은 휠에서 끌기 시작한 슬롯이며 목록에서 시작했다면 -1이다.
    public bool BeginDrag(EmoteSO emote, int sourceSlot, PointerEventData eventData)
    {
        preview.Hide();
        if (dragged != null || IsBusy || emote == null || eventData.button != PointerEventData.InputButton.Left) return false;

        Select(emote);
        if (!Owns(emote))
        {
            SetStatus("EmoteShop_NeedPurchase", false);
            return false;
        }

        dragged = emote;
        dragSourceSlot = sourceSlot;
        dragPointerId = eventData.pointerId;
        dragIcon.sprite = emote.Icon;
        dragIcon.gameObject.SetActive(true);
        Drag(eventData);
        return true;
    }

    public void Drag(PointerEventData eventData)
    {
        if (dragged == null || eventData.pointerId != dragPointerId) return;

        var parent = (RectTransform)dragIcon.rectTransform.parent;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, eventData.position, eventData.pressEventCamera, out Vector2 point))
            dragIcon.rectTransform.localPosition = point;
        wheel.Highlight(wheel.GetSlotAt(eventData));
    }

    public void Drop(PointerEventData eventData)
    {
        if (dragged == null || eventData.pointerId != dragPointerId) return;

        EmoteSO emote = dragged;
        int source = dragSourceSlot;
        int target = wheel.GetSlotAt(eventData);
        bool insideWheel = wheel.Contains(eventData);
        EndDrag();

        if (target >= 0) TryEquip(emote, target);
        // 휠 안의 빈 공간에 놓은 것은 조작 실수로 보고 유지한다.
        else if (source >= 0 && !insideWheel) TryUnequip(source);
    }

    private void EndDrag()
    {
        dragged = null;
        dragSourceSlot = -1;
        if (dragIcon != null) dragIcon.gameObject.SetActive(false);
        if (wheel != null) wheel.Highlight(-1);
    }
    #endregion

    #region View
    private void Select(EmoteSO emote)
    {
        selected = emote;
        RefreshAll();
    }

    private string GetLocalString(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        return LocalizationManager.Instance.GetText(CSV_Type.Shop, id);
    }

    private void SetStatus(string id, bool retry)
    {
        statusText.text = GetLocalString(id);
        retryButton.gameObject.SetActive(retry);
    }

    private void RefreshAll()
    {
        if (!isActiveAndEnabled) return;

        foreach (EmoteShopItemUI item in itemUIs) item.Refresh();
        wheel.Refresh();
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        bool hasPrice = TryGetPrice(selected, out var price);
        bool owned = Owns(selected);

        selectedIcon.sprite = selected != null ? selected.Icon : null;
        selectedIcon.enabled = selectedIcon.sprite != null;
        selectedName.text = selected != null ? selected.DisplayName.ToString() : GetLocalString("EmoteShop_SelectHint");
        selectedCoinIcon.SetActive(selected != null && !owned && hasPrice);

        if (selected == null) selectedState.text = "";
        else if (owned) selectedState.text = GetLocalString(GetSlot(selected) >= 0 ? "Item_Equipped" : "Item_Owned");
        else if (hasPrice) selectedState.text = price.Price.ToString("N0");
        else selectedState.text = GetLocalString(IsShopReady ? "Shop_NoSaleInfo" : "");

        // 다시 조회 버튼과 같은 자리를 쓴다.
        buyButton.gameObject.SetActive(selected != null && !owned && !retryButton.gameObject.activeSelf);
        buyButton.interactable = CanPurchase(selected);
        var label = buyButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.alpha = buyButton.interactable ? 1f : 0.4f;
    }
    #endregion
}

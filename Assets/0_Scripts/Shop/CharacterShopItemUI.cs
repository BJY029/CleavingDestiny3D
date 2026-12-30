using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CharacterShopItemUI : MonoBehaviour
{
    [Header("Info")]
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI priceText;

    [Header("State")]
    [SerializeField] private Button buyButton;
    [SerializeField] private Button equipButton;
    [SerializeField] private GameObject equippedLabel;
    [SerializeField] private GameObject priceGroup;
    [SerializeField] private GameObject soldoutGroup;

    private CharacterSkinSO skin;
    public CharacterSkinSO Skin => skin;
    private CharacterShopController shopController;

    public void Initialize(CharacterSkinSO axeSkin, CharacterShopController controller)
    {
        skin = axeSkin;
        shopController = controller;

        iconImage.sprite = skin.Icon;
        nameText.text = skin.DisplayName;
        priceText.text = LocalizationManager.Instance.GetText(CSV_Type.Shop, "Shop_PriceLoading");

        buyButton.onClick.AddListener(HandleBuyClicked);
        equipButton.onClick.AddListener(HandleEquipClicked);
    }

    public void Refresh()
    {
        if (skin == null) return;
        if (shopController.TryGetPrice(skin, out var price))
            priceText.text = $"{price.Price:N0} Coin";
        // 가격과 구매 가능 여부는 서버 카탈로그만 사용합니다.
        else priceText.text = LocalizationManager.Instance.GetText(CSV_Type.Shop,
            shopController.IsShopReady ? "Shop_PriceUnavailable" : "Shop_PriceLoading");

        CharacterSkinState state = shopController.GetSkinState(skin);

        switch (state)
        {
            case CharacterSkinState.Locked:
                SetLockState();
                break;
            case CharacterSkinState.Owned:
                SetOwnedState();
                break;
            case CharacterSkinState.Equipped:
                SetEquippedState();
                break;
        }

        UpdateLabelAlpha(buyButton);
        UpdateLabelAlpha(equipButton);
    }

    // 버튼 틴트는 배경 이미지에만 적용되므로 비활성 상태를 글자에도 반영합니다.
    private static void UpdateLabelAlpha(Button button)
    {
        var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
        if (label != null) label.alpha = button.interactable ? 1f : 0.4f;
    }

    private void SetLockState()
    {
        equipButton.interactable = false;
        equippedLabel.SetActive(false);
        priceGroup.SetActive(true);
        soldoutGroup.SetActive(false);

        buyButton.interactable = shopController.CanPurchase(skin);
    }

    private void SetOwnedState()
    {
        buyButton.interactable = false;
        equipButton.interactable = !shopController.IsBusy;
        equippedLabel.SetActive(false);

        priceGroup.SetActive(false);
        soldoutGroup.SetActive(true);
    }

    private void SetEquippedState()
    {
        buyButton.interactable = false;
        equipButton.interactable = false;
        equippedLabel.SetActive(true);

        priceGroup.SetActive(false);
        soldoutGroup.SetActive(true);
    }

    private void HandleBuyClicked()
    {
        shopController.TryPurchase(skin);
    }

    private void HandleEquipClicked()
    {
        shopController.TryEquip(skin);
    }

    private void OnDestroy()
    {
        buyButton.onClick.RemoveListener(HandleBuyClicked);
        equipButton.onClick.RemoveListener(HandleEquipClicked);
    }
}

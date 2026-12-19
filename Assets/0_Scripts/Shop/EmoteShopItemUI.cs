using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 이모트 목록의 한 칸. 올려 두면 미리보기를 띄우고, 클릭으로 선택하며, 보유한 이모트는 휠 슬롯으로 끌어다 놓을 수 있다.
public class EmoteShopItemUI : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler,
    IPointerEnterHandler, IPointerExitHandler
{
    private const float LockedIconAlpha = 0.4f;

    [Header("Info")]
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private GameObject priceGroup;
    [SerializeField] private TextMeshProUGUI priceText;

    [Header("State")]
    [SerializeField] private GameObject slotBadge;
    [SerializeField] private TextMeshProUGUI slotNumberText;
    [SerializeField] private GameObject selectedFrame;

    private EmoteShopController shopController;
    public EmoteSO Emote { get; private set; }

    public void Initialize(EmoteSO emote, EmoteShopController controller)
    {
        Emote = emote;
        shopController = controller;
        iconImage.sprite = emote.Icon;
        iconImage.enabled = emote.Icon != null;
    }

    public void Refresh()
    {
        if (Emote == null) return;

        bool owned = shopController.Owns(Emote);
        int slot = shopController.GetSlot(Emote);

        nameText.text = Emote.DisplayName.ToString();
        nameText.alpha = owned ? 1f : 0.6f;
        iconImage.color = new Color(1f, 1f, 1f, owned ? 1f : LockedIconAlpha);

        priceGroup.SetActive(!owned);
        priceText.text = shopController.TryGetPrice(Emote, out var price) ? price.Price.ToString("N0") : "—";

        slotBadge.SetActive(slot >= 0);
        slotNumberText.text = (slot + 1).ToString();
        selectedFrame.SetActive(shopController.Selected == Emote);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!eventData.dragging && eventData.button == PointerEventData.InputButton.Left)
            shopController.HandleItemClicked(Emote);
    }

    public void OnPointerEnter(PointerEventData eventData) => shopController.BeginHover(this);
    public void OnPointerExit(PointerEventData eventData) => shopController.EndHover(this);

    public void OnBeginDrag(PointerEventData eventData) => shopController.BeginDrag(Emote, -1, eventData);
    public void OnDrag(PointerEventData eventData) => shopController.Drag(eventData);
    public void OnEndDrag(PointerEventData eventData) => shopController.Drop(eventData);
}

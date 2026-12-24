using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

// 상점 왼쪽의 이모트 휠. 인게임 휠과 같은 슬롯 프리팹, 순서, 각도를 사용한다.
// 슬롯 이미지가 서로 겹치므로 슬롯별 Raycast 대신 중심에서의 각도로 슬롯을 판정한다.
public class EmoteShopWheelUI : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [SerializeField] private EmoteWheelSlot slotPrefab;
    [SerializeField] private RectTransform ring;
    [SerializeField, Min(1f)] private float slotRadius = 225f;
    [Tooltip("슬롯으로 인정하는 중심에서의 거리 범위 (ring 기준 좌표)")]
    [SerializeField] private float innerRadius = 110f;
    [SerializeField] private float outerRadius = 335f;

    private EmoteShopController shopController;
    private EmoteWheelSlot[] views;
    private int highlighted = -1;

    public void Initialize(EmoteShopController controller)
    {
        shopController = controller;
        views = new EmoteWheelSlot[EmoteLoadout.SlotCount];
        for (int i = 0; i < views.Length; i++)
        {
            float angle = 360f * i / views.Length;
            float radians = angle * Mathf.Deg2Rad;
            var slot = Instantiate(slotPrefab, ring, false);
            var rect = (RectTransform)slot.transform;
            rect.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * slotRadius;
            rect.localRotation = Quaternion.Euler(0f, 0f, -angle);
            slot.Initialize(angle);
            views[i] = slot;
        }
    }

    public void Refresh()
    {
        if (views == null) return;
        for (int i = 0; i < views.Length; i++)
        {
            views[i].Bind(shopController.GetEquipped(i));
            if (i == highlighted) views[i].SetHighlighted(true);
        }
    }

    public void Highlight(int slot)
    {
        if (views == null || highlighted == slot) return;

        int previous = highlighted;
        highlighted = slot;
        if (previous >= 0)
        {
            views[previous].SetHighlighted(false);
            // 빈 슬롯의 흐린 색을 되돌린다.
            views[previous].Bind(shopController.GetEquipped(previous));
        }
        if (slot >= 0) views[slot].SetHighlighted(true);
    }

    // 슬롯 위가 아니면 -1
    public int GetSlotAt(PointerEventData eventData)
    {
        if (!TryGetLocalPoint(eventData.position, eventData.pressEventCamera, out Vector2 point)) return -1;
        float distance = point.magnitude;
        if (distance < innerRadius || distance > outerRadius) return -1;

        float width = 360f / EmoteLoadout.SlotCount;
        float angle = Mathf.Atan2(point.x, point.y) * Mathf.Rad2Deg;
        return Mathf.FloorToInt(Mathf.Repeat(angle + width * 0.5f, 360f) / width) % EmoteLoadout.SlotCount;
    }

    public bool Contains(PointerEventData eventData) =>
        TryGetLocalPoint(eventData.position, eventData.pressEventCamera, out Vector2 point) && point.magnitude <= outerRadius;

    private bool TryGetLocalPoint(Vector2 position, Camera eventCamera, out Vector2 point) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle(ring, position, eventCamera, out point);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.dragging || eventData.button != PointerEventData.InputButton.Left) return;
        int slot = GetSlotAt(eventData);
        if (slot >= 0) shopController.HandleSlotClicked(slot);
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        // 드래그 임계 거리만큼 움직인 뒤에 호출되므로 처음 누른 위치로 슬롯을 찾는다.
        if (!TryGetPressedSlot(eventData, out int slot)) return;
        shopController.BeginDrag(shopController.GetEquipped(slot), slot, eventData);
    }

    private bool TryGetPressedSlot(PointerEventData eventData, out int slot)
    {
        Vector2 current = eventData.position;
        eventData.position = eventData.pressPosition;
        slot = GetSlotAt(eventData);
        eventData.position = current;
        return slot >= 0;
    }

    public void OnDrag(PointerEventData eventData) => shopController.Drag(eventData);
    public void OnEndDrag(PointerEventData eventData) => shopController.Drop(eventData);
}

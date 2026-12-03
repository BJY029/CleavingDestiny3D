using System;
using UnityEngine;

public class EmoteWheelCanvasController : MonoBehaviour
{
    [Serializable]
    private class Slot
    {
        public int emoteId = -1;
        public string label;
        public Sprite icon;
    }

    public static EmoteWheelCanvasController instance;

    [SerializeField] private GameObject EmoteWheelBG;
    [SerializeField] private RectTransform EmoteWheelMR;
    [SerializeField] private EmoteWheelSlot SlotPrefab;
    [SerializeField] private RectTransform pointer;
    [SerializeField] private Slot[] slots;
    [SerializeField, Min(1f)] private float slotRadius = 225f;
    [SerializeField, Min(0f)] private float deadZone = 36f; //이모트 선택으로 간주하는 범위

    private EmoteWheelSlot[] views;
    private Canvas canvas;
    private Vector2 pointerPosition;
    private int selectedIndex = -1;

    public bool IsOpen => isActiveAndEnabled && EmoteWheelBG != null && EmoteWheelBG.activeInHierarchy;
    public int SelectedEmoteId => selectedIndex >= 0 ? slots[selectedIndex].emoteId : -1;

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            enabled = false;
            return;
        }

        instance = this;
        canvas = GetComponent<Canvas>();
        Close();
        //인스턴스 초기화 하고 닫기


        if (EmoteWheelBG == null || EmoteWheelMR == null || SlotPrefab == null || slots == null || slots.Length == 0)
        {
            Debug.LogError("The emote wheel is missing its panel, ring, slot prefab, or slots.", this);
            return;
        }

        //각 슬롯을 저장할 배열 초기화
        views = new EmoteWheelSlot[slots.Length];
        //슬롯 길이만큼
        for (int i = 0; i < slots.Length; i++)
        {
            //각 슬롯의 위치 계산을 위해 각도 계산
            float angle = 360f * i / slots.Length;
            float radians = angle * Mathf.Deg2Rad;
            //슬롯 생성
            var slot = Instantiate(SlotPrefab, EmoteWheelMR, false);
            //슬롯 위치 초기화
            var rect = (RectTransform)slot.transform;
            rect.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * slotRadius;
            rect.localRotation = Quaternion.Euler(0f, 0f, -angle);

            //슬롯 데이터 초기화 및 배열에 추가
            var data = slots[i];
            slot.Bind(data?.label, data?.icon, data != null && data.emoteId >= 0, angle);
            views[i] = slot;
        }

        if (pointer != null) pointer.SetAsLastSibling();
    }

    public bool TryOpen()
    {
        if (!isActiveAndEnabled || views == null) return false;
        ResetSelection();
        EmoteWheelBG.SetActive(true);
        return IsOpen;
    }

    //마우스 이동량을 받아 휠에서 어느 슬롯을 강조할지 결정하는 함수
    public void MoveSelection(Vector2 mouseDelta)
    {
        if (!IsOpen) return;

        float scale = canvas != null ? Mathf.Max(canvas.scaleFactor, 0.01f) : 1f;
        pointerPosition = Vector2.ClampMagnitude(pointerPosition + mouseDelta / scale, slotRadius);
        if (pointer != null) pointer.anchoredPosition = pointerPosition;

        int index = -1;
        //마우스가 deadzone 바깥에 있는 경우 
        if (pointerPosition.sqrMagnitude > deadZone * deadZone)
        {
            //중심에서 포인터까지의 방향을 각도로 바꾸어서 360도를 슬롯 개수만큼 나눈 구간 중 어디에 해당하는지 찾는다.
            float width = 360f / views.Length;
            float angle = Mathf.Atan2(pointerPosition.x, pointerPosition.y) * Mathf.Rad2Deg;
            int sector = Mathf.FloorToInt(Mathf.Repeat(angle + width * 0.5f, 360f) / width) % views.Length;
            if (slots[sector] != null && slots[sector].emoteId >= 0) index = sector;
        }

        SetSelection(index);
    }

    private void ResetSelection() => Close();

    //이모트 휠 닫기
    public void Close()
    {
        SetSelection(-1);
        pointerPosition = Vector2.zero;
        if (pointer != null) pointer.anchoredPosition = Vector2.zero;
        if (EmoteWheelBG != null) EmoteWheelBG.SetActive(false);
    }

    private void SetSelection(int index)
    {
        //이미 해당 인덱스가 선택된 상태인 경우
        if (selectedIndex == index) return;
        //기존에 선택하고 있었던 슬롯에 대해서 하이라이트 해제 처리 
        if (selectedIndex >= 0) views[selectedIndex].SetHighlighted(false);
        //넘어온 인덱스로 선택 인덱스 업데이트
        selectedIndex = index;
        //해당 인덱스에 해당하는 슬롯에 대해 하이라이트 처리
        if (selectedIndex >= 0) views[selectedIndex].SetHighlighted(true);
    }

    private void OnDisable() => Close();

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}

using System.Collections.Generic;
using UnityEngine;

public class EmoteWheelCanvasController : MonoBehaviour
{
    public const int SlotCount = 5;

    public static EmoteWheelCanvasController instance;

    [SerializeField] private GameObject EmoteWheelBG;
    [SerializeField] private RectTransform EmoteWheelMR;
    [SerializeField] private EmoteWheelSlot SlotPrefab;
    [SerializeField] private RectTransform pointer;
    [SerializeField] private EmoteCatalogSO catalog;
    [SerializeField, Min(1f)] private float slotRadius = 225f;
    [SerializeField, Min(0f)] private float deadZone = 36f; //이모트 선택으로 간주하는 범위

    private readonly EmoteSO[] equipped = new EmoteSO[SlotCount];
    private EmoteWheelSlot[] views;
    private Canvas canvas;
    private Vector2 pointerPosition;
    private int selectedIndex = -1;

    public bool IsOpen => isActiveAndEnabled && EmoteWheelBG != null && EmoteWheelBG.activeInHierarchy;
    public string SelectedEmoteId => selectedIndex >= 0 ? equipped[selectedIndex].EmoteId : null;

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


        if (EmoteWheelBG == null || EmoteWheelMR == null || SlotPrefab == null || catalog == null)
        {
            Debug.LogError("The emote wheel is missing its panel, ring, slot prefab, or catalog.", this);
            return;
        }

        //각 슬롯을 저장할 배열 초기화
        views = new EmoteWheelSlot[SlotCount];
        for (int i = 0; i < SlotCount; i++)
        {
            //각 슬롯의 위치 계산을 위해 각도 계산
            float angle = 360f * i / SlotCount;
            float radians = angle * Mathf.Deg2Rad;
            //슬롯 생성
            var slot = Instantiate(SlotPrefab, EmoteWheelMR, false);
            //슬롯 위치 초기화
            var rect = (RectTransform)slot.transform;
            rect.anchoredPosition = new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * slotRadius;
            rect.localRotation = Quaternion.Euler(0f, 0f, -angle);

            slot.Initialize(angle);
            views[i] = slot;
        }

        SetLoadout(catalog.DefaultLoadout);

        if (pointer != null) pointer.SetAsLastSibling();
    }

    //휠에 장착할 이모트를 교체한다. 부족한 칸은 빈 슬롯으로 남는다.
    public void SetLoadout(IReadOnlyList<EmoteSO> emotes)
    {
        Close();
        for (int i = 0; i < SlotCount; i++)
            equipped[i] = emotes != null && i < emotes.Count ? emotes[i] : null;
    }

    public bool TryOpen()
    {
        if (!isActiveAndEnabled || views == null) return false;
        ResetSelection();
        //열 때마다 갱신해서 언어 변경을 반영한다.
        for (int i = 0; i < SlotCount; i++) views[i].Bind(equipped[i]);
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
            if (equipped[sector] != null) index = sector;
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

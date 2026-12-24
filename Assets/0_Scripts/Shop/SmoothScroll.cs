using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// ScrollRect의 마우스 휠 이동을 목표 위치까지 부드럽게 보간합니다. 세로 스크롤이 켜져 있으면 세로, 아니면 가로로 움직입니다.
// 휠을 내리면 다음 항목(오른쪽/아래), 올리면 이전 항목(왼쪽/위)이 보입니다.
[RequireComponent(typeof(ScrollRect))]
public class SmoothScroll : MonoBehaviour, IScrollHandler, IBeginDragHandler
{
    [Tooltip("휠 한 칸당 이동 거리(px). 기본값은 상점 카드 한 장 + 간격입니다.")]
    [SerializeField] private float pixelsPerTick = 256f;
    [Tooltip("목표 위치에 도달하는 데 걸리는 대략적인 시간(초). 클수록 부드럽고 느립니다.")]
    [SerializeField] private float smoothTime = 0.12f;

    private const float ExternalMoveTolerance = 1f;
    private const float ArriveDistance = 0.5f;

    private ScrollRect scrollRect;
    private bool isScrolling;
    // 시작 지점(왼쪽/위쪽 끝)을 0으로 하는 스크롤 위치(px)
    private float current, target, velocity;

    private float ScrollableLength => scrollRect.vertical
        ? scrollRect.content.rect.height - scrollRect.viewport.rect.height
        : scrollRect.content.rect.width - scrollRect.viewport.rect.width;

    // ScrollRect의 세로 정규화 위치는 위쪽 끝이 1이다.
    private float NormalizedPosition
    {
        get => scrollRect.vertical ? 1f - scrollRect.verticalNormalizedPosition : scrollRect.horizontalNormalizedPosition;
        set
        {
            if (scrollRect.vertical) scrollRect.verticalNormalizedPosition = 1f - value;
            else scrollRect.horizontalNormalizedPosition = value;
        }
    }

    private void Awake()
    {
        scrollRect = GetComponent<ScrollRect>();
        // 휠 처리는 이 컴포넌트가 전담합니다. 드래그와 스크롤바는 ScrollRect가 그대로 처리합니다.
        scrollRect.scrollSensitivity = 0f;
    }

    private void OnDisable() => isScrolling = false;

    public void OnBeginDrag(PointerEventData eventData) => isScrolling = false;

    public void OnScroll(PointerEventData eventData)
    {
        float length = ScrollableLength;
        if (length <= 0f) return;

        // 입력 모듈마다 다른 배율을 제거해 휠 칸 수로 변환
        var module = EventSystem.current != null ? EventSystem.current.currentInputModule : null;
        Vector2 ticks = module != null
            ? module.ConvertPointerEventScrollDeltaToTicks(eventData.scrollDelta)
            : eventData.scrollDelta;
        float tick = Mathf.Abs(ticks.y) >= Mathf.Abs(ticks.x) ? ticks.y : ticks.x;
        if (Mathf.Approximately(tick, 0f)) return;

        if (!isScrolling)
        {
            current = target = NormalizedPosition * length;
            velocity = 0f;
            isScrolling = true;
        }

        scrollRect.StopMovement();
        target = Mathf.Clamp(target - tick * pixelsPerTick, 0f, length);
    }

    private void Update()
    {
        if (!isScrolling) return;

        float length = ScrollableLength;
        // 스크롤바 조작 등으로 위치가 바뀌었으면 보간을 중단
        if (length <= 0f || Mathf.Abs(NormalizedPosition * length - current) > ExternalMoveTolerance)
        {
            isScrolling = false;
            return;
        }

        target = Mathf.Min(target, length);
        current = Mathf.SmoothDamp(current, target, ref velocity, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        if (Mathf.Abs(target - current) < ArriveDistance)
        {
            current = target;
            isScrolling = false;
        }

        NormalizedPosition = current / length;
    }
}

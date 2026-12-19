using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// 가로 ScrollRect의 마우스 휠 이동을 목표 위치까지 부드럽게 보간합니다.
// 휠을 내리면 콘텐츠가 왼쪽으로(다음 항목), 올리면 오른쪽으로(이전 항목) 이동합니다.
[RequireComponent(typeof(ScrollRect))]
public class SmoothHorizontalScroll : MonoBehaviour, IScrollHandler, IBeginDragHandler
{
    [Tooltip("휠 한 칸당 이동 거리(px). 기본값은 상점 카드 한 장 + 간격입니다.")]
    [SerializeField] private float pixelsPerTick = 256f;
    [Tooltip("목표 위치에 도달하는 데 걸리는 대략적인 시간(초). 클수록 부드럽고 느립니다.")]
    [SerializeField] private float smoothTime = 0.12f;

    private const float ExternalMoveTolerance = 1f;
    private const float ArriveDistance = 0.5f;

    private ScrollRect scrollRect;
    private bool isScrolling;
    // 왼쪽 끝을 0으로 하는 스크롤 위치(px)
    private float current, target, velocity;

    private float ScrollableWidth => scrollRect.content.rect.width - scrollRect.viewport.rect.width;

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
        float width = ScrollableWidth;
        if (width <= 0f) return;

        // 입력 모듈마다 다른 배율을 제거해 휠 칸 수로 변환
        var module = EventSystem.current != null ? EventSystem.current.currentInputModule : null;
        Vector2 ticks = module != null
            ? module.ConvertPointerEventScrollDeltaToTicks(eventData.scrollDelta)
            : eventData.scrollDelta;
        float tick = Mathf.Abs(ticks.y) >= Mathf.Abs(ticks.x) ? ticks.y : ticks.x;
        if (Mathf.Approximately(tick, 0f)) return;

        if (!isScrolling)
        {
            current = target = scrollRect.horizontalNormalizedPosition * width;
            velocity = 0f;
            isScrolling = true;
        }

        scrollRect.StopMovement();
        target = Mathf.Clamp(target - tick * pixelsPerTick, 0f, width);
    }

    private void Update()
    {
        if (!isScrolling) return;

        float width = ScrollableWidth;
        // 스크롤바 조작 등으로 위치가 바뀌었으면 보간을 중단
        if (width <= 0f || Mathf.Abs(scrollRect.horizontalNormalizedPosition * width - current) > ExternalMoveTolerance)
        {
            isScrolling = false;
            return;
        }

        target = Mathf.Min(target, width);
        current = Mathf.SmoothDamp(current, target, ref velocity, smoothTime, Mathf.Infinity, Time.unscaledDeltaTime);
        if (Mathf.Abs(target - current) < ArriveDistance)
        {
            current = target;
            isScrolling = false;
        }

        scrollRect.horizontalNormalizedPosition = current / width;
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 이모트 칸 옆에 뜨는 미리보기 창. 표시 시점과 위치만 담당하고 재생은 EmotePreviewStage가 한다.
public class EmotePreviewPopup : MonoBehaviour
{
    [SerializeField] private EmotePreviewStage stage;
    [SerializeField] private RectTransform window;
    [SerializeField] private RawImage view;
    [SerializeField] private TextMeshProUGUI nameText;

    [Tooltip("마우스가 스쳐 지나갈 때 창이 깜빡이지 않도록 기다리는 시간")]
    [SerializeField] private float showDelay = 0.2f;
    [Tooltip("칸 사이의 빈틈을 지날 때 창이 닫히지 않도록 기다리는 시간")]
    [SerializeField] private float hideDelay = 0.1f;
    [SerializeField] private float gap = 12f;

    private EmoteSO target;
    private RectTransform anchor;
    private Vector3 anchorPosition;
    private float timer;
    private bool isLeaving;

    public bool IsVisible => window.gameObject.activeSelf;

    private void Awake() => window.gameObject.SetActive(false);
    private void OnDisable() => Hide();

    public void Show(EmoteSO emote, RectTransform item)
    {
        if (emote == null || emote.Main == null) return;

        bool changed = target != emote;
        target = emote;
        anchor = item;
        anchorPosition = item.position;
        isLeaving = false;
        timer = 0f;
        if (IsVisible && changed) Open();
    }

    public void Leave(EmoteSO emote)
    {
        if (target != emote) return;
        isLeaving = true;
        timer = 0f;
    }

    public void Hide()
    {
        target = null;
        anchor = null;
        Close();
    }

    private void Update()
    {
        if (target == null) return;

        // 스크롤로 칸이 움직이는 동안에는 닫고, 멈추면 다시 띄운다.
        if (anchor.position != anchorPosition)
        {
            anchorPosition = anchor.position;
            timer = 0f;
            Close();
        }

        timer += Time.unscaledDeltaTime;
        if (isLeaving)
        {
            if (!IsVisible || timer >= hideDelay) Hide();
        }
        else if (!IsVisible && timer >= showDelay)
        {
            Open();
        }
    }

    private void Open()
    {
        nameText.text = target.DisplayName.ToString();
        view.texture = stage.Play(target);
        Place();
        window.gameObject.SetActive(true);
    }

    private void Close()
    {
        if (window != null) window.gameObject.SetActive(false);
        if (stage != null) stage.Stop();
    }

    // 칸 오른쪽에 두고, 상점 영역을 벗어나면 왼쪽으로 옮긴다.
    private void Place()
    {
        var area = (RectTransform)window.parent;
        Bounds item = RectTransformUtility.CalculateRelativeRectTransformBounds(area, anchor);
        Rect limit = area.rect;
        Vector2 size = window.rect.size;

        float x = item.max.x + gap + size.x * 0.5f;
        if (x + size.x * 0.5f > limit.xMax) x = item.min.x - gap - size.x * 0.5f;
        float y = Mathf.Clamp(item.center.y, limit.yMin + size.y * 0.5f, limit.yMax - size.y * 0.5f);
        window.localPosition = new Vector3(x, y, 0f);
    }
}

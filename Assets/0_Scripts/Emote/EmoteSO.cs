using UnityEngine;

[CreateAssetMenu(fileName = "EmoteSO", menuName = "Scriptable Objects/EmoteSO")]
public class EmoteSO : ScriptableObject
{
    [Header("Identity")]
    [Tooltip("네트워크 전송 및 보유/장착 데이터에 쓰이는 고유 ID. 출시 후에는 변경하지 않는다.")]
    [SerializeField] private string emoteId;
    [SerializeField] private LocalizedString displayName = new(CSV_Type.Emote, "");
    [SerializeField] private Sprite icon;

    [Header("Animation")]
    [Tooltip("본 동작 전에 한 번 재생할 클립 (선택)")]
    [SerializeField] private AnimationClip intro;
    [SerializeField] private AnimationClip main;
    [Tooltip("본 동작 후에 한 번 재생할 클립 (선택, 반복 이모트에서는 사용하지 않음)")]
    [SerializeField] private AnimationClip outro;
    [Tooltip("취소할 때까지 Main을 반복한다. Main 클립의 Loop Time도 켜야 한다.")]
    [SerializeField] private bool loop;

    [Header("Preview")]
    [Tooltip("상점 미리보기와 아이콘의 카메라 각도. X는 내려다보는 각도, Y는 좌우 각도.")]
    [SerializeField] private Vector2 previewAngle = new(8f, 20f);

    public string EmoteId => emoteId;
    public LocalizedString DisplayName => displayName;
    public Sprite Icon => icon;
    public AnimationClip Intro => intro;
    public AnimationClip Main => main;
    public AnimationClip Outro => outro;
    public bool Loop => loop;
    public Vector2 PreviewAngle => previewAngle;
}

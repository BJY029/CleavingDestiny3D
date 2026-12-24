using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Image))]
public class EmoteWheelSlot : MonoBehaviour
{
    [SerializeField] private Image background;
    [SerializeField] private Sprite highlightedSprite;
    [SerializeField] private RectTransform content;
    [SerializeField] private TMP_Text label;
    [SerializeField] private Image icon;

    private Sprite normalSprite;
    private Color normalColor;

    //휠이 꺼진 상태에서 생성되므로 Awake 대신 휠이 직접 호출한다.
    public void Initialize(float angle)
    {
        if (background == null) background = GetComponent<Image>();
        normalSprite = background.sprite;
        normalColor = background.color;
        //슬롯은 회전해 있으므로 내용물은 반대로 돌려 바로 세운다.
        if (content != null) content.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    public void Bind(EmoteSO emote)
    {
        Sprite displayIcon = emote != null ? emote.Icon : null;
        if (label != null)
        {
            label.text = emote != null ? emote.DisplayName.ToString() : string.Empty;
            label.rectTransform.anchoredPosition = new Vector2(0f, displayIcon == null ? 0f : -38f);
        }
        if (icon != null)
        {
            icon.sprite = displayIcon;
            icon.enabled = displayIcon != null;
        }

        background.color = emote != null
            ? normalColor
            : new Color(normalColor.r, normalColor.g, normalColor.b, normalColor.a * 0.42f);
    }

    public void SetHighlighted(bool highlighted)
    {
        background.sprite = highlighted && highlightedSprite != null ? highlightedSprite : normalSprite;
        background.color = highlighted && highlightedSprite == null ? Color.Lerp(normalColor, Color.white, 0.5f) : normalColor;
    }
}

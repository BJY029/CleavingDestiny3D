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

    public void Bind(string displayName, Sprite displayIcon, bool available, float angle)
    {
        if (background == null) background = GetComponent<Image>();
        normalSprite = background.sprite;
        normalColor = background.color;
        if (content != null) content.localRotation = Quaternion.Euler(0f, 0f, angle);
        if (label != null)
        {
            label.text = available ? displayName : string.Empty;
            label.rectTransform.anchoredPosition = new Vector2(0f, displayIcon == null ? 0f : -26f);
        }
        if (icon != null)
        {
            icon.sprite = displayIcon;
            icon.enabled = available && displayIcon != null;
        }

        if (!available) background.color = new Color(normalColor.r, normalColor.g, normalColor.b, normalColor.a * 0.42f);
    }

    public void SetHighlighted(bool highlighted)
    {
        background.sprite = highlighted && highlightedSprite != null ? highlightedSprite : normalSprite;
        background.color = highlighted && highlightedSprite == null ? Color.Lerp(normalColor, Color.white, 0.5f) : normalColor;
    }
}

using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MatchHistoryItemUI : MonoBehaviour
{
    private static readonly Color NormalBgColor = new Color(0.071f, 0.110f, 0.188f, 0.50f);
    private static readonly Color SelectedBgColor = new Color(0.106f, 0.165f, 0.275f, 0.90f);

    [SerializeField] private Button selectButton;
    [SerializeField] private Image backgroundImage;
    [SerializeField] private Image accentStripImage;
    [SerializeField] private Image selectedBorderImage;
    [SerializeField] private TextMeshProUGUI resultText;
    [SerializeField] private TextMeshProUGUI modeText;
    [SerializeField] private TextMeshProUGUI opponentText;
    [SerializeField] private TextMeshProUGUI metaText;
    [SerializeField] private TextMeshProUGUI dateText;

    private Action onClickCallback;

    private void Awake()
    {
        if (selectButton != null)
        {
            selectButton.onClick.RemoveAllListeners();
            selectButton.onClick.AddListener(HandleClicked);
        }
    }

    public void Bind(
        MatchHistoryEntry entry,
        bool selected,
        string resultLabel,
        Color accentColor,
        string modeLabel,
        string opponentLabel,
        string metaLabel,
        string dateLabel,
        Action onClick)
    {
        onClickCallback = onClick;

        if (selectButton != null)
        {
            selectButton.onClick.RemoveAllListeners();
            selectButton.onClick.AddListener(HandleClicked);
        }

        if (resultText != null)
        {
            resultText.text = resultLabel;
            resultText.color = accentColor;
        }

        if (accentStripImage != null)
            accentStripImage.color = accentColor;

        if (modeText != null)
            modeText.text = modeLabel;

        if (opponentText != null)
            opponentText.text = opponentLabel;

        if (metaText != null)
            metaText.text = metaLabel;

        if (dateText != null)
            dateText.text = dateLabel;

        SetSelected(selected);
    }

    public void SetSelected(bool selected)
    {
        if (selectedBorderImage != null)
            selectedBorderImage.gameObject.SetActive(selected);

        if (backgroundImage != null)
            backgroundImage.color = selected ? SelectedBgColor : NormalBgColor;
    }

    private void HandleClicked()
    {
        if (AudioManager.Instance != null)
            AudioManager.Instance.PlaySfx2D("ui_button");

        onClickCallback?.Invoke();
    }
}

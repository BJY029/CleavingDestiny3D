using UnityEngine;
using TMPro;

public class LobbyUIManager : MonoBehaviour
{
	//�̱���
	public static LobbyUIManager instance;

	private void Awake()
	{
		if (instance == null)
		{
			instance = this;
		}
		else if (instance != this)
		{
			return;
		}

		if (isConnectedUI != null)
			isConnectedText = isConnectedUI.GetComponentInChildren<TextMeshProUGUI>();
		if (NicknameUI != null)
			NicknameText = NicknameUI.GetComponentInChildren<TextMeshProUGUI>();

		setConnectedText("Disconnected");
		setNickname(string.Empty);
	}

	//�г��Ӱ� ���� ������ ǥ���ϱ�
	[Header("UI Elements")]
	public GameObject isConnectedUI;
	public GameObject NicknameUI;
	
	TextMeshProUGUI isConnectedText;
	TextMeshProUGUI NicknameText;

	public void setConnectedText(string text)
	{
		if (isConnectedText == null && isConnectedUI != null)
		{
			isConnectedText = isConnectedUI.GetComponentInChildren<TextMeshProUGUI>();
		}
		if (isConnectedText != null)
			isConnectedText.text = text;
	}

	public void setNickname(string name)
	{
		if (NicknameText == null && NicknameUI != null)
		{
			NicknameText = NicknameUI.GetComponentInChildren<TextMeshProUGUI>();
		}
		if (NicknameText != null)
			NicknameText.text = "Nickname : " + name;
	}
}

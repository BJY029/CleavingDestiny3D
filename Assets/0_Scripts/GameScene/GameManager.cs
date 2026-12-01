using System;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

public class GameManager : MonoBehaviour
{
	public static GameManager Instance;

	public PlayerSetting playerDefaultSetting;
	public RoomSetting roomDefaultSetting;

	public int maxRoomPlayerCount = 2;
	public bool isSoloPlay = false;
	public bool isStartingSolo = false;
	public bool isTutorial = false;

	private string customNickname;
	private SteamManager subscribedSteamManager;

	public event Action<string> OnNicknameChanged;

	public string Nickname => !string.IsNullOrEmpty(customNickname) ? customNickname : GetFallbackLocalNickname();

	private void Awake()
	{
		if (Instance == null)
		{
			Instance = this;
			DontDestroyOnLoad(this.gameObject);
		}
		else
		{
			Destroy(this.gameObject);
			return;
		}
		Init();
	}

	public GameObject playerObj;
	public string nextScene;
	public bool hasStoryPlayed = false;

	void Init()
	{
		nextScene = "";

		subscribedSteamManager = SteamManager.Instance;
		if (subscribedSteamManager != null)
		{
			subscribedSteamManager.OnNicknameChanged += HandleSteamNicknameChanged;
		}

		SyncLocalNickname();
	}

	private void OnDestroy()
	{
		if (subscribedSteamManager != null)
		{
			subscribedSteamManager.OnNicknameChanged -= HandleSteamNicknameChanged;
			subscribedSteamManager = null;
		}

		if (Instance == this)
		{
			Instance = null;
		}
	}

	private void HandleSteamNicknameChanged(string newName)
	{
		customNickname = newName ?? string.Empty;
		PhotonNetwork.NickName = customNickname;
		OnNicknameChanged?.Invoke(Nickname);
	}

	public void SyncLocalNickname()
	{
		if (subscribedSteamManager == null)
		{
			subscribedSteamManager = SteamManager.Instance;
			if (subscribedSteamManager != null)
			{
				subscribedSteamManager.OnNicknameChanged += HandleSteamNicknameChanged;
			}
		}

		string previousCustomNickname = customNickname;
		if (subscribedSteamManager != null && subscribedSteamManager.TryGetNickname(out string steamName))
		{
			customNickname = steamName;
		}
		else
		{
			customNickname = string.Empty;
		}

		PhotonNetwork.NickName = customNickname;

		if (previousCustomNickname != customNickname)
		{
			OnNicknameChanged?.Invoke(Nickname);
		}
	}

	private string GetFallbackLocalNickname()
	{
		if (PhotonNetwork.LocalPlayer != null && PhotonNetwork.LocalPlayer.ActorNumber > 0)
		{
			return $"Player{PhotonNetwork.LocalPlayer.ActorNumber}";
		}

		return "Guest";
	}

	public string GetPlayerNickname(Player player, string fallbackName = null)
	{
		if (player == null) return fallbackName ?? string.Empty;

		if (player.IsLocal && !string.IsNullOrEmpty(customNickname))
			return customNickname;

		if (!string.IsNullOrWhiteSpace(player.NickName))
			return player.NickName;

		return !string.IsNullOrEmpty(fallbackName) ? fallbackName : $"Player_{player.ActorNumber}";
	}

	public string GetPlayerNickname(int actorNumber, string fallbackName = null)
	{
		if (PlayerManager.Instance != null &&
			PlayerManager.Instance.Players != null &&
			PlayerManager.Instance.Players.TryGetValue(actorNumber, out RuntimePlayerInfo playerInfo) &&
			!string.IsNullOrWhiteSpace(playerInfo.playerName))
		{
			return playerInfo.playerName;
		}

		Player player = PhotonNetwork.CurrentRoom?.GetPlayer(actorNumber);
		if (player != null)
			return GetPlayerNickname(player, fallbackName);

		return !string.IsNullOrEmpty(fallbackName) ? fallbackName : $"Player_{actorNumber}";
	}

	public static string ResolvePlayerNickname(Player player, string fallbackName = null)
	{
		if (Instance != null)
			return Instance.GetPlayerNickname(player, fallbackName);

		if (player == null) return fallbackName ?? string.Empty;
		if (!string.IsNullOrWhiteSpace(player.NickName)) return player.NickName;
		return !string.IsNullOrEmpty(fallbackName) ? fallbackName : $"Player_{player.ActorNumber}";
	}

	public static string ResolvePlayerNickname(int actorNumber, string fallbackName = null)
	{
		if (Instance != null)
			return Instance.GetPlayerNickname(actorNumber, fallbackName);

		if (PlayerManager.Instance != null &&
			PlayerManager.Instance.Players != null &&
			PlayerManager.Instance.Players.TryGetValue(actorNumber, out RuntimePlayerInfo playerInfo) &&
			!string.IsNullOrWhiteSpace(playerInfo.playerName))
		{
			return playerInfo.playerName;
		}

		Player player = PhotonNetwork.CurrentRoom?.GetPlayer(actorNumber);
		if (player != null && !string.IsNullOrWhiteSpace(player.NickName))
			return player.NickName;

		return !string.IsNullOrEmpty(fallbackName) ? fallbackName : $"Player_{actorNumber}";
	}
}

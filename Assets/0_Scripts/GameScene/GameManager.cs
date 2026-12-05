using System;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.SceneManagement;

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
	public event Action<string> OnRoomInviteReceived;

	public string Nickname => !string.IsNullOrEmpty(customNickname) ? customNickname : GetFallbackLocalNickname();
	public bool CanUseSteamInvite => subscribedSteamManager != null && subscribedSteamManager.IsSteamInitialized;
	public string PendingInviteRoomCode { get; private set; }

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

		SubscribeToSteamManager(SteamManager.Instance);

		if (subscribedSteamManager != null &&
			SceneManager.GetActiveScene().name == CommonDefine.LOBBYSCENE &&
			subscribedSteamManager.TryGetLaunchInviteRoomCode(out string launchCode))
		{
			PendingInviteRoomCode = launchCode;
		}

		SyncLocalNickname();
	}

	private void OnDestroy()
	{
		if (subscribedSteamManager != null)
		{
			subscribedSteamManager.OnNicknameChanged -= HandleSteamNicknameChanged;
			subscribedSteamManager.OnRoomInviteReceived -= HandleSteamRoomInviteReceived;
			subscribedSteamManager = null;
		}

		if (Instance == this)
		{
			Instance = null;
		}
	}

	private void SubscribeToSteamManager(SteamManager steam)
	{
		if (steam == null || subscribedSteamManager == steam) return;

		if (subscribedSteamManager != null)
		{
			subscribedSteamManager.OnNicknameChanged -= HandleSteamNicknameChanged;
			subscribedSteamManager.OnRoomInviteReceived -= HandleSteamRoomInviteReceived;
		}

		subscribedSteamManager = steam;
		subscribedSteamManager.OnNicknameChanged += HandleSteamNicknameChanged;
		subscribedSteamManager.OnRoomInviteReceived += HandleSteamRoomInviteReceived;
	}

	private void HandleSteamNicknameChanged(string newName)
	{
		customNickname = newName ?? string.Empty;
		PhotonNetwork.NickName = customNickname;
		OnNicknameChanged?.Invoke(Nickname);
	}

	private void HandleSteamRoomInviteReceived(string roomCode)
	{
		if (string.IsNullOrWhiteSpace(roomCode)) return;

		if (SceneManager.GetActiveScene().name != CommonDefine.LOBBYSCENE ||
			isSoloPlay || isStartingSolo || PhotonNetwork.OfflineMode)
		{
			Debug.Log($"[GameManager] 인게임 또는 솔로 상태이므로 Steam 방 초대({roomCode})를 무시합니다.");
			return;
		}

		PendingInviteRoomCode = roomCode;
		OnRoomInviteReceived?.Invoke(roomCode);
	}

	public void SyncLocalNickname()
	{
		if (subscribedSteamManager == null)
		{
			SubscribeToSteamManager(SteamManager.Instance);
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

	public bool SetRoomInvitePresence(string roomCode)
	{
		if (subscribedSteamManager == null)
		{
			SubscribeToSteamManager(SteamManager.Instance);
		}

		return subscribedSteamManager != null && subscribedSteamManager.SetRoomInvitePresence(roomCode);
	}

	public void ClearRoomInvitePresence()
	{
		subscribedSteamManager?.ClearRoomInvitePresence();
	}

	public bool OpenRoomInviteOverlay(string roomCode)
	{
		if (subscribedSteamManager == null)
		{
			SubscribeToSteamManager(SteamManager.Instance);
		}

		return subscribedSteamManager != null && subscribedSteamManager.OpenRoomInviteOverlay(roomCode);
	}

	public bool TryConsumePendingInvite(out string roomCode)
	{
		if (string.IsNullOrEmpty(PendingInviteRoomCode))
		{
			roomCode = null;
			return false;
		}

		roomCode = PendingInviteRoomCode;
		PendingInviteRoomCode = null;
		return true;
	}

	public void ClearPendingInvite()
	{
		PendingInviteRoomCode = null;
	}

#if UNITY_EDITOR
	public void SimulateRoomInvite(string roomCode)
	{
		if (SteamManager.TryParseRoomCode($"+room {roomCode}", out string parsed))
		{
			HandleSteamRoomInviteReceived(parsed);
		}
	}
#endif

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

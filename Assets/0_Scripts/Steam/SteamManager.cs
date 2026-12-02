using System;
using System.Text;
using Potan.CoreUtils;
using Steamworks;
using UnityEngine;

public class SteamManager : MonoSingleton<SteamManager>
{
    private const int MaxNicknameLength = 24;
    private const string RoomConnectPrefix = "+room ";
    private const int RoomCodeLength = 6;

    /// <summary>
    /// Indicates whether the Steam API is initialized.
    /// </summary>
    public bool isSteamInitialized = false;

    [SerializeField] private bool useSteam = true;

    private Callback<PersonaStateChange_t> personaStateChangeCallback;
    private Callback<GameRichPresenceJoinRequested_t> richPresenceJoinRequestedCallback;

    public event Action<string> OnNicknameChanged;
    public event Action<string> OnRoomInviteReceived;

    public string Nickname => TryGetNickname(out string name) ? name : "Guest";

    public bool TryGetNickname(out string nickname)
    {
        if (!isSteamInitialized)
        {
            nickname = null;
            return false;
        }

        string sanitized = SanitizeNickname(SteamFriends.GetPersonaName());
        if (string.IsNullOrEmpty(sanitized))
        {
            nickname = null;
            return false;
        }

        nickname = sanitized;
        return true;
    }

    protected override void OnAwake()
    {
        if (!useSteam)
        {
            isSteamInitialized = false;
            return;
        }

        if (!SteamAPI.Init())
        {
            Debug.LogError("SteamAPI initialization failed.");
            return;
        }

        isSteamInitialized = true;
        personaStateChangeCallback = Callback<PersonaStateChange_t>.Create(OnPersonaStateChanged);
        richPresenceJoinRequestedCallback = Callback<GameRichPresenceJoinRequested_t>.Create(OnRichPresenceJoinRequested);
    }

    // Update is called once per frame
    private void Update()
    {
        if (!isSteamInitialized) return;

        SteamAPI.RunCallbacks();
    }

    public bool SetRoomInvitePresence(string roomCode)
    {
        if (!isSteamInitialized || string.IsNullOrWhiteSpace(roomCode)) return false;

        string code = roomCode.Trim().ToUpperInvariant();
        return SteamFriends.SetRichPresence("connect", RoomConnectPrefix + code);
    }

    public void ClearRoomInvitePresence()
    {
        if (!isSteamInitialized) return;

        SteamFriends.ClearRichPresence();
    }

    public bool OpenRoomInviteOverlay(string roomCode)
    {
        if (!isSteamInitialized || string.IsNullOrWhiteSpace(roomCode)) return false;

        string code = roomCode.Trim().ToUpperInvariant();
        SteamFriends.ActivateGameOverlayInviteDialogConnectString(RoomConnectPrefix + code);
        return true;
    }

    public bool TryGetLaunchInviteRoomCode(out string roomCode)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.IsNullOrEmpty(arg)) continue;

            if (string.Equals(arg, "+room", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length && TryParseRoomCode($"{RoomConnectPrefix}{args[i + 1]}", out roomCode))
                    return true;
            }
            else if (TryParseRoomCode(arg, out roomCode))
            {
                return true;
            }
        }

        if (isSteamInitialized && SteamApps.GetLaunchCommandLine(out string cmdLine, 256) > 0)
        {
            if (TryParseRoomCode(cmdLine, out roomCode))
                return true;
        }

        roomCode = null;
        return false;
    }

    public static bool TryParseRoomCode(string connectString, out string roomCode)
    {
        roomCode = null;
        if (string.IsNullOrWhiteSpace(connectString)) return false;

        string[] tokens = connectString.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < tokens.Length - 1; i++)
        {
            if (!string.Equals(tokens[i], "+room", StringComparison.OrdinalIgnoreCase)) continue;

            string candidate = tokens[i + 1].Trim().ToUpperInvariant();
            if (IsValidRoomCode(candidate))
            {
                roomCode = candidate;
                return true;
            }
        }

        return false;
    }

    private static bool IsValidRoomCode(string candidate)
    {
        if (string.IsNullOrEmpty(candidate) || candidate.Length != RoomCodeLength) return false;

        foreach (char c in candidate)
        {
            bool isAsciiLetterOrDigit = (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
            if (!isAsciiLetterOrDigit) return false;
        }

        return true;
    }

    private void OnRichPresenceJoinRequested(GameRichPresenceJoinRequested_t param)
    {
        if (!isSteamInitialized) return;

        if (TryParseRoomCode(param.m_rgchConnect, out string roomCode))
        {
            OnRoomInviteReceived?.Invoke(roomCode);
        }
    }

    private void OnPersonaStateChanged(PersonaStateChange_t param)
    {
        if (!isSteamInitialized) return;
        if ((param.m_nChangeFlags & EPersonaChange.k_EPersonaChangeName) == 0) return;
        if (param.m_ulSteamID != SteamUser.GetSteamID().m_SteamID) return;

        if (TryGetNickname(out string newName))
        {
            OnNicknameChanged?.Invoke(newName);
        }
    }

    private static string SanitizeNickname(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        var builder = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (char.IsControl(c) || c == '<' || c == '>') continue;
            builder.Append(c);
        }

        string trimmed = builder.ToString().Trim();
        if (trimmed.Length > MaxNicknameLength)
        {
            trimmed = trimmed.Substring(0, MaxNicknameLength).TrimEnd();
        }

        return trimmed;
    }

    protected override void OnApplicationQuit()
    {
        base.OnApplicationQuit();

        personaStateChangeCallback?.Dispose();
        personaStateChangeCallback = null;

        richPresenceJoinRequestedCallback?.Dispose();
        richPresenceJoinRequestedCallback = null;

        if (isSteamInitialized)
        {
            SteamFriends.ClearRichPresence();
            SteamAPI.Shutdown();
            isSteamInitialized = false;
        }
    }
}

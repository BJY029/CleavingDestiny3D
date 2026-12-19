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

    public bool IsSteamInitialized { get; private set; }

    [SerializeField] private bool useSteam = true;

    private bool hasInitializedApi;
    private Callback<PersonaStateChange_t> personaStateChangeCallback;
    private Callback<GameRichPresenceJoinRequested_t> richPresenceJoinRequestedCallback;

    public event Action<string> OnNicknameChanged;
    public event Action<string> OnRoomInviteReceived;

    public string Nickname => TryGetNickname(out string name) ? name : "Guest";

    public bool TryGetNickname(out string nickname)
    {
        nickname = null;
        if (!IsSteamInitialized || !TrySteamCall(SteamFriends.GetPersonaName, out string rawName))
            return false;

        string sanitized = SanitizeNickname(rawName);
        if (string.IsNullOrEmpty(sanitized)) return false;

        nickname = sanitized;
        return true;
    }

    protected override void OnAwake()
    {
        if (!useSteam) return;

        try
        {
            ESteamAPIInitResult result = SteamAPI.InitEx(out string error);
            if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
            {
                Debug.LogWarning($"Steam initialization failed ({result}): {error}", this);
                return;
            }

            hasInitializedApi = true;
            personaStateChangeCallback = Callback<PersonaStateChange_t>.Create(OnPersonaStateChanged);
            richPresenceJoinRequestedCallback = Callback<GameRichPresenceJoinRequested_t>.Create(OnRichPresenceJoinRequested);
            IsSteamInitialized = true;
        }
        catch (Exception exception)
        {
            LogSteamFailure("initialization", exception);
            ShutDownSteam();
        }
    }

    private void Update()
    {
        if (!IsSteamInitialized) return;

        try
        {
            SteamAPI.RunCallbacks();
        }
        catch (Exception exception)
        {
            LogSteamFailure(nameof(SteamAPI.RunCallbacks), exception);
            ShutDownSteam();
        }
    }

    public bool SetRoomInvitePresence(string roomCode)
    {
        if (!IsSteamInitialized || string.IsNullOrWhiteSpace(roomCode)) return false;

        string code = roomCode.Trim().ToUpperInvariant();
        return TrySteamCall(() => SteamFriends.SetRichPresence("connect", RoomConnectPrefix + code),
            out bool registered, nameof(SteamFriends.SetRichPresence)) && registered;
    }

    public void ClearRoomInvitePresence()
    {
        if (IsSteamInitialized) TrySteamAction(SteamFriends.ClearRichPresence);
    }

    public bool OpenRoomInviteOverlay(string roomCode)
    {
        if (!IsSteamInitialized || string.IsNullOrWhiteSpace(roomCode)) return false;
        if (!TrySteamCall(SteamUtils.IsOverlayEnabled, out bool overlayEnabled) || !overlayEnabled)
            return false;

        string code = roomCode.Trim().ToUpperInvariant();
        return TrySteamAction(() => SteamFriends.ActivateGameOverlayInviteDialogConnectString(RoomConnectPrefix + code),
            nameof(SteamFriends.ActivateGameOverlayInviteDialogConnectString));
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

        roomCode = null;
        return IsSteamInitialized &&
               TrySteamCall(ReadSteamLaunchCommandLine, out string cmdLine, nameof(SteamApps.GetLaunchCommandLine)) &&
               TryParseRoomCode(cmdLine, out roomCode);
    }

    private static string ReadSteamLaunchCommandLine()
    {
        return SteamApps.GetLaunchCommandLine(out string cmdLine, 256) > 0 ? cmdLine : null;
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
        if (!IsSteamInitialized) return;

        if (TryParseRoomCode(param.m_rgchConnect, out string roomCode))
        {
            OnRoomInviteReceived?.Invoke(roomCode);
        }
    }

    private void OnPersonaStateChanged(PersonaStateChange_t param)
    {
        if (!IsSteamInitialized) return;
        if ((param.m_nChangeFlags & EPersonaChange.k_EPersonaChangeName) == 0) return;
        if (!TrySteamCall(SteamUser.GetSteamID, out CSteamID steamId) || param.m_ulSteamID != steamId.m_SteamID)
            return;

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
        ShutDownSteam();
    }

    protected override void OnDestroy()
    {
        ShutDownSteam();
        base.OnDestroy();
    }

    private void ShutDownSteam()
    {
        bool clearPresence = IsSteamInitialized;
        IsSteamInitialized = false;

        if (personaStateChangeCallback != null)
        {
            TrySteamAction(personaStateChangeCallback.Dispose, nameof(personaStateChangeCallback));
            personaStateChangeCallback = null;
        }

        if (richPresenceJoinRequestedCallback != null)
        {
            TrySteamAction(richPresenceJoinRequestedCallback.Dispose, nameof(richPresenceJoinRequestedCallback));
            richPresenceJoinRequestedCallback = null;
        }

        if (clearPresence) TrySteamAction(SteamFriends.ClearRichPresence);
        if (!hasInitializedApi) return;

        hasInitializedApi = false;
        TrySteamAction(SteamAPI.Shutdown);
    }

    private bool TrySteamAction(Action action, string operation = null)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception exception)
        {
            LogSteamFailure(operation ?? action.Method.Name, exception);
            return false;
        }
    }

    private bool TrySteamCall<T>(Func<T> call, out T result, string operation = null)
    {
        try
        {
            result = call();
            return true;
        }
        catch (Exception exception)
        {
            LogSteamFailure(operation ?? call.Method.Name, exception);
            result = default;
            return false;
        }
    }

    private void LogSteamFailure(string operation, Exception exception)
    {
        Debug.LogWarning($"Steam {operation} failed: {exception}", this);
    }
}

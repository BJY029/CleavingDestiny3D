using System;
using System.Text;
using Potan.CoreUtils;
using Steamworks;
using UnityEngine;

public class SteamManager : MonoSingleton<SteamManager>
{
    private const int MaxNicknameLength = 24;

    /// <summary>
    /// Indicates whether the Steam API is initialized.
    /// </summary>
    public bool isSteamInitialized = false;

    [SerializeField] private bool useSteam = true;

    private Callback<PersonaStateChange_t> personaStateChangeCallback;

    public event Action<string> OnNicknameChanged;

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
    }

    // Update is called once per frame
    private void Update()
    {
        if (!isSteamInitialized) return;

        SteamAPI.RunCallbacks();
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

        if (isSteamInitialized)
        {
            SteamAPI.Shutdown();
            isSteamInitialized = false;
        }
    }
}

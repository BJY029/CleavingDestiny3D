using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "EmoteCatalogSO", menuName = "Scriptable Objects/EmoteCatalogSO")]
public class EmoteCatalogSO : ScriptableObject
{
    [Tooltip("게임에 존재하는 모든 이모트")]
    [SerializeField] private List<EmoteSO> emotes = new();
    [Tooltip("구매하지 않아도 모든 플레이어가 보유하는 이모트")]
    [SerializeField] private List<EmoteSO> freeEmotes = new();
    [Tooltip("별도로 장착한 이모트가 없을 때 휠에 표시할 이모트 (위쪽부터 시계 방향)")]
    [SerializeField] private List<EmoteSO> defaultLoadout = new();

    public IReadOnlyList<EmoteSO> Emotes => emotes;
    public IReadOnlyList<EmoteSO> DefaultLoadout => defaultLoadout;

    public bool IsFree(string emoteId)
    {
        if (string.IsNullOrEmpty(emoteId)) return false;

        foreach (EmoteSO emote in freeEmotes)
            if (emote != null && string.Equals(emote.EmoteId, emoteId, StringComparison.Ordinal)) return true;

        return false;
    }

    public bool TryGetEmote(string emoteId, out EmoteSO result)
    {
        result = null;
        if (string.IsNullOrEmpty(emoteId)) return false;

        foreach (EmoteSO emote in emotes)
        {
            if (emote == null || !string.Equals(emote.EmoteId, emoteId, StringComparison.Ordinal)) continue;
            result = emote;
            return true;
        }

        return false;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        foreach (string error in CollectErrors())
            Debug.LogError($"[EmoteCatalog] {error}", this);
    }

    public List<string> CollectErrors()
    {
        var errors = new List<string>();
        var ids = new HashSet<string>();

        foreach (EmoteSO emote in emotes)
        {
            if (emote == null)
            {
                errors.Add("비어 있는 이모트 항목이 있습니다.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(emote.EmoteId)) errors.Add($"{emote.name}: EmoteId가 비어 있습니다.");
            else if (!ids.Add(emote.EmoteId)) errors.Add($"{emote.name}: 중복 EmoteId '{emote.EmoteId}'");

            if (emote.Main == null) errors.Add($"{emote.name}: Main 클립이 없습니다.");
            else if (emote.Main.isLooping != emote.Loop)
                errors.Add($"{emote.name}: Loop 설정과 Main 클립의 Loop Time이 다릅니다.");
            if (emote.Loop && emote.Outro != null) errors.Add($"{emote.name}: 반복 이모트의 Outro는 재생되지 않습니다.");

            foreach (AnimationClip clip in new[] { emote.Intro, emote.Main, emote.Outro })
            {
                if (clip != null && !clip.isHumanMotion)
                    errors.Add($"{emote.name}: '{clip.name}'이(가) Humanoid 클립이 아닙니다.");
            }
        }

        foreach (EmoteSO emote in freeEmotes)
        {
            if (emote != null && !emotes.Contains(emote)) errors.Add($"{emote.name}: 기본 지급 이모트가 목록에 없습니다.");
        }

        if (defaultLoadout.Count > EmoteLoadout.SlotCount)
            errors.Add($"기본 장착 이모트는 최대 {EmoteLoadout.SlotCount}개입니다.");
        foreach (EmoteSO emote in defaultLoadout)
        {
            if (emote != null && !emotes.Contains(emote)) errors.Add($"{emote.name}: 기본 장착 이모트가 목록에 없습니다.");
            if (emote != null && !freeEmotes.Contains(emote)) errors.Add($"{emote.name}: 기본 장착 이모트는 기본 지급 이모트여야 합니다.");
        }

        return errors;
    }
#endif
}

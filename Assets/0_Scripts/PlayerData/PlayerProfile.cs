using System;
using System.Collections.Generic;
using System.Linq;

public static class PlayerProfile
{
    private static readonly List<string> ownedCharacterSkinIds = new();
    public static IReadOnlyList<string> OwnedCharacterSkinIds => ownedCharacterSkinIds.AsReadOnly();
    public static string EquippedCharacterSkinId { get; private set; }
    public static event Action OnCharacterSkinChanged;

    public static bool OwnsCharacterSkin(string skinId) => !string.IsNullOrEmpty(skinId) && ownedCharacterSkinIds.Contains(skinId);

    public static void ApplyCharacterOwnership(CharacterSkinCatalogSO catalog, IReadOnlyList<string> serverItems)
    {
        if (catalog == null || catalog.DefaultSkin == null || serverItems == null) return;
        string defaultCharacterSkinId = catalog.DefaultSkin.SkinId;
        var ids = new List<string> { defaultCharacterSkinId };
        foreach (string id in serverItems)
            if (catalog.TryGetSkin(id, out _) && !ids.Contains(id)) ids.Add(id);
        bool changed = !ownedCharacterSkinIds.SequenceEqual(ids);
        ownedCharacterSkinIds.Clear();
        ownedCharacterSkinIds.AddRange(ids);
        if (!OwnsCharacterSkin(EquippedCharacterSkinId))
        {
            EquippedCharacterSkinId = defaultCharacterSkinId;
            changed = true;
        }
        if (changed) OnCharacterSkinChanged?.Invoke();
    }

    public static bool EquipCharacterSkin(string skinId)
    {
        if (!OwnsCharacterSkin(skinId) || EquippedCharacterSkinId == skinId) return false;
        EquippedCharacterSkinId = skinId;
        OnCharacterSkinChanged?.Invoke();
        return true;
    }

    // 서버가 확인한 전체 구매 목록. 조회 전에는 null이다.
    private static HashSet<string> verifiedItems;
    // 저장된 휠 슬롯. 한 번도 변경하지 않았다면 null이며 카탈로그의 기본 장착을 사용한다.
    private static string[] emoteLoadout;
    public static event Action OnEmoteLoadoutChanged;

    public static bool OwnsEmote(EmoteCatalogSO catalog, string emoteId) =>
        catalog != null && catalog.TryGetEmote(emoteId, out _) &&
        (catalog.IsFree(emoteId) || (verifiedItems != null && verifiedItems.Contains(emoteId)));

    // 장착했더라도 보유가 확인되지 않으면 null을 반환한다. 저장된 장착 정보는 바꾸지 않는다.
    public static EmoteSO GetEquippedEmote(EmoteCatalogSO catalog, int slot)
    {
        if (catalog == null || !EmoteLoadout.IsValidSlot(slot)) return null;
        string id = CopyEmoteLoadout(catalog)[slot];
        return OwnsEmote(catalog, id) && catalog.TryGetEmote(id, out EmoteSO emote) ? emote : null;
    }

    public static int GetEmoteSlot(EmoteCatalogSO catalog, string emoteId) =>
        string.IsNullOrEmpty(emoteId) || catalog == null ? -1 : Array.IndexOf(CopyEmoteLoadout(catalog), emoteId);

    public static bool EquipEmote(EmoteCatalogSO catalog, string emoteId, int slot)
    {
        if (!OwnsEmote(catalog, emoteId)) return false;
        string[] slots = CopyEmoteLoadout(catalog);
        return EmoteLoadout.Place(slots, emoteId, slot) && SetEmoteLoadout(slots);
    }

    public static bool UnequipEmote(EmoteCatalogSO catalog, int slot)
    {
        if (catalog == null) return false;
        string[] slots = CopyEmoteLoadout(catalog);
        return EmoteLoadout.Clear(slots, slot) && SetEmoteLoadout(slots);
    }

    // 서버에서 미보유로 확인된 이모트만 해제한다. 조회 전이거나 실패했다면 저장값을 유지한다.
    public static bool RemoveUnownedEmotes(EmoteCatalogSO catalog)
    {
        if (catalog == null || verifiedItems == null || emoteLoadout == null) return false;
        string[] slots = CopyEmoteLoadout(catalog);
        bool changed = false;
        for (int i = 0; i < slots.Length; i++)
            if (!OwnsEmote(catalog, slots[i])) changed |= EmoteLoadout.Clear(slots, i);
        return changed && SetEmoteLoadout(slots);
    }

    private static string[] CopyEmoteLoadout(EmoteCatalogSO catalog) =>
        EmoteLoadout.Normalize(emoteLoadout ?? catalog.DefaultLoadout.Select(e => e != null ? e.EmoteId : "").ToArray());

    private static bool SetEmoteLoadout(string[] slots)
    {
        emoteLoadout = slots;
        OnEmoteLoadoutChanged?.Invoke();
        return true;
    }

    public static int BranchCount { get; private set; }
    public static IReadOnlyList<string> OwnedAxeSkinIds => ownedAxeSkinIds;
    public static string EquippedAxeSkinId { get; private set; }

    public static event Action<int> OnBranchCountChanged;
    public static event Action OnAxeSkinChanged;
    public static event Action OnStatsChanged;


    private static readonly List<string> ownedAxeSkinIds = new();
    private static PlayerStatsData stats = new();

    public static void Initialize(PlayerSaveData saveData)
    {
        BranchCount = saveData.branchCount;
        ownedCharacterSkinIds.Clear();
        EquippedCharacterSkinId = saveData.equippedCharacterSkinId;

        ownedAxeSkinIds.Clear();

        if (saveData.ownedAxeSkinIdx != null)
            ownedAxeSkinIds.AddRange(saveData.ownedAxeSkinIdx);

        EquippedAxeSkinId = saveData.equippedAxeSkinId;

        emoteLoadout = saveData.emoteLoadout != null && saveData.emoteLoadout.Count > 0
            ? EmoteLoadout.Normalize(saveData.emoteLoadout) : null;

        stats = saveData.stats != null ? saveData.stats.Clone() : new PlayerStatsData();
        stats.EnsureInitializedAndSanitize();

        OnBranchCountChanged?.Invoke(BranchCount);
        OnAxeSkinChanged?.Invoke();
        OnCharacterSkinChanged?.Invoke();
        OnEmoteLoadoutChanged?.Invoke();
        OnStatsChanged?.Invoke();
    }

    public static PlayerSaveData CreateSaveData()
    {
        return new PlayerSaveData
        {
            version = 2,
            branchCount = BranchCount,
            ownedAxeSkinIdx = new List<string>(ownedAxeSkinIds),
            equippedAxeSkinId = EquippedAxeSkinId,
            equippedCharacterSkinId = EquippedCharacterSkinId,
            emoteLoadout = emoteLoadout != null ? new List<string>(emoteLoadout) : new List<string>(),
            stats = stats != null ? stats.Clone() : new PlayerStatsData()
        };
    }

    public static ModeStatsRecord GetStats(GameStatMode mode)
    {
        stats ??= new PlayerStatsData();
        return stats.GetModeStatsSnapshot(mode);
    }

    public static ModeStatsRecord GetTotalStats()
    {
        stats ??= new PlayerStatsData();
        return stats.GetTotalStats();
    }

    public static IReadOnlyList<MatchHistoryEntry> GetRecentMatches()
    {
        stats ??= new PlayerStatsData();
        return stats.GetRecentMatchesSnapshot();
    }

    public static IReadOnlyList<MatchHistoryEntry> GetRecentMatches(GameStatMode mode)
    {
        stats ??= new PlayerStatsData();
        return stats.GetRecentMatchesSnapshot(mode);
    }

    public static void RecordMatchStats(MatchStatsSnapshot snapshot)
    {
        if (snapshot.result == MatchResultType.None) return;

        stats ??= new PlayerStatsData();
        stats.ApplyMatch(snapshot);
        OnStatsChanged?.Invoke();
    }

    public static void AddBranch(int amount)
    {
        if (amount <= 0) return;

        BranchCount += amount;

        OnBranchCountChanged?.Invoke(BranchCount);
    }

    public static void InitBranch()
    {
        BranchCount = 0;

        OnBranchCountChanged?.Invoke(BranchCount);
    }

    public static bool TrySpendBranch(int amount)
    {
        if (amount <= 0) return false;

        if (BranchCount < amount) return false;

        BranchCount -= amount;

        OnBranchCountChanged?.Invoke(BranchCount);
        return true;
    }

    public static bool OwnsAxeSkin(string skinId)
    {
        if (string.IsNullOrWhiteSpace(skinId)) return false;

        return OwnedAxeSkinIds.Contains(skinId);
    }

    public static bool AddAxeSkin(string skinId)
    {
        if (string.IsNullOrEmpty(skinId)) return false;

        if (ownedAxeSkinIds.Contains(skinId)) return false;

        ownedAxeSkinIds.Add(skinId);
        return true;
    }

    // 서버 잔액과 구매 목록을 로컬 표시용으로 반영합니다. 로컬 데이터는 서버로 업로드하지 않습니다.
    public static void ApplyServerWallet(int sticks, IReadOnlyList<string> ownedItems)
    {
        if (sticks < 0) throw new ArgumentOutOfRangeException(nameof(sticks));
        List<string> serverSkins = null;
        if (ownedItems != null)
        {
            if (ownedItems.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("Invalid server-owned item ID.");
            verifiedItems = new HashSet<string>(ownedItems, StringComparer.Ordinal);
            serverSkins = ownedItems.Distinct(StringComparer.Ordinal).ToList();
            // 기본 도끼는 무료 기본 외형으로 항상 사용할 수 있습니다.
            if (!serverSkins.Contains("axe_basic")) serverSkins.Insert(0, "axe_basic");
        }
        bool balanceChanged = BranchCount != sticks;
        bool skinsChanged = serverSkins != null && !ownedAxeSkinIds.SequenceEqual(serverSkins);
        BranchCount = sticks;
        if (serverSkins != null)
        {
            ownedAxeSkinIds.Clear();
            ownedAxeSkinIds.AddRange(serverSkins);
            if (!ownedAxeSkinIds.Contains(EquippedAxeSkinId))
            {
                EquippedAxeSkinId = "axe_basic";
                skinsChanged = true;
            }
        }
        if (balanceChanged) OnBranchCountChanged?.Invoke(BranchCount);
        if (skinsChanged) OnAxeSkinChanged?.Invoke();
    }

    public static bool EquipAxeSkin(string skinId)
    {
        if (string.IsNullOrWhiteSpace(skinId)) return false;
        if (!ownedAxeSkinIds.Contains(skinId)) return false;
        if (EquippedAxeSkinId == skinId) return false;

        EquippedAxeSkinId = skinId;

        OnAxeSkinChanged?.Invoke();

        return true;
    }
}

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

        stats = saveData.stats != null ? saveData.stats.Clone() : new PlayerStatsData();
        stats.EnsureInitializedAndSanitize();

        OnBranchCountChanged?.Invoke(BranchCount);
        OnAxeSkinChanged?.Invoke();
        OnCharacterSkinChanged?.Invoke();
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

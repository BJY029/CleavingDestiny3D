using System;

public enum GameStatMode
{
    QuickMatch = 0,
    FriendMatch = 1,
    SoloAI = 2,
}

public struct MatchStatsSnapshot
{
    public GameStatMode mode;
    public MatchResultType result;
    public MatchResultReason reason;
    public int damageDealt;
    public int damageReceived;
    public int itemsUsed;
    public int goldSpent;
    public int playTimeSeconds;
    public int roundsPlayed;
}

[Serializable]
public class ModeStatsRecord
{
    public int wins;
    public int losses;
    public int draws;
    public long totalDamageDealt;
    public long totalDamageReceived;
    public int totalItemsUsed;
    public long totalGoldSpent;
    public long totalPlayTimeSeconds;

    public int TotalMatches => wins + losses + draws;
    public float WinRate => TotalMatches > 0 ? (float)wins / TotalMatches : 0f;

    public void ApplyMatch(MatchStatsSnapshot snapshot)
    {
        switch (snapshot.result)
        {
            case MatchResultType.Win:
                wins++;
                break;
            case MatchResultType.Loss:
                losses++;
                break;
            case MatchResultType.Draw:
                draws++;
                break;
            default:
                return;
        }

        totalDamageDealt += Math.Max(0, snapshot.damageDealt);
        totalDamageReceived += Math.Max(0, snapshot.damageReceived);
        totalItemsUsed += Math.Max(0, snapshot.itemsUsed);
        totalGoldSpent += Math.Max(0, snapshot.goldSpent);
        totalPlayTimeSeconds += Math.Max(0, snapshot.playTimeSeconds);
    }

    public void Sanitize()
    {
        if (wins < 0) wins = 0;
        if (losses < 0) losses = 0;
        if (draws < 0) draws = 0;
        if (totalDamageDealt < 0) totalDamageDealt = 0;
        if (totalDamageReceived < 0) totalDamageReceived = 0;
        if (totalItemsUsed < 0) totalItemsUsed = 0;
        if (totalGoldSpent < 0) totalGoldSpent = 0;
        if (totalPlayTimeSeconds < 0) totalPlayTimeSeconds = 0;
    }

    public ModeStatsRecord Clone()
    {
        return new ModeStatsRecord
        {
            wins = wins,
            losses = losses,
            draws = draws,
            totalDamageDealt = totalDamageDealt,
            totalDamageReceived = totalDamageReceived,
            totalItemsUsed = totalItemsUsed,
            totalGoldSpent = totalGoldSpent,
            totalPlayTimeSeconds = totalPlayTimeSeconds,
        };
    }

    public void AddFrom(ModeStatsRecord other)
    {
        if (other == null) return;

        wins += Math.Max(0, other.wins);
        losses += Math.Max(0, other.losses);
        draws += Math.Max(0, other.draws);
        totalDamageDealt += Math.Max(0, other.totalDamageDealt);
        totalDamageReceived += Math.Max(0, other.totalDamageReceived);
        totalItemsUsed += Math.Max(0, other.totalItemsUsed);
        totalGoldSpent += Math.Max(0, other.totalGoldSpent);
        totalPlayTimeSeconds += Math.Max(0, other.totalPlayTimeSeconds);
    }
}

[Serializable]
public class PlayerStatsData
{
    public ModeStatsRecord quickMatch = new();
    public ModeStatsRecord friendMatch = new();
    public ModeStatsRecord soloAI = new();

    public ModeStatsRecord GetModeRecord(GameStatMode mode)
    {
        EnsureInitialized();
        return mode switch
        {
            GameStatMode.QuickMatch => quickMatch,
            GameStatMode.FriendMatch => friendMatch,
            GameStatMode.SoloAI => soloAI,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown game stat mode.")
        };
    }

    public ModeStatsRecord GetModeStatsSnapshot(GameStatMode mode)
    {
        return GetModeRecord(mode).Clone();
    }

    public ModeStatsRecord GetTotalStats()
    {
        EnsureInitialized();
        var total = new ModeStatsRecord();
        total.AddFrom(quickMatch);
        total.AddFrom(friendMatch);
        total.AddFrom(soloAI);
        return total;
    }

    public void ApplyMatch(MatchStatsSnapshot snapshot)
    {
        if (snapshot.result == MatchResultType.None) return;
        GetModeRecord(snapshot.mode).ApplyMatch(snapshot);
    }

    public void EnsureInitializedAndSanitize()
    {
        EnsureInitialized();
        quickMatch.Sanitize();
        friendMatch.Sanitize();
        soloAI.Sanitize();
    }

    public PlayerStatsData Clone()
    {
        EnsureInitialized();
        return new PlayerStatsData
        {
            quickMatch = quickMatch.Clone(),
            friendMatch = friendMatch.Clone(),
            soloAI = soloAI.Clone(),
        };
    }

    private void EnsureInitialized()
    {
        quickMatch ??= new ModeStatsRecord();
        friendMatch ??= new ModeStatsRecord();
        soloAI ??= new ModeStatsRecord();
    }
}

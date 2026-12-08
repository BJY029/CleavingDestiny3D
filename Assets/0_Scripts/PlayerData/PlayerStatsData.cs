using System;
using System.Collections.Generic;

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
    public long playedAtUnixSeconds;
    public int damageDealt;
    public int damageReceived;
    public int itemsUsed;
    public int goldSpent;
    public int playTimeSeconds;
    public int roundsPlayed;
    public string opponentName;
    public bool opponentIsAI;
    public int opponentDamageDealt;
    public int opponentDamageReceived;
    public int opponentItemsUsed;
    public int opponentGoldSpent;
}

[Serializable]
public class MatchParticipantStats
{
    public int damageDealt;
    public int damageReceived;
    public int itemsUsed;
    public int goldSpent;

    public void Sanitize()
    {
        if (damageDealt < 0) damageDealt = 0;
        if (damageReceived < 0) damageReceived = 0;
        if (itemsUsed < 0) itemsUsed = 0;
        if (goldSpent < 0) goldSpent = 0;
    }

    public MatchParticipantStats Clone()
    {
        return new MatchParticipantStats
        {
            damageDealt = damageDealt,
            damageReceived = damageReceived,
            itemsUsed = itemsUsed,
            goldSpent = goldSpent,
        };
    }
}

[Serializable]
public class MatchHistoryEntry
{
    public GameStatMode mode;
    public MatchResultType result;
    public MatchResultReason reason;
    public long playedAtUnixSeconds;
    public int playTimeSeconds;
    public int roundsPlayed;
    public string opponentName;
    public bool opponentIsAI;
    public MatchParticipantStats selfStats = new();
    public MatchParticipantStats opponentStats = new();

    public static MatchHistoryEntry FromSnapshot(MatchStatsSnapshot snapshot)
    {
        return new MatchHistoryEntry
        {
            mode = snapshot.mode,
            result = snapshot.result,
            reason = snapshot.reason,
            playedAtUnixSeconds = snapshot.playedAtUnixSeconds > 0
                ? snapshot.playedAtUnixSeconds
                : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            playTimeSeconds = Math.Max(0, snapshot.playTimeSeconds),
            roundsPlayed = Math.Max(0, snapshot.roundsPlayed),
            opponentName = snapshot.opponentName ?? string.Empty,
            opponentIsAI = snapshot.opponentIsAI,
            selfStats = new MatchParticipantStats
            {
                damageDealt = Math.Max(0, snapshot.damageDealt),
                damageReceived = Math.Max(0, snapshot.damageReceived),
                itemsUsed = Math.Max(0, snapshot.itemsUsed),
                goldSpent = Math.Max(0, snapshot.goldSpent),
            },
            opponentStats = new MatchParticipantStats
            {
                damageDealt = Math.Max(0, snapshot.opponentDamageDealt),
                damageReceived = Math.Max(0, snapshot.opponentDamageReceived),
                itemsUsed = Math.Max(0, snapshot.opponentItemsUsed),
                goldSpent = Math.Max(0, snapshot.opponentGoldSpent),
            },
        };
    }

    public void Sanitize()
    {
        if (playedAtUnixSeconds < 0) playedAtUnixSeconds = 0;
        if (playTimeSeconds < 0) playTimeSeconds = 0;
        if (roundsPlayed < 0) roundsPlayed = 0;
        opponentName ??= string.Empty;
        selfStats ??= new MatchParticipantStats();
        opponentStats ??= new MatchParticipantStats();
        selfStats.Sanitize();
        opponentStats.Sanitize();
    }

    public MatchHistoryEntry Clone()
    {
        return new MatchHistoryEntry
        {
            mode = mode,
            result = result,
            reason = reason,
            playedAtUnixSeconds = playedAtUnixSeconds,
            playTimeSeconds = playTimeSeconds,
            roundsPlayed = roundsPlayed,
            opponentName = opponentName ?? string.Empty,
            opponentIsAI = opponentIsAI,
            selfStats = selfStats != null ? selfStats.Clone() : new MatchParticipantStats(),
            opponentStats = opponentStats != null ? opponentStats.Clone() : new MatchParticipantStats(),
        };
    }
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
    public const int MaxRecentMatches = 20;

    public ModeStatsRecord quickMatch = new();
    public ModeStatsRecord friendMatch = new();
    public ModeStatsRecord soloAI = new();
    public List<MatchHistoryEntry> recentMatches = new();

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

    public List<MatchHistoryEntry> GetRecentMatchesSnapshot()
    {
        EnsureInitialized();
        var result = new List<MatchHistoryEntry>(recentMatches.Count);
        foreach (MatchHistoryEntry entry in recentMatches)
        {
            if (entry != null) result.Add(entry.Clone());
        }
        return result;
    }

    public List<MatchHistoryEntry> GetRecentMatchesSnapshot(GameStatMode mode)
    {
        EnsureInitialized();
        var result = new List<MatchHistoryEntry>();
        foreach (MatchHistoryEntry entry in recentMatches)
        {
            if (entry != null && entry.mode == mode) result.Add(entry.Clone());
        }
        return result;
    }

    public void ApplyMatch(MatchStatsSnapshot snapshot)
    {
        if (snapshot.result == MatchResultType.None) return;

        EnsureInitialized();
        GetModeRecord(snapshot.mode).ApplyMatch(snapshot);
        recentMatches.Insert(0, MatchHistoryEntry.FromSnapshot(snapshot));
        if (recentMatches.Count > MaxRecentMatches)
        {
            recentMatches.RemoveRange(MaxRecentMatches, recentMatches.Count - MaxRecentMatches);
        }
    }

    public void EnsureInitializedAndSanitize()
    {
        EnsureInitialized();
        quickMatch.Sanitize();
        friendMatch.Sanitize();
        soloAI.Sanitize();

        for (int i = recentMatches.Count - 1; i >= 0; i--)
        {
            MatchHistoryEntry entry = recentMatches[i];
            if (entry == null || entry.result == MatchResultType.None || !Enum.IsDefined(typeof(GameStatMode), entry.mode))
            {
                recentMatches.RemoveAt(i);
                continue;
            }
            entry.Sanitize();
        }

        if (recentMatches.Count > MaxRecentMatches)
        {
            recentMatches.RemoveRange(MaxRecentMatches, recentMatches.Count - MaxRecentMatches);
        }
    }

    public PlayerStatsData Clone()
    {
        EnsureInitialized();
        var clonedHistory = new List<MatchHistoryEntry>(recentMatches.Count);
        foreach (MatchHistoryEntry entry in recentMatches)
        {
            if (entry != null) clonedHistory.Add(entry.Clone());
        }

        return new PlayerStatsData
        {
            quickMatch = quickMatch.Clone(),
            friendMatch = friendMatch.Clone(),
            soloAI = soloAI.Clone(),
            recentMatches = clonedHistory,
        };
    }

    private void EnsureInitialized()
    {
        quickMatch ??= new ModeStatsRecord();
        friendMatch ??= new ModeStatsRecord();
        soloAI ??= new ModeStatsRecord();
        recentMatches ??= new List<MatchHistoryEntry>();
    }
}

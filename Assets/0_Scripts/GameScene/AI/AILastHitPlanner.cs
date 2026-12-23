using System;
using System.Collections.Generic;

//막타 수읽기에 필요한 플레이어 한 명의 다음 턴 공격 능력
[Serializable]
public struct AIFighter
{
    public int minAtk;
    public int maxAtk;
    //데미지 감소/나무 회복 아이템까지 동원했을 때 나무 체력이 줄어드는 최소량(회복하면 음수)
    public int escapeDamage;
    //escapeDamage를 만들기 위해 필요한 기력
    public int escapeCost;
    //강화 아이템까지 동원했을 때의 최대 데미지
    public int boostedMax;
}

//수읽기에 반영하는 아이템 하나의 효과
public struct AIPlanItem
{
    public int cost;
    public float multiplier;
    public float treeHeal;
}

//현재 플레이어 관점의 수읽기 결과. 값이 클수록 유리하다.
public enum AIPlanOutcome
{
    None = -2,    //수읽기를 하지 않는 구간(나무 체력이 많음)
    Forced = -1,  //이번 턴에 막타를 피할 수 없음
    Losing = 0,   //무엇을 하든 다시 내가 막타를 치게 됨
    Neutral = 1,
    Winning = 2   //상대가 막타를 칠 수밖에 없게 만들 수 있음
}

//나무를 번갈아 때리는 종반을 몇 턴 앞까지 계산한다.
//Unity/Photon에 의존하지 않으므로 Tools/Tests/AIDecision에서 단독으로 검증한다.
public static class AILastHitPlanner
{
    //내 공격 이후로 내다보는 턴 수
    private const int Depth = 3;
    private const int StateCount = 8;
    private const int MaxHorizon = 8000;

    //outcome[상태][나무 체력]: 때릴 차례인 쪽이 이기면 1, 지면 -1, 알 수 없으면 0
    //상태 비트: 4 = 상대 차례, 2 = 내 아이템 남음, 1 = 상대 아이템 남음
    private static sbyte[][] outcome;
    private static sbyte[][] nextOutcome;
    private static int[][] losePrefix;
    private static int[][] winPrefix;

    //계산이 끝난 표(내 공격 직후 상대 차례). 한 번의 판단에서 아이템별로 여러 조합을 번갈아 조회한다.
    private sealed class Table
    {
        public AIFighter me;
        public AIFighter opponent;
        public int horizon = -1;
        public readonly sbyte[] result = new sbyte[MaxHorizon + 1];
    }

    private const int CacheSize = 8;
    private static readonly Table[] cache = new Table[CacheSize];
    private static int nextCacheIndex;

    //보유 아이템 조합으로 만들 수 있는 최소/최대 데미지를 구한다.
    public static AIFighter BuildFighter(int minAtk, int maxAtk, int energy, IReadOnlyList<AIPlanItem> items)
    {
        var fighter = new AIFighter { minAtk = minAtk, maxAtk = maxAtk, escapeDamage = minAtk, boostedMax = maxAtk };
        int count = Math.Min(items.Count, 12);
        for (int subset = 1; subset < 1 << count; subset++)
        {
            int cost = 0;
            float reduce = 1f, boost = 1f, heal = 0f;
            for (int i = 0; i < count; i++)
            {
                if ((subset & (1 << i)) == 0) continue;
                cost += items[i].cost;
                heal += items[i].treeHeal;
                if (items[i].multiplier < 1f) reduce *= items[i].multiplier;
                else boost *= items[i].multiplier;
            }
            if (cost > energy) continue;

            //강화와 감소는 같은 턴에 섞지 않는다.
            if (boost == 1f)
            {
                int damage = AICombatMath.FinalDamage(minAtk, reduce) - (int)heal;
                if (damage < fighter.escapeDamage || (damage == fighter.escapeDamage && cost < fighter.escapeCost))
                {
                    fighter.escapeDamage = damage;
                    fighter.escapeCost = cost;
                }
            }
            else if (reduce == 1f && heal == 0f)
                fighter.boostedMax = Math.Max(fighter.boostedMax, AICombatMath.FinalDamage(maxAtk, boost));
        }
        return fighter;
    }

    //수읽기가 의미 있는 종반인지 판단
    public static bool IsEndgame(in AIAttackState s)
    {
        return s.opponent.minAtk > 0 && s.me.minAtk > 0 && s.overrideDamage < 0 && s.treeHP > 0f
            && s.treeHP <= 2f * (s.me.maxAtk + s.opponent.maxAtk);
    }

    //현재 배수로 때릴 때 얻을 수 있는 가장 좋은 결과
    public static AIPlanOutcome Best(in AIAttackState s)
    {
        if (!IsEndgame(s)) return AIPlanOutcome.None;
        var best = AIPlanOutcome.Forced;
        for (int damage = s.minAtk; damage <= s.maxAtk; damage++)
        {
            var result = After(s, damage);
            if (result > best) best = result;
            if (best == AIPlanOutcome.Winning) break;
        }
        return best;
    }

    //원본 데미지 baseDamage로 때렸을 때의 결과
    public static AIPlanOutcome After(in AIAttackState s, int baseDamage)
    {
        int tree = (int)Math.Ceiling(s.treeHP) - AICombatMath.FinalDamage(baseDamage, s.multiplier);
        if (tree <= 0) return AIPlanOutcome.Forced;
        Table table = GetTable(s.me, s.opponent);
        if (tree > table.horizon) return AIPlanOutcome.Neutral;
        int opponentResult = table.result[tree];
        return opponentResult < 0 ? AIPlanOutcome.Winning : opponentResult > 0 ? AIPlanOutcome.Losing : AIPlanOutcome.Neutral;
    }

    //나무 체력 tree에서 mover가 때릴 차례일 때 mover의 결과(-1 패배, 0 알 수 없음, 1 승리)
    public static int MoverOutcome(int tree, in AIFighter mover, in AIFighter other)
    {
        if (tree <= 0) return 1;
        if (tree > 2 * (mover.maxAtk + other.maxAtk)) return 0;
        Table table = GetTable(other, mover);
        return tree > table.horizon ? 0 : table.result[tree];
    }

    //수읽기 결과에 맞게 원본 데미지를 고른다.
    //fallback: 방어력을 기준으로 이미 고른 데미지(오차 포함). 불리해지지 않으면 그대로 사용한다.
    public static int RefineDamage(in AIAttackState s, int maxSafe, int fallback, float jitter)
    {
        var best = Best(s);
        if (best == AIPlanOutcome.Winning)
        {
            //이기는 구간 중 가장 넓은 곳의 가운데를 노린다. 조작 오차로 벗어날 수는 있다.
            int bestStart = 0, bestLength = 0, start = -1;
            for (int damage = s.minAtk; damage <= maxSafe + 1; damage++)
            {
                if (damage <= maxSafe && After(s, damage) == AIPlanOutcome.Winning)
                {
                    if (start < 0) start = damage;
                    continue;
                }
                if (start >= 0 && damage - start > bestLength)
                {
                    bestStart = start;
                    bestLength = damage - start;
                }
                start = -1;
            }
            float target = bestStart + (bestLength - 1) * 0.5f + jitter;
            return (int)Math.Round(Math.Max(s.minAtk, Math.Min(maxSafe, target)));
        }

        if (best != AIPlanOutcome.Neutral || After(s, fallback) == AIPlanOutcome.Neutral) return fallback;
        for (int offset = 1; offset <= s.maxAtk - s.minAtk; offset++)
        {
            if (fallback + offset <= maxSafe && After(s, fallback + offset) == AIPlanOutcome.Neutral) return fallback + offset;
            if (fallback - offset >= s.minAtk && After(s, fallback - offset) == AIPlanOutcome.Neutral) return fallback - offset;
        }
        return fallback;
    }

    //막타를 피할 수 있는 상황에서, 아이템 하나로 수읽기 결과가 좋아지면 점수를 준다.
    //after: 아이템 사용 후의 상태(배수, 나무 체력, 남은 아이템과 기력을 모두 반영)
    public static float ScoreImprovement(in AIAttackState before, in AIAttackState after, float winScore, float avoidScore)
    {
        var current = Best(before);
        if (current < AIPlanOutcome.Losing || current == AIPlanOutcome.Winning) return 0f;
        //강화와 감소를 같은 턴에 섞지 않는다.
        if (before.multiplier > 1f && after.multiplier < before.multiplier) return 0f;
        if (before.multiplier < 1f && after.multiplier > before.multiplier) return 0f;

        var improved = Best(after);
        if (improved == AIPlanOutcome.Winning) return winScore;
        //나무를 회복해 종반을 벗어난 경우(None)도 위기를 넘긴 것이다.
        bool avoided = improved == AIPlanOutcome.Neutral || improved == AIPlanOutcome.None;
        return avoided && current == AIPlanOutcome.Losing ? avoidScore : 0f;
    }

    //아이템을 사용하면 수읽기 결과가 나빠지는지 판단
    public static bool IsWorse(in AIAttackState before, in AIAttackState after)
    {
        var result = Best(after);
        return result != AIPlanOutcome.None && result < Best(before);
    }

    private static Table GetTable(in AIFighter me, in AIFighter opponent)
    {
        foreach (Table cached in cache)
            if (cached != null && Same(me, cached.me) && Same(opponent, cached.opponent)) return cached;

        Table table = cache[nextCacheIndex] ??= new Table();
        nextCacheIndex = (nextCacheIndex + 1) % CacheSize;
        table.me = me;
        table.opponent = opponent;
        table.horizon = Math.Min(MaxHorizon, 2 * (me.maxAtk + opponent.maxAtk));
        Compute(me, opponent, table.horizon);
        Array.Copy(outcome[4 | 2 | 1], table.result, table.horizon + 1);
        return table;
    }

    private static void Compute(in AIFighter me, in AIFighter opponent, int horizon)
    {
        if (outcome == null)
        {
            outcome = new sbyte[StateCount][];
            nextOutcome = new sbyte[StateCount][];
            losePrefix = new int[StateCount][];
            winPrefix = new int[StateCount][];
            for (int state = 0; state < StateCount; state++)
            {
                outcome[state] = new sbyte[MaxHorizon + 1];
                nextOutcome[state] = new sbyte[MaxHorizon + 1];
                losePrefix[state] = new int[MaxHorizon + 1];
                winPrefix[state] = new int[MaxHorizon + 1];
            }
        }

        //가장 먼 턴: 막타를 피할 수 없으면 패배, 아니면 알 수 없음
        for (int state = 0; state < StateCount; state++)
        {
            Mover(state, me, opponent, out AIFighter mover, out bool hasItems);
            int least = hasItems ? mover.escapeDamage : mover.minAtk;
            for (int tree = 1; tree <= horizon; tree++) outcome[state][tree] = (sbyte)(tree > least ? 0 : -1);
        }

        for (int step = 1; step < Depth; step++)
        {
            for (int state = 0; state < StateCount; state++)
            {
                int lose = 0, win = 0;
                for (int tree = 1; tree <= horizon; tree++)
                {
                    if (outcome[state][tree] < 0) lose++;
                    else if (outcome[state][tree] > 0) win++;
                    losePrefix[state][tree] = lose;
                    winPrefix[state][tree] = win;
                }
            }
            for (int state = 0; state < StateCount; state++) Solve(state, me, opponent, horizon);
            (outcome, nextOutcome) = (nextOutcome, outcome);
        }
    }

    private static void Solve(int state, in AIFighter me, in AIFighter opponent, int horizon)
    {
        Mover(state, me, opponent, out AIFighter mover, out bool hasItems);
        int keep = state ^ 4;
        int spent = keep & ~((state & 4) != 0 ? 1 : 2);
        for (int tree = 1; tree <= horizon; tree++)
        {
            bool canMove = false, canWin = false, allLose = true;
            Visit(keep, tree - mover.maxAtk, tree - mover.minAtk, horizon, ref canMove, ref canWin, ref allLose);
            if (hasItems)
            {
                if (mover.boostedMax > mover.maxAtk)
                    Visit(spent, tree - mover.boostedMax, tree - mover.maxAtk - 1, horizon, ref canMove, ref canWin, ref allLose);
                if (mover.escapeDamage < mover.minAtk)
                    Visit(spent, tree - mover.escapeDamage, tree - mover.escapeDamage, horizon, ref canMove, ref canWin, ref allLose);
            }
            nextOutcome[state][tree] = (sbyte)(canWin ? 1 : !canMove || allLose ? -1 : 0);
        }
    }

    //나무 체력을 [from, to]로 넘겨줄 수 있을 때의 결과를 누적한다.
    private static void Visit(int state, int from, int to, int horizon, ref bool canMove, ref bool canWin, ref bool allLose)
    {
        from = Math.Max(1, from);
        if (from > to) return;
        canMove = true;
        if (to > horizon)
        {
            allLose = false;
            to = horizon;
            if (from > to) return;
        }
        int[] lose = losePrefix[state], win = winPrefix[state];
        if (lose[to] - lose[from - 1] > 0) canWin = true;
        if (win[to] - win[from - 1] < to - from + 1) allLose = false;
    }

    private static void Mover(int state, in AIFighter me, in AIFighter opponent, out AIFighter mover, out bool hasItems)
    {
        bool opponentTurn = (state & 4) != 0;
        mover = opponentTurn ? opponent : me;
        hasItems = (state & (opponentTurn ? 1 : 2)) != 0;
    }

    private static bool Same(in AIFighter a, in AIFighter b)
    {
        return a.minAtk == b.minAtk && a.maxAtk == b.maxAtk && a.escapeDamage == b.escapeDamage && a.boostedMax == b.boostedMax;
    }
}

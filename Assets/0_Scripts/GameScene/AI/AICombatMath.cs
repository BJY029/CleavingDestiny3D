using System;

//현재 턴의 공격 상황 스냅샷
[Serializable]
public struct AIAttackState
{
    public float treeHP;
    public int minAtk;
    public int maxAtk;
    //이미 적용된 아이템/도발까지 모두 곱한 공격 배수
    public float multiplier;
    //눈 가리고 때리기처럼 원본 데미지를 덮어쓰는 효과의 최악값(없으면 -1)
    public int overrideDamage;
    //데미지 -> 방어력 전환율
    public float conversionRate;
    //오늘 밤 들어올 피해와 현재 총 방어력
    public float incomingDamage;
    public float defence;
    //이번 공격을 포함한 남은 공격 횟수
    public int remainingAttacks;
    //막타 수읽기에 사용하는 서로의 다음 턴 공격 능력(없으면 수읽기를 하지 않는다)
    public AIFighter me;
    public AIFighter opponent;
}

//AI 판단에 사용하는 순수 전투 계산
//Unity/Photon에 의존하지 않으므로 Tools/Tests/AIDecision에서 단독으로 검증한다.
public static class AICombatMath
{
    //안전 데미지를 노릴 때 한계선에서 띄우는 여유
    private const int SafeAimMargin = 100;

    //DamageResolver.Resolve와 동일한 반올림
    public static int FinalDamage(int baseDamage, float multiplier)
    {
        return (int)Math.Round(baseDamage * multiplier);
    }

    //어떻게 때려도 나무가 쓰러지는(= 내가 패배하는) 상황인지 판단
    public static bool IsTreeKillForced(in AIAttackState s, float treeHP, float multiplier)
    {
        int leastBase = s.overrideDamage >= 0 ? s.overrideDamage : s.minAtk;
        return FinalDamage(leastBase, multiplier) >= treeHP;
    }

    public static bool IsTreeKillForced(in AIAttackState s)
    {
        return IsTreeKillForced(s, s.treeHP, s.multiplier);
    }

    //나무를 쓰러뜨리지 않는 최대 원본 데미지. 없으면 minAtk보다 작은 값이 반환된다.
    public static int MaxSafeBaseDamage(in AIAttackState s)
    {
        int damage = s.maxAtk;
        while (damage >= s.minAtk && FinalDamage(damage, s.multiplier) >= s.treeHP) damage--;
        return damage;
    }

    //배수 적용 전 원본 데미지를 결정한다. jitter는 조작 오차.
    public static int ChooseBaseDamage(in AIAttackState s, float jitter)
    {
        int maxSafe = MaxSafeBaseDamage(s);
        //피할 수 없는 막타
        if (maxSafe < s.minAtk) return s.minAtk;

        int damage = ChooseDefensiveDamage(s, maxSafe, jitter);
        //종반에는 방어력보다 막타를 떠넘기는 것이 우선이다.
        return AILastHitPlanner.IsEndgame(s) ? AILastHitPlanner.RefineDamage(s, maxSafe, damage, jitter) : damage;
    }

    //오늘 밤 필요한 방어력을 기준으로 안전한 원본 데미지를 고른다.
    private static int ChooseDefensiveDamage(in AIAttackState s, int maxSafe, float jitter)
    {

        float effectiveRate = s.conversionRate * s.multiplier;
        float shortage = s.incomingDamage - s.defence;
        float target = s.minAtk;
        if (shortage > 0f && effectiveRate > 0f)
            target = shortage / Math.Max(1, s.remainingAttacks) / effectiveRate;

        //나무가 쓰러지면 즉시 패배하므로, 마을이 위험하더라도 항상 안전 범위 안에서 때린다.
        if (maxSafe < s.maxAtk)
        {
            target = Math.Min(target, maxSafe - SafeAimMargin);
            target = Math.Max(target, s.minAtk) + jitter;
            return (int)Math.Round(Clamp(target, s.minAtk, maxSafe));
        }

        //오차가 섞일 수 있도록 범위 끝에서 조금 안쪽을 노린다.
        float inset = Math.Min(40f, (s.maxAtk - s.minAtk) * 0.5f);
        target = Clamp(target, s.minAtk + inset, s.maxAtk - inset) + jitter;

        //게이지를 넘긴 실수: 최소 데미지 쪽부터 다시 차오른다.
        if (target > s.maxAtk) target = s.minAtk + (target - s.maxAtk);
        return (int)Math.Round(Clamp(target, s.minAtk, s.maxAtk));
    }

    //오차 없이 때렸을 때 예상되는 나무 체력
    public static float PredictTreeHPAfterAttack(in AIAttackState s)
    {
        return s.treeHP - FinalDamage(ChooseBaseDamage(s, 0f), s.multiplier);
    }

    //피할 수 없는 막타 상황에서 나무 회복/데미지 감소 아이템의 점수
    //막타 상황이 아니면 0
    public static float ScoreRescue(in AIAttackState s, float itemMultiplier, float treeHeal,
        float rescueScore, float partialScore)
    {
        if (!IsTreeKillForced(s)) return 0f;
        bool rescued = !IsTreeKillForced(s, s.treeHP + treeHeal, s.multiplier * itemMultiplier);
        //이대로면 어차피 패배하므로, 하나로 부족해도 다른 아이템과의 조합을 시도한다.
        return rescued ? rescueScore : partialScore;
    }

    //공격 배수를 올리는 아이템의 점수
    public static float ScoreBoost(in AIAttackState s, float itemMultiplier, float maxScore)
    {
        //이미 데미지를 줄인 턴에는 효과가 상쇄된다.
        if (s.multiplier < 1f) return 0f;
        //강화하면 막타를 피할 수 없게 되는 경우
        if (IsTreeKillForced(s, s.treeHP, s.multiplier * itemMultiplier)) return 0f;

        //추가 데미지는 방어력을 얻기 위한 것이므로, 부족한 방어력이 없으면 아낀다.
        float shortage = s.incomingDamage - s.defence;
        float gainWithoutItem = s.maxAtk * s.multiplier * s.conversionRate;
        if (shortage <= 0f) return 0f;
        if (gainWithoutItem <= 0f) return maxScore;
        return maxScore * Clamp(shortage / gainWithoutItem, 0f, 1f);
    }

    //눈 가리고 때리기: 최소/최대 중 하나로 결정되는 도박
    public static float ScoreBlind(in AIAttackState s, int lowDamage, int highDamage,
        float safeScore, float gambleScore)
    {
        if (s.overrideDamage >= 0 || s.multiplier < 1f) return 0f;
        if (FinalDamage(highDamage, s.multiplier) < s.treeHP) return safeScore;
        //확정 패배보다는 절반의 확률이 낫다.
        bool canSurvive = FinalDamage(lowDamage, s.multiplier) < s.treeHP;
        return IsTreeKillForced(s) && canSurvive ? gambleScore : 0f;
    }

    //상대가 막타를 칠 수밖에 없게 만드는 아이템(도발, 흰개미)의 점수
    //treeDamage: 상대 공격 전에 나무에 추가로 들어가는 데미지
    public static float ScoreFinisher(in AIAttackState s, int opponentMinAtk, float opponentMultiplier,
        float treeDamage, float score)
    {
        if (opponentMinAtk <= 0 || IsTreeKillForced(s)) return 0f;
        float treeAfter = PredictTreeHPAfterAttack(s);
        //아이템 없이도 이미 상대가 막타를 피할 수 없는 경우
        if (opponentMinAtk >= treeAfter) return 0f;
        return FinalDamage(opponentMinAtk, opponentMultiplier) >= treeAfter - treeDamage ? score : 0f;
    }

    //기력 이월로 다음 날 실제로 늘어나는 기력
    public static int CarryOverGain(int energyAfterUse, int energyIncome, int maxEnergy)
    {
        return Math.Min(energyIncome + Math.Max(0, energyAfterUse), maxEnergy) - Math.Min(energyIncome, maxEnergy);
    }

    //남은 기력이 다음 날로 넘어가지 않는 마지막 웨이브에는 아낄 이유가 없다.
    public static float UsageThreshold(float normal, float endOfDay, bool lastWave, bool canCarryOver)
    {
        return lastWave && !canCarryOver ? Math.Min(normal, endOfDay) : normal;
    }

    //오늘 밤 피해가 남은 마을 체력에서 차지하는 비율
    public static float VillageThreat(float incomingDamage, float defence, float villageHP)
    {
        float shortage = incomingDamage - defence;
        if (shortage <= 0f) return 0f;
        return villageHP <= 0f ? 1f : Clamp(shortage / villageHP, 0f, 1f);
    }

    //부족한 방어력 비율(0: 충분함, 1: 방어력 없음)
    public static float DefenceDeficit(float incomingDamage, float defence)
    {
        if (incomingDamage <= 0f) return 0f;
        return Clamp(1f - defence / incomingDamage, 0f, 1f);
    }

    private static float Clamp(float value, float min, float max)
    {
        return Math.Max(min, Math.Min(max, value));
    }
}

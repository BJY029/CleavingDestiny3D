using UnityEngine;

public class AITreeAttacker : AILogicModule
{
    [Header("AI 컨트롤 오차 범위")]
    public float jitterMin = -50f;
    public float jitterMax = 50f;

    /// <summary>
    /// Return base damage(before item multipliers) when TryHit method called
    /// </summary>
    public int SelectDamage()
    {
        AIAttackState attack = brain.GetCurAIStat(brain.MyActorNum).attack;
        int damage = AICombatMath.ChooseBaseDamage(attack, Random.Range(jitterMin, jitterMax));

        Debug.Log($"[AI {brain.MyActorNum}] Damage : {damage} x{attack.multiplier} / TreeHP : {attack.treeHP}, " +
            $"Defence : {attack.defence}/{attack.incomingDamage}, ForcedKill : {AICombatMath.IsTreeKillForced(attack)}");
        return damage;
    }
}

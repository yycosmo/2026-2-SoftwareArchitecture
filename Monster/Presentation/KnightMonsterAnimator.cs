using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(
    typeof(KnightMonsterAI),
    typeof(MonsterAttack),
    typeof(NetworkHealth))]
public sealed class KnightMonsterAnimator : MonsterAnimatorBase
{
    private static readonly int KickTriggerHash = Animator.StringToHash("Kick");
    private static readonly int IsPlantedHash = Animator.StringToHash("IsPlanted");

    private KnightMonsterAI knightAI;
    private int lastKickSequence;
    private bool hasCachedKickSequence;

    protected override bool SupportsHitReaction => false;
    // 베기는 Upper Body 레이어에서 돌므로 휘두르며 따라가는 동안 다리는 걷기를 유지합니다. 멈추면 Lower Body 레이어가 클립의 다리를 씁니다.
    protected override bool ForceIdleWhileAttacking => false;

    // Locomotion이 Idle(0)/Walk(1) 둘뿐이라 대기 자리로 돌아가는 걸음도 추격과 같은 Walk로 재생합니다.
    protected override float ResolveNormalizedSpeed(bool isChasing)
    {
        return ChaseNormalizedSpeed;
    }

    protected override void EnsureMonsterSpecificReferences()
    {
        if (knightAI == null)
        {
            knightAI = GetComponent<KnightMonsterAI>();
        }
    }

    // 복제된 KickSequence 변화로 발차기 트리거를 겁니다(MonsterAnimatorBase의 Attack 트리거와 같은 방식).
    protected override void ApplyMonsterSpecificParameters(bool forceIdle)
    {
        if (knightAI == null || knightAI.Object == null || !knightAI.Object.IsValid)
        {
            return;
        }

        // 기동 전·경계 중·깨어나기 직전 멈춰 있는 동안은 칼을 꽂은 대기자세로 섭니다. 눈에 불이 들어오는 순간(Awaken) 칼을 뽑습니다.
        TargetAnimator.SetBool(
            IsPlantedHash,
            knightAI.CurrentState is KnightMonsterState.Dormant
                or KnightMonsterState.Guard
                or KnightMonsterState.Stirring);

        int kickSequence = knightAI.KickSequence;
        if (!hasCachedKickSequence)
        {
            hasCachedKickSequence = true;
            lastKickSequence = kickSequence;
            return;
        }

        if (kickSequence == lastKickSequence)
        {
            return;
        }

        lastKickSequence = kickSequence;
        if (!forceIdle)
        {
            TargetAnimator.SetTrigger(KickTriggerHash);
        }
    }

    protected override void ResetMonsterSpecificParameters()
    {
        if (TargetAnimator != null)
        {
            TargetAnimator.ResetTrigger(KickTriggerHash);
        }

        hasCachedKickSequence = false;
    }
}

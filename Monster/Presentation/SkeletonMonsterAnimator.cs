using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(
    typeof(SkeletonMonsterAI),
    typeof(MonsterAttack),
    typeof(NetworkHealth))]
public sealed class SkeletonMonsterAnimator : MonsterAnimatorBase
{
    // 휘두르기는 Upper Body 레이어에서 돌므로 휘두르며 따라가는 동안 다리는 달리기를 유지합니다. 멈추면 Lower Body 레이어가 클립의 다리를 씁니다.
    protected override bool ForceIdleWhileAttacking => false;
}

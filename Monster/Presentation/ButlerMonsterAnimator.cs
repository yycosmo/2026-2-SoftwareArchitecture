using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(
    typeof(ButlerMonsterAI),
    typeof(MonsterAttack),
    typeof(NetworkHealth))]
public sealed class ButlerMonsterAnimator : MonsterAnimatorBase
{
    private static readonly int IsLootingHash = Animator.StringToHash("IsLooting");
    private static readonly int IsLookingAroundHash = Animator.StringToHash("IsLookingAround");
    private static readonly int IsReachingItemHash = Animator.StringToHash("IsReachingItem");
    private static readonly int LootDepthHash = Animator.StringToHash("LootDepth");

    private ButlerMonsterAI butlerAI;

    // Choke Lift는 Upper Body 레이어에서 돌므로 손을 뻗으며 따라가는 동안 다리는 달리기를 유지합니다. 멈추면 Lower Body 레이어가 클립의 다리를 씁니다.
    protected override bool ForceIdleWhileAttacking => false;

    protected override void EnsureMonsterSpecificReferences()
    {
        if (butlerAI == null)
        {
            butlerAI = GetComponent<ButlerMonsterAI>();
        }
    }

    // 복제된 상태로 물건을 줍거나 내려놓는 동안 숙였다가 일어서는 Loot 동작을, 높이 있는 물건을 집는 동안 오른팔을 뻗는 동작을,
    // 오르골을 못 찾은 곳에서는 둘러보는 동작을 재생합니다. 손 뻗기가 끝나면 Item Reach 레이어 전이로 팔이 원래 자세로 돌아옵니다.
    protected override void ApplyMonsterSpecificParameters(bool forceIdle)
    {
        if (butlerAI == null || butlerAI.Object == null || !butlerAI.Object.IsValid)
        {
            return;
        }

        ApplyLootDepth();
        TargetAnimator.SetBool(
            IsLootingHash,
            butlerAI.CurrentState is ButlerMonsterState.PickUpItem
                or ButlerMonsterState.PutDownItem);
        TargetAnimator.SetBool(
            IsLookingAroundHash,
            butlerAI.CurrentState == ButlerMonsterState.LookAround);
        TargetAnimator.SetBool(
            IsReachingItemHash,
            butlerAI.CurrentState == ButlerMonsterState.ReachItem);
    }

    // 주울 때는 복제된 물건 윗면 높이에 손이 오도록, 내려놓을 때는 바닥에 손이 오도록 숙이는 깊이를 고릅니다.
    // 그 밖의 상태에서는 바꾸지 않아, 줍기가 끝나 일어서는 동작이 섞여 빠지는 동안 깊이가 튀지 않습니다.
    private void ApplyLootDepth()
    {
        ButlerItemCarryConfig config = butlerAI.Definition != null ? butlerAI.Definition.ItemCarry : null;
        if (config == null)
        {
            return;
        }

        float palmHeight;
        switch (butlerAI.CurrentState)
        {
            case ButlerMonsterState.PickUpItem:
                palmHeight = butlerAI.PickupTargetPoint.y - butlerAI.transform.position.y;
                break;
            case ButlerMonsterState.PutDownItem:
                palmHeight = 0f;
                break;
            default:
                return;
        }

        config.EvaluateLootPose(palmHeight, out float depth, out _);
        TargetAnimator.SetFloat(LootDepthHash, depth);
    }

    protected override void ResetMonsterSpecificParameters()
    {
        if (TargetAnimator != null)
        {
            TargetAnimator.SetBool(IsLootingHash, false);
            TargetAnimator.SetBool(IsLookingAroundHash, false);
            TargetAnimator.SetBool(IsReachingItemHash, false);
        }
    }
}

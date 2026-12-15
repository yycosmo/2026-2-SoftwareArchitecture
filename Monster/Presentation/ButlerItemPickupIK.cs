using UnityEngine;

/// <summary>
/// 집사가 물건을 집을 때 애니메이션이 정한 손 위치를 오른손바닥이 물건 윗면에 닿도록 IK로 옮깁니다.
/// 숙여서 주울 때(Base Layer의 LootBegin·LootStop)와 높이 있는 물건에 손을 뻗을 때(Item Reach 레이어) 모두 씁니다.
/// 숙이기는 물건 높이에 맞춰 깊이를 고르고(ButlerMonsterAnimator), 손 뻗기 클립은 어깨 높이로 뻗으므로 남은 차이를 여기서 맞춥니다.
/// 가중치는 숙이기면 LootBegin 동안 0에서 1로 오르고 LootStop 동안 0으로 내려가며, 손 뻗기면 클립 커브가 채우는 ItemReachIK 파라미터입니다.
/// 목표 위치는 호스트가 복제한 ButlerMonsterAI.PickupTargetPoint입니다. 손목 회전은 애니메이션을 따릅니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public sealed class ButlerItemPickupIK : MonoBehaviour
{
    private const int BaseLayer = 0;
    private const string ItemReachLayerName = "Item Reach";
    private static readonly int ItemReachIKHash = Animator.StringToHash("ItemReachIK");
    private static readonly int LootBeginStateHash = Animator.StringToHash("LootBegin");
    private static readonly int LootStopStateHash = Animator.StringToHash("LootStop");

    private Animator animator;
    private ButlerMonsterAI butlerAI;
    private ButlerItemCarrier itemCarrier;
    private int itemReachLayer;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        butlerAI = GetComponentInParent<ButlerMonsterAI>();
        itemCarrier = GetComponentInParent<ButlerItemCarrier>();
        itemReachLayer = animator.GetLayerIndex(ItemReachLayerName);
    }

    private void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != BaseLayer && layerIndex != itemReachLayer)
        {
            return;
        }

        float weight = 0f;
        if (butlerAI != null && butlerAI.Object != null && butlerAI.Object.IsValid)
        {
            // 숙이기는 내려놓을 때도 같은 상태를 지나므로 줍는 중일 때만 씁니다.
            // 손 뻗기 커브는 ItemReach 상태와, 끝난 뒤 팔이 돌아오는 전환 동안에만 0보다 큽니다.
            weight = layerIndex == BaseLayer
                ? butlerAI.CurrentState == ButlerMonsterState.PickUpItem ? GetLootWeight() : 0f
                : animator.GetFloat(ItemReachIKHash);
        }

        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
        if (weight <= 0f)
        {
            return;
        }

        // IK는 손 본을 옮기므로, 손바닥 소켓이 물건에 오도록 소켓과 손 본 사이만큼 목표를 당깁니다.
        itemCarrier.TryGetHeldItemPose(out Vector3 palmPosition, out _);
        Vector3 handPosition = animator.GetBoneTransform(HumanBodyBones.RightHand).position;
        animator.SetIKPosition(
            AvatarIKGoal.RightHand,
            butlerAI.PickupTargetPoint - (palmPosition - handPosition));
    }

    // 숙이는 동안(LootBegin) 손이 내려가는 만큼 0에서 1로 오르고, 일어서는 동안(LootStop) 1에서 0으로 내려갑니다.
    private float GetLootWeight()
    {
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(BaseLayer);
        if (animator.IsInTransition(BaseLayer))
        {
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(BaseLayer);
            if (next.shortNameHash == LootBeginStateHash)
            {
                return Mathf.SmoothStep(0f, 1f, next.normalizedTime);
            }
        }

        if (current.shortNameHash == LootBeginStateHash)
        {
            return Mathf.SmoothStep(0f, 1f, current.normalizedTime);
        }

        if (current.shortNameHash == LootStopStateHash)
        {
            return 1f - Mathf.SmoothStep(0f, 1f, current.normalizedTime);
        }

        return 0f;
    }
}

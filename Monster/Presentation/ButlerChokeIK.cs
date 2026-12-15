using Fusion;
using UnityEngine;

/// <summary>
/// Choke Lift는 Upper Body 레이어에서 돌아 클립의 엉덩이 회전(약 -55~-64°)이 빠지므로 오른손이 몸 오른쪽 옆으로 뻗고 머리도 오른쪽을 봅니다.
/// 오른손은 애니메이션이 계산한 목표를 오른어깨를 지나는 수직축 기준으로 몸 정면까지 돌려, 팔 길이와 손 높이는 클립 그대로 두고 방향만 바로잡습니다.
/// 머리는 LookAt IK로 공격 대상 플레이어의 머리를 봅니다.
/// 가중치는 ChokeLift 클립 커브가 채우는 ChokeHandAim·ChokeLookAt 파라미터입니다.
/// IK 패스가 켜진 레이어마다 불리므로 Upper Body 레이어에서만 오른손을 정해, 다른 레이어의 손 IK(ButlerItemPickupIK)를 덮지 않습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public sealed class ButlerChokeIK : MonoBehaviour
{
    private const string UpperBodyLayerName = "Upper Body";
    private static readonly int ChokeHandAimHash = Animator.StringToHash("ChokeHandAim");
    private static readonly int ChokeLookAtHash = Animator.StringToHash("ChokeLookAt");

    private const float LookBodyWeight = 0.3f;
    private const float LookHeadWeight = 1f;
    private const float LookClampWeight = 0.5f;

    private Animator animator;
    private MonsterAttack monsterAttack;
    private NetworkObject lookTarget;
    private Transform lookTargetHead;
    private int upperBodyLayer;

    private void Awake()
    {
        animator = GetComponent<Animator>();
        monsterAttack = GetComponentInParent<MonsterAttack>();
        upperBodyLayer = animator.GetLayerIndex(UpperBodyLayerName);
    }

    private void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != upperBodyLayer)
        {
            return;
        }

        AimRightHand();
        LookAtTarget();
    }

    private void AimRightHand()
    {
        float weight = animator.GetFloat(ChokeHandAimHash);
        animator.SetIKPositionWeight(AvatarIKGoal.RightHand, weight);
        animator.SetIKRotationWeight(AvatarIKGoal.RightHand, weight);
        if (weight <= 0f)
        {
            return;
        }

        Vector3 shoulder = animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
        Vector3 hand = animator.GetIKPosition(AvatarIKGoal.RightHand);
        Vector3 toHand = hand - shoulder;
        Vector3 flatToHand = new(toHand.x, 0f, toHand.z);
        Vector3 forward = new(transform.forward.x, 0f, transform.forward.z);
        if (flatToHand.sqrMagnitude <= Mathf.Epsilon || forward.sqrMagnitude <= Mathf.Epsilon)
        {
            return;
        }

        Quaternion aim = Quaternion.FromToRotation(flatToHand, forward);
        animator.SetIKPosition(AvatarIKGoal.RightHand, shoulder + aim * toHand);
        animator.SetIKRotation(
            AvatarIKGoal.RightHand,
            aim * animator.GetIKRotation(AvatarIKGoal.RightHand));
    }

    private void LookAtTarget()
    {
        float weight = animator.GetFloat(ChokeLookAtHash);
        Transform head = weight > 0f ? GetTargetHead() : null;
        if (head == null)
        {
            animator.SetLookAtWeight(0f);
            return;
        }

        animator.SetLookAtPosition(head.position);
        animator.SetLookAtWeight(
            weight,
            LookBodyWeight,
            LookHeadWeight,
            0f,
            LookClampWeight);
    }

    private Transform GetTargetHead()
    {
        NetworkObject target = monsterAttack != null &&
                               monsterAttack.Object != null &&
                               monsterAttack.Object.IsValid
            ? monsterAttack.AttackTarget
            : null;
        if (target != lookTarget)
        {
            lookTarget = target;
            PlayerAnimatorController targetAnimator = target != null
                ? target.GetComponentInChildren<PlayerAnimatorController>(true)
                : null;
            lookTargetHead = targetAnimator != null
                ? targetAnimator.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head)
                : null;
        }

        return lookTargetHead;
    }
}

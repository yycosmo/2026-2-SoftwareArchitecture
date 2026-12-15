using UnityEngine;

/// <summary>
/// 몬스터에게 던져져 눕고 일어나는 동안 로컬 1인칭 시점을 몸 애니메이션의 머리 본에 붙입니다.
/// 평소의 눈 위치·시선과 머리 본 시점을 가중치로 섞어 넘어지는 시점이 그대로 보이게 하고,
/// PlayerCamera가 1인칭 포즈를 정할 때 Apply로 반영합니다.
/// </summary>
// Animator 평가가 끝난 뒤 머리 본을 읽어야 하므로 LateUpdate에서 돌고, PlayerCamera(-50)보다 먼저 끝나야 합니다.
[DefaultExecutionOrder(-80)]
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerLook), typeof(PlayerStatus))]
public sealed class PlayerGrabView : MonoBehaviour
{
    [Tooltip("머리 본 기준 눈 위치입니다. 머리 본 로컬 축이 아니라 시점 회전 기준(앞 z, 위 y)으로 적용합니다.")]
    [SerializeField] private Vector3 eyeOffset = new(0f, 0.07f, 0.1f);

    [Tooltip("평소 시점과 머리 시점 사이를 오가는 시간(초)입니다.")]
    [SerializeField, Min(0.01f)] private float blendTime = 0.25f;

    private PlayerLook look;
    private PlayerStatus status;
    private Transform head;
    // 바인드 포즈에서 머리 본 회전을 모델 전방 기준 시점 회전으로 바꾸는 보정값입니다.
    private Quaternion headToView = Quaternion.identity;
    private float weight;
    private Vector3 headViewOrigin;
    private Quaternion headViewRotation = Quaternion.identity;

    private void Awake()
    {
        look = GetComponent<PlayerLook>();
        status = GetComponent<PlayerStatus>();

        PlayerAnimatorController animatorController =
            GetComponentInChildren<PlayerAnimatorController>(true);
        Animator animator = animatorController != null
            ? animatorController.GetComponent<Animator>()
            : null;
        head = animator != null ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
        if (head != null)
        {
            headToView = Quaternion.Inverse(head.rotation) * animator.transform.rotation;
        }
    }

    private void LateUpdate()
    {
        bool followHead = head != null && status.IsDowned && look.IsLocallyControlled;
        weight = Mathf.MoveTowards(weight, followHead ? 1f : 0f, Time.deltaTime / blendTime);
        if (weight <= 0f)
        {
            return;
        }

        headViewRotation = head.rotation * headToView;
        headViewOrigin = head.position + headViewRotation * eyeOffset;
    }

    /// <summary>
    /// 1인칭 눈 위치와 시선 회전을 현재 가중치만큼 머리 본 시점으로 섞습니다.
    /// </summary>
    public void Apply(ref Vector3 origin, ref Quaternion rotation)
    {
        if (weight <= 0f)
        {
            return;
        }

        origin = Vector3.Lerp(origin, headViewOrigin, weight);
        rotation = Quaternion.Slerp(rotation, headViewRotation, weight);
    }
}

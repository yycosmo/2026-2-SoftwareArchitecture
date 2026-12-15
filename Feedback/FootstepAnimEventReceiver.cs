using UnityEngine;

/// <summary>
/// 이동 클립의 OnFootstep 애니메이션 이벤트를 받아 부모의 FootstepEmitter에 전달합니다.
/// 애니메이션 이벤트는 Animator가 있는 오브젝트의 컴포넌트만 받을 수 있으므로 Animator 옆에 둡니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public sealed class FootstepAnimEventReceiver : MonoBehaviour
{
    Animator animator;
    FootstepEmitter footstepEmitter;

    void Awake()
    {
        animator = GetComponent<Animator>();
        footstepEmitter = GetComponentInParent<FootstepEmitter>();
    }

    // 이동 클립의 애니메이션 이벤트가 호출합니다.
    void OnFootstep(AnimationEvent animationEvent)
    {
        if (footstepEmitter == null)
        {
            return;
        }

        footstepEmitter.OnFootstepEvent(animator, animationEvent);
    }
}

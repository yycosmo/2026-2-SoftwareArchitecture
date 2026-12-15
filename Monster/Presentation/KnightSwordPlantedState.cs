using UnityEngine;

/// <summary>
/// 기사 Dormant 대기자세 상태에 붙어, 자세가 바뀌는 순간 칼을 바닥 소켓과 손 소켓으로 옮깁니다.
/// </summary>
public sealed class KnightSwordPlantedState : StateMachineBehaviour
{
    public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        animator.GetComponent<KnightSwordSocketView>().SetPlanted(true);
    }

    public override void OnStateExit(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
    {
        animator.GetComponent<KnightSwordSocketView>().SetPlanted(false);
    }
}

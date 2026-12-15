using Fusion;
using UnityEngine;

/// <summary>
/// 휴머노이드 몬스터의 공격·피격 연출 Cue를 모든 클라이언트에 전달합니다.
/// 발소리는 FootstepEmitter가 이동 클립의 애니메이션 이벤트로 재생합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkFeedbackEmitter), typeof(MonsterAttack))]
public class HumanoidMonsterFeedbackAdapter : NetworkBehaviour
{
    NetworkFeedbackEmitter feedbackEmitter;
    MonsterAttack monsterAttack;

    void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
        monsterAttack = GetComponent<MonsterAttack>();
    }

    // 공격 클립의 애니메이션 이벤트에서 HumanoidMonsterAnimEventAdapter를 거쳐 호출됩니다.
    // 죽음·피격·기절로 취소된 공격도 공격 상태에서 빠져나가는 전환 동안 클립 이벤트가 오므로, 진행 중인 공격일 때만 냅니다.
    public void PlayAttackFeedback()
    {
        if (!monsterAttack.IsAttacking)
        {
            return;
        }

        feedbackEmitter.EmitOneShot(FeedbackCueId.Attack, FeedbackAudience.AllClients, PlayerRef.None);
    }

    // 집사가 플레이어를 붙잡은 순간 ButlerChokeHold가 호출합니다.
    public void PlayTauntFeedback()
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.Taunt, FeedbackAudience.AllClients, PlayerRef.None);
    }

    // 몬스터 AI가 피격 처리 시 호출합니다.
    public void PlayDamagedFeedback()
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.Damaged, FeedbackAudience.AllClients, PlayerRef.None);
    }

    // 몬스터 AI가 대기자세에서 깨어날 때 호출합니다.
    public void PlayAwakenFeedback()
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.Awaken, FeedbackAudience.AllClients, PlayerRef.None);
    }

    // 몬스터 AI가 사망 처리 시 호출합니다.
    public void PlayDiedFeedback()
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.Died, FeedbackAudience.AllClients, PlayerRef.None);
    }

    // 죽은 몸이 바닥에 부딪힌 순간 CorpseLandFeedback이 호출합니다.
    public void PlayBodyLandFeedback()
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.BodyLand, FeedbackAudience.AllClients, PlayerRef.None);
    }
}

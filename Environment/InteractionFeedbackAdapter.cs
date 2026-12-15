using Fusion;
using UnityEngine;

/// <summary>
/// 물체에 상호작용이 이루어졌을 때 해당 상호작용을 연출 Cue로 변환합니다.
/// 연출 내용과 재생은 담당하지 않습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkFeedbackEmitter))]
public class InteractionFeedbackAdapter : MonoBehaviour
{
    protected NetworkFeedbackEmitter feedbackEmitter;

    void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
    }

    public void PlayLocalInteractionOnFeedback()
    {
        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.InteractionOn);
    }

    public void PlayInteractionOnFeedback(FeedbackAudience audience, PlayerRef targetPlayer)
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.InteractionOn, audience, targetPlayer);
    }

    public void PlayLocalInteractionOffFeedback()
    {
        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.InteractionOff);
    }

    public void PlayInteractionOffFeedback(FeedbackAudience audience, PlayerRef targetPlayer)
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.InteractionOff, audience, targetPlayer);
    }

    public void PlayLocalLongInteractionFeedback()
    {
        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.LongInteraction);
    }

    public void PlayLongInteractionFeedback(FeedbackAudience audience, PlayerRef targetPlayer)
    {
        feedbackEmitter.EmitOneShot(FeedbackCueId.LongInteraction, audience, targetPlayer);
    }
}

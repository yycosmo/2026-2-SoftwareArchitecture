using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkFeedbackEmitter))]
public class PlayerUIFeedbackAdapter : MonoBehaviour
{
    private NetworkFeedbackEmitter feedbackEmitter;

    void Awake()
    {
        feedbackEmitter = GetComponent<NetworkFeedbackEmitter>();
    }

    public void PlayDamagedFeedback()
    {
        feedbackEmitter.PlayLocalOneShot(FeedbackCueId.Damaged);
    }
}

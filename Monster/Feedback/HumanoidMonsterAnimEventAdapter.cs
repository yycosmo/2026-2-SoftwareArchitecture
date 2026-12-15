using UnityEngine;

/// <summary>
/// 애니메이션 이벤트를 통해 FeedbackAdapter를 호출합니다.
/// </summary>
public class HumanoidMonsterAnimEventAdapter : MonoBehaviour
{
    HumanoidMonsterFeedbackAdapter feedbackAdapter;

    void Awake()
    {
        feedbackAdapter = GetComponentInParent<HumanoidMonsterFeedbackAdapter>();
    }

    void PlayAttackFeedbackRequest()
    {
        feedbackAdapter.PlayAttackFeedback();
    }
}

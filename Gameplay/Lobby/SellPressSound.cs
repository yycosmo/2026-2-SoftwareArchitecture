using UnityEngine;

/// <summary>
/// [로비 컴퓨터 발송] SELL이 받아들여진 순간(SELL 진행 중이 될 때) 모든 클라이언트에서 표지판 누름음을 재생합니다.
/// 진행 여부는 LobbySessionState에서 읽으므로 누른 사람이 아니어도 같은 순간에 듣습니다.
/// 실제 클립은 연결된 FeedbackPlayer의 InteractionOn Cue에 바인딩된 MMF_Player가 정의합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SellPressSound : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 발송] 진행 단계를 읽을 SELL 버튼(CallShippingTruck 동작의 LobbyWorldButton)입니다.")]
    [SerializeField] private LobbyWorldButton button;

    [Tooltip("[로비 컴퓨터 발송] SELL이 받아들여진 순간 누름음(InteractionOn Cue)을 재생할 FeedbackPlayer입니다.")]
    [SerializeField] private FeedbackPlayer feedbackPlayer;

    private bool wasInProgress;

    private void Update()
    {
        bool inProgress = button.IsSellInProgress;
        if (inProgress && !wasInProgress)
        {
            feedbackPlayer.Play(FeedbackCueId.InteractionOn);
        }

        wasInProgress = inProgress;
    }
}

using UnityEngine;

/// <summary>
/// 로비 구매 테이블에서 구매가 확정됐을 때 구매 연출을 이 기기에서 재생합니다.
/// 구매 판정은 State Authority의 LobbyShopService가 하고, 확정되면 LobbySessionGateway의 RPC가
/// 모든 클라이언트의 LobbyWorldButton을 거쳐 이 컴포넌트를 호출합니다.
/// 실제 소리와 연출 내용은 FeedbackPlayer에 연결된 MMF_Player가 정의하며,
/// 이 컴포넌트는 "구매 확정"을 ItemPurchase Cue로 바꾸는 역할만 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyPurchaseFeedback : MonoBehaviour
{
    [Tooltip("[로비 구매 연출] LobbyPurchaseFeedback이 구매 확정 시 ItemPurchase Cue를 재생할 FeedbackPlayer입니다. 비워 두면 같은 오브젝트의 FeedbackPlayer를 사용합니다.")]
    [SerializeField] private FeedbackPlayer feedbackPlayer;

    private bool hasWarnedMissingPlayer;

    private void Reset()
    {
        feedbackPlayer = GetComponent<FeedbackPlayer>();
    }

    private void Awake()
    {
        // Inspector에서 비워 둔 경우 같은 오브젝트의 FeedbackPlayer를 사용합니다.
        if (feedbackPlayer == null)
        {
            feedbackPlayer = GetComponent<FeedbackPlayer>();
        }
    }

    /// <summary>
    /// 구매가 확정됐을 때 LobbySessionGateway의 RPC가 호출합니다. ItemPurchase Cue를 재생합니다.
    /// </summary>
    public void PlayPurchaseCompleted()
    {
        if (feedbackPlayer == null)
        {
            if (!hasWarnedMissingPlayer)
            {
                hasWarnedMissingPlayer = true;
                Debug.LogWarning(
                    $"{nameof(LobbyPurchaseFeedback)}: FeedbackPlayer가 연결되지 않아 구매 연출을 재생하지 않습니다.",
                    this);
            }

            return;
        }

        feedbackPlayer.Play(FeedbackCueId.ItemPurchase);
    }
}

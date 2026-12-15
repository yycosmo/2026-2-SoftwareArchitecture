using UnityEngine;

/// <summary>
/// 가구 문짝·서랍의 열림 상태 변화를 여닫는 효과음으로 표현하는 로컬 뷰입니다.
/// 여는 소리는 열기 시작에 재생하고, 닫는 소리는 클립의 "딱" 시점이 닫힘 순간과 겹치도록
/// 닫히기 closeImpactTime초 전에 재생합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(CabinetLeafController), typeof(FeedbackPlayer))]
public sealed class CabinetLeafFeedback : MonoBehaviour
{
    [Tooltip("닫는 소리 클립 시작부터 \"딱\" 소리까지의 시간(초)입니다. 문짝이 닫히기 이만큼 전에 재생합니다.")]
    [SerializeField, Min(0f)] private float closeImpactTime;

    private CabinetLeafController leafController;
    private FeedbackPlayer feedbackPlayer;
    private bool[] appliedOpen;
    private bool[] pendingClose;
    private bool hasAppliedState;

    private void Awake()
    {
        leafController = GetComponent<CabinetLeafController>();
        feedbackPlayer = GetComponent<FeedbackPlayer>();
    }

    private void LateUpdate()
    {
        if (!leafController.HasRequiredReferences || !leafController.IsSpawned)
        {
            hasAppliedState = false;
            return;
        }

        CabinetLeafInteractable[] leaves = leafController.Leaves;
        if (appliedOpen == null || appliedOpen.Length != leaves.Length)
        {
            appliedOpen = new bool[leaves.Length];
            pendingClose = new bool[leaves.Length];
            hasAppliedState = false;
        }

        for (int i = 0; i < leaves.Length; i++)
        {
            // 양쪽 문은 함께 움직이므로 앞 인덱스 문짝 하나만 소리를 냅니다.
            int pairedIndex = System.Array.IndexOf(leaves, leaves[i].PairedLeaf);
            if (pairedIndex >= 0 && pairedIndex < i)
            {
                continue;
            }

            bool open = leafController.IsOpen(i);

            // 초기 상태(Spawned 직후, 늦은 입장)는 소리 없이 기록만 합니다.
            if (!hasAppliedState)
            {
                appliedOpen[i] = open;
                pendingClose[i] = false;
                continue;
            }

            if (open != appliedOpen[i])
            {
                appliedOpen[i] = open;
                pendingClose[i] = !open;
                if (open)
                {
                    feedbackPlayer.Play(FeedbackCueId.InteractionOn);
                }
            }

            // 닫힘까지 남은 시간이 "딱" 시점 이하가 되면 닫는 소리를 시작합니다.
            if (pendingClose[i] &&
                leafController.GetRenderOpenProgress(i) * leafController.SwingDuration <=
                closeImpactTime)
            {
                pendingClose[i] = false;
                feedbackPlayer.Play(FeedbackCueId.InteractionOff);
            }
        }

        hasAppliedState = true;
    }
}

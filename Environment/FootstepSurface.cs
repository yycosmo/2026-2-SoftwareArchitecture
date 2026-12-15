using UnityEngine;

/// <summary>
/// 지면 콜라이더에 붙여 그 표면을 밟았을 때의 발소리 Cue를 지정합니다.
/// 이 컴포넌트가 없는 지면은 각 플레이어의 기본 Cue로 재생됩니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FootstepSurface : MonoBehaviour
{
    [Tooltip("이 표면을 밟았을 때 재생할 발소리 Cue입니다.")]
    [SerializeField] FeedbackCueId cueId = FeedbackCueId.FootstepWood;

    public FeedbackCueId CueId => cueId;
}

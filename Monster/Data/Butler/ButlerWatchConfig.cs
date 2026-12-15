using System;
using UnityEngine;

[Serializable]
public sealed class ButlerWatchConfig
{
    [Tooltip("순찰 중 가까운 플레이어를 바라볼 최대 거리입니다.")]
    [Min(0f)]
    public float PatrolWatchRange = 3f;
    [Tooltip("감시 범위로 정규화한 거리별 감시 반응 시간을 설정합니다. X축은 거리 비율, Y축은 반응 시간(초)입니다.")]
    public AnimationCurve WatchReactionTimeByNormalizedDistance = CreateDefaultWatchReactionCurve();
    [Tooltip("감시 후보나 대상을 놓친 뒤 누적 주의도가 완전히 감소하는 시간입니다.")]
    [Min(0f)]
    public float WatchAttentionDecayDuration = 0.75f;
    [Tooltip("감시 중 플레이어를 바라볼 위치를 새로 갱신하는 주기입니다. 0이면 매 네트워크 틱 갱신합니다.")]
    [Min(0f)]
    public float WatchPositionUpdateInterval = 0.25f;
    [Tooltip("감시가 확정된 뒤 플레이어를 계속 바라볼 최소 시간입니다.")]
    [Min(0f)]
    public float WatchDurationMin = 2.5f;
    [Tooltip("감시가 확정된 뒤 플레이어를 계속 바라볼 최대 시간입니다.")]
    [Min(0f)]
    public float WatchDurationMax = 3.5f;
    [Tooltip("감시가 끝난 뒤 다음 감시를 허용할 때까지의 최소 시간입니다.")]
    [Min(0f)]
    public float WatchCooldownMin = 2.5f;
    [Tooltip("감시가 끝난 뒤 다음 감시를 허용할 때까지의 최대 시간입니다.")]
    [Min(0f)]
    public float WatchCooldownMax = 3.5f;

    private static AnimationCurve CreateDefaultWatchReactionCurve()
    {
        return new AnimationCurve(
            new Keyframe(0f, 0.15f),
            new Keyframe(0.25f, 0.15f),
            new Keyframe(0.5f, 0.5f),
            new Keyframe(1f, 1.5f));
    }
}

using MoreMountains.Feedbacks;
using UnityEngine;

/// <summary>
/// 1인칭 카메라용 셰이커입니다. 기본 셰이커는 위치만 흔드는데 1인칭에서는 시선 방향이 그대로라
/// 거의 느껴지지 않으므로, 같은 Camera Shake 이벤트로 회전까지 함께 흔듭니다.
/// 지속 시간·주파수·위치 진폭은 피드백에서 오고, 회전 폭은 위치 진폭에 비례합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class FirstPersonCameraShaker : MMCameraShaker
{
    [Tooltip("위치 흔들림 진폭 1m당 더하는 회전 흔들림 각도(도)입니다. 피드백 진폭이 0.1m이면 이 값의 1/10만큼 흔들립니다.")]
    [SerializeField, Min(0f)] float rotationDegreesPerMeter = 60f;

    public override void ShakeCamera(
        float duration,
        float amplitude,
        float frequency,
        float amplitudeX,
        float amplitudeY,
        float amplitudeZ,
        bool useUnscaledTime)
    {
        // 기본 셰이커의 쿨다운에 걸리면 위치도 회전도 흔들지 않습니다.
        if (Time.unscaledTime - _shakeStartedTimestamp < CooldownBetweenShakes)
        {
            return;
        }

        base.ShakeCamera(
            duration,
            amplitude,
            frequency,
            amplitudeX,
            amplitudeY,
            amplitudeZ,
            useUnscaledTime);

        // 기본 셰이커와 같은 규칙으로 축별 진폭이 하나라도 있으면 그쪽을 기준으로 삼습니다.
        bool hasAxisAmplitude = amplitudeX != 0f || amplitudeY != 0f || amplitudeZ != 0f;
        float positionAmplitude = hasAxisAmplitude
            ? Mathf.Max(amplitudeX, amplitudeY, amplitudeZ)
            : amplitude;
        float degrees = positionAmplitude * rotationDegreesPerMeter;

        WiggleProperties rotation = _wiggle.RotationWiggleProperties;
        rotation.AmplitudeMin = Vector3.one * -degrees;
        rotation.AmplitudeMax = Vector3.one * degrees;
        rotation.FrequencyMin = frequency;
        rotation.FrequencyMax = frequency;
        rotation.NoiseFrequencyMin = frequency * Vector3.one;
        rotation.NoiseFrequencyMax = frequency * Vector3.one;
        rotation.UseUnscaledTime = useUnscaledTime;
        _wiggle.WiggleRotation(duration);
    }
}

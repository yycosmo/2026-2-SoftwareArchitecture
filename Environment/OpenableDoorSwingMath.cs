using UnityEngine;

/// <summary>
/// 문짝 회전과 진행도 계산을 시뮬레이션(권한)과 렌더(뷰)가 같은 수식으로 공유합니다.
/// </summary>
internal static class OpenableDoorSwingMath
{
    /// <summary>
    /// 닫힌 회전을 기준으로 열림 진행도에 해당하는 문짝 로컬 회전을 구합니다.
    /// swingSign은 +1이면 openAngle 방향, -1이면 반대 방향으로 엽니다.
    /// </summary>
    public static Quaternion GetLeafLocalRotation(
        Quaternion closedLocalRotation,
        float openAngle,
        int swingSign,
        float progress)
    {
        float clampedProgress = Mathf.Clamp01(progress);
        float targetAngle = openAngle * (swingSign < 0 ? -1f : 1f);
        float angle = Mathf.SmoothStep(0f, targetAngle, clampedProgress);
        return closedLocalRotation * Quaternion.AngleAxis(angle, Vector3.up);
    }

    /// <summary>
    /// 부서진 문짝이 바닥 모서리(로컬 X축)를 축으로 쓰러지는 로컬 자세를 구합니다.
    /// fallSign은 +1이면 문짝 앞면(로컬 +Z) 쪽으로, -1이면 반대쪽으로 넘어집니다.
    /// 문짝 피벗은 두께의 한쪽 면에 있어 피벗을 축으로 돌리면 문짝이 바닥에 묻히므로,
    /// 넘어지는 쪽 바닥 모서리(fallEdgeLocalOffset)를 축으로 돌린 만큼 위치를 보정합니다.
    /// 중력처럼 점점 빨라지도록 진행도를 제곱합니다.
    /// </summary>
    public static void GetFallenLeafLocalPose(
        Vector3 closedLocalPosition,
        Quaternion closedLocalRotation,
        Vector3 fallEdgeLocalOffset,
        int fallSign,
        float progress,
        out Vector3 localPosition,
        out Quaternion localRotation)
    {
        float clampedProgress = Mathf.Clamp01(progress);
        float angle = 90f * (fallSign < 0 ? -1f : 1f) * clampedProgress * clampedProgress;
        Quaternion fall = Quaternion.AngleAxis(angle, Vector3.right);
        localRotation = closedLocalRotation * fall;
        localPosition = closedLocalPosition +
            closedLocalRotation * (fallEdgeLocalOffset - fall * fallEdgeLocalOffset);
    }

    /// <summary>
    /// 전환 시작 틱부터 경과한 시간을 지속 시간으로 나눠 0~1 진행도를 구합니다.
    /// alpha는 렌더 보간용 틱 내 비율(0~1)입니다.
    /// </summary>
    public static float ProgressFromTicks(
        int currentTick,
        int startTick,
        float alpha,
        float tickDeltaTime,
        float duration)
    {
        if (duration <= Mathf.Epsilon || tickDeltaTime <= Mathf.Epsilon)
        {
            return 1f;
        }

        float elapsedTicks = currentTick - startTick + Mathf.Clamp01(alpha);
        return Mathf.Clamp01(elapsedTicks * tickDeltaTime / duration);
    }
}

using UnityEngine;

/// <summary>
/// [달리기 제한] 이 클라이언트의 로컬 플레이어가 일정 시간 달리지 못하게 막는 정적 상태입니다.
/// 섬광탄 눈부심(FlashbangFlashView)이 BlockFor로 막을 시간을 넘기고, LocalInputController가 네트워크 입력을 만들 때
/// IsBlocked면 달리기 입력(isSprinting)을 끕니다. 속도와 스태미나 소모가 모두 이 입력을 보므로 둘 다 걷기로 처리됩니다.
/// 눈부심은 당한 본인 화면에서만 판정하므로, 그 본인(Input Authority)의 입력에서 막는 것으로 충분합니다.
/// </summary>
public static class LocalSprintBlock
{
    // 달리기를 다시 허용할 시각(Time.time)입니다.
    private static float blockedUntil;

    /// <summary>
    /// 지금 로컬 플레이어의 달리기가 막혀 있는지 알려줍니다.
    /// </summary>
    public static bool IsBlocked => Time.time < blockedUntil;

    /// <summary>
    /// 지금부터 seconds초 동안 달리기를 막습니다. 이미 더 길게 막혀 있으면 그대로 둡니다.
    /// </summary>
    public static void BlockFor(float seconds)
    {
        if (seconds <= 0f)
        {
            return;
        }

        blockedUntil = Mathf.Max(blockedUntil, Time.time + seconds);
    }

    // 도메인 리로드 없이 플레이를 다시 시작해도 이전 플레이의 제한 시각이 남지 않게 합니다.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        blockedUntil = 0f;
    }
}

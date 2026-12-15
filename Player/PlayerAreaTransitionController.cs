using Fusion;
using UnityEngine;

/// <summary>
/// State Authority에서 플레이어별 영역 전환 쿨다운을 관리합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(
    typeof(NetworkObject),
    typeof(NetworkCharacterController),
    typeof(PlayerAreaState))]
public sealed class PlayerAreaTransitionController : NetworkBehaviour
{
    [Networked] private TickTimer TeleportCooldownTimer { get; set; }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            TeleportCooldownTimer = TickTimer.None;
        }
    }

    internal bool IsTeleportCooldownReady()
    {
        return HasStateAuthority &&
            Runner != null &&
            TeleportCooldownTimer.ExpiredOrNotRunning(Runner);
    }

    internal bool TryBeginTeleportCooldown(float cooldown)
    {
        if (!IsTeleportCooldownReady())
        {
            return false;
        }

        float duration = Mathf.Max(0f, cooldown);
        TeleportCooldownTimer = duration > 0f
            ? TickTimer.CreateFromSeconds(Runner, duration)
            : TickTimer.None;
        return true;
    }

}

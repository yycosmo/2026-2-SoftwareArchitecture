using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어 아바타를 입력 권한(PlayerRef) 기준으로 PlayerRegistry에 등록합니다.
/// [재접속] 입력 권한은 연결이 끊기면 비워지고(None), 같은 플레이어가 돌아오면 새 PlayerRef로 바뀝니다.
/// 매 프레임 입력 권한을 확인해 바뀌면 등록을 옮깁니다. 끊긴 아바타는 등록하지 않아 출발 조건·관전 대상 등에서 빠집니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerRegistryEntry : NetworkBehaviour
{
    private IPlayerRegistry registry;
    private PlayerRef registeredPlayer = PlayerRef.None;

    public override void Spawned()
    {
        SessionRunnerContext context = Runner.GetComponent<SessionRunnerContext>();
        registry = context != null ? context.Players : null;
        registeredPlayer = PlayerRef.None;
        if (registry == null)
        {
            Debug.LogError(
                $"{nameof(PlayerRegistryEntry)}: 플레이어 Registry를 찾지 못했습니다.",
                this);
            return;
        }

        SyncRegistration();
    }

    public override void Render()
    {
        // 입력 권한은 호스트가 바꾸고 모든 피어에 복제되므로, 매 프레임 비교해 등록을 맞춥니다.
        SyncRegistration();
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        if (registeredPlayer != PlayerRef.None)
        {
            registry?.Unregister(registeredPlayer, Object);
        }

        registeredPlayer = PlayerRef.None;
        registry = null;
    }

    private void SyncRegistration()
    {
        if (registry == null)
        {
            return;
        }

        PlayerRef currentPlayer = Object.InputAuthority;

        // 같은 PlayerRef로 실제 등록돼 있으면 할 일이 없습니다. Registry가 밖에서 비워진 경우
        // (씬 로드 시작 때 SessionCoordinator가 비움 — 호스트 승계로 씬을 넘겨받아 아바타가 그대로 남는 경우 포함)에는 다시 등록합니다.
        if (currentPlayer == registeredPlayer &&
            (currentPlayer == PlayerRef.None ||
             (registry.TryGet(Object, out PlayerRef registeredAs) && registeredAs == currentPlayer)))
        {
            return;
        }

        if (registeredPlayer != PlayerRef.None)
        {
            registry.Unregister(registeredPlayer, Object);
        }

        registeredPlayer = currentPlayer;
        if (registeredPlayer != PlayerRef.None &&
            !registry.Register(registeredPlayer, Object))
        {
            Debug.LogError(
                $"{nameof(PlayerRegistryEntry)}: 플레이어 Registry 등록에 실패했습니다.",
                this);
        }
    }
}

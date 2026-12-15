using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 로비에서 사망한 플레이어를 State Authority에서 되살립니다.
/// 로비에서는 죽어도 소지품을 잃지 않도록 각 플레이어의 PlayerInventory에 사망 시 드롭 안 함 정책을 걸고,
/// 데스캠 시간(OrbitCameraSettings.DeathCameraDuration)이 지나면 빈 스폰 지점으로 옮겨
/// 체력과 이동 가능 상태를 되돌립니다.
/// 각 기기의 데스캠 표시와 1인칭 복귀는 LobbyDeathCameraController가 복제된 사망 상태를 보고 처리하므로
/// 여기서는 네트워크 상태만 바꿉니다. 차량 출발에 늦어 죽은(MissedDeparture) 플레이어는 곧 씬이 전환되므로 되살리지 않습니다.
/// LobbyManager가 세션 Runner와 플레이어 Registry를 연결하면 Runner에 등록되어, 판정과 순간이동을 시뮬레이션 틱(FixedUpdateNetwork)에서 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyRespawnCoordinator : SimulationBehaviour
{
    [Tooltip("[로비 부활] LobbyRespawnCoordinator가 부활 위치를 가져올 플레이어 생성 매니저입니다. 처음 생성될 때와 같은 규칙으로 고른 빈 스폰 지점에 되살립니다.")]
    [SerializeField] private SessionPlayerSpawnManager spawnManager;

    [Tooltip("[로비 부활] LobbyRespawnCoordinator가 사망 후 부활까지 기다릴 데스캠 시간을 읽는 궤도 카메라 설정입니다. LocalPlayerManager의 PlayerCamera와 같은 에셋을 연결해야 각 기기의 데스캠이 끝나는 순간 부활합니다.")]
    [SerializeField] private OrbitCameraSettings orbitCameraSettings;

    // 사망한 플레이어별 부활 타이머입니다. 되살아나거나 플레이어 오브젝트가 사라지면 지웁니다.
    private readonly Dictionary<NetworkObject, TickTimer> pendingRespawns = new();
    private readonly List<NetworkObject> staleEntries = new();

    private NetworkRunner runner;
    private IPlayerRegistry playerRegistry;

    public bool HasRequiredReferences =>
        spawnManager != null && orbitCameraSettings != null;

    /// <summary>
    /// 세션 Runner와 플레이어 Registry를 연결해 부활 처리를 시작합니다. 실제 판정은 State Authority에서만 합니다.
    /// NetworkObject에 붙지 않은 SimulationBehaviour라 Runner에 직접 등록해야 FixedUpdateNetwork가 불립니다.
    /// </summary>
    public void Bind(NetworkRunner activeRunner, IPlayerRegistry registry)
    {
        Unbind();
        runner = activeRunner;
        playerRegistry = registry;
        runner?.AddGlobal(this);
    }

    public void Unbind()
    {
        if (runner != null)
        {
            runner.RemoveGlobal(this);
        }

        pendingRespawns.Clear();
        runner = null;
        playerRegistry = null;
    }

    private void OnDisable()
    {
        Unbind();
    }

    public override void FixedUpdateNetwork()
    {
        // 부활 판정과 상태 변경은 State Authority(호스트)만 틱에 맞춰 하고,
        // 결과는 NetworkLifeState·NetworkHealth·위치 복제로 모든 기기에 전달됩니다.
        if (!IsStateAuthority())
        {
            return;
        }

        foreach (RegisteredPlayer player in playerRegistry.Players)
        {
            UpdatePlayer(player);
        }

        RemoveStalePendingRespawns();
    }

    private bool IsStateAuthority()
    {
        return runner != null &&
               runner.IsRunning &&
               playerRegistry != null &&
               (runner.IsServer || runner.IsSharedModeMasterClient);
    }

    private void UpdatePlayer(in RegisteredPlayer player)
    {
        NetworkObject playerObject = player.PlayerObject;
        if (playerObject == null ||
            !playerObject.IsValid ||
            !playerObject.HasStateAuthority ||
            !playerObject.TryGetComponent(out PlayerStatus status) ||
            !status.IsNetworkSpawned)
        {
            return;
        }

        // 로비에서는 죽어도 소지품을 잃지 않도록 사망 시 드롭을 끕니다.
        // 매 틱 확인하므로 나중에 참가해 새로 생성된 플레이어도 같은 정책을 받습니다.
        if (playerObject.TryGetComponent(out PlayerInventory inventory) &&
            inventory.DropsItemsOnDeath)
        {
            inventory.SetDropItemsOnDeath(false);
        }

        // 살아 있거나, 차량 출발에 늦어 죽은(곧 인게임으로 전환되는) 플레이어는 부활 대기에서 뺍니다.
        if (!status.IsDead || status.MissedDeparture)
        {
            pendingRespawns.Remove(playerObject);
            return;
        }

        if (!pendingRespawns.TryGetValue(playerObject, out TickTimer respawnTimer))
        {
            // 각 기기의 데스캠과 같은 시간을 기다려, 데스캠이 끝나는 순간에 맞춰 되살립니다.
            pendingRespawns[playerObject] = TickTimer.CreateFromSeconds(
                runner,
                orbitCameraSettings.DeathCameraDuration);
            return;
        }

        if (!respawnTimer.Expired(runner))
        {
            return;
        }

        pendingRespawns.Remove(playerObject);
        if (!TryRespawn(player, playerObject, status))
        {
            Debug.LogWarning(
                $"{nameof(LobbyRespawnCoordinator)}: 플레이어 {player.Player}를 되살리지 못했습니다.",
                this);
        }
    }

    /// <summary>
    /// 플레이어를 생존 상태로 되돌리고 스폰 지점으로 옮깁니다.
    /// </summary>
    private bool TryRespawn(
        in RegisteredPlayer player,
        NetworkObject playerObject,
        PlayerStatus status)
    {
        if (!playerObject.TryGetComponent(out NetworkLifeState lifeState) ||
            !playerObject.TryGetComponent(out NetworkHealth health) ||
            !playerObject.TryGetComponent(
                out NetworkCharacterController characterController))
        {
            return false;
        }

        // 1) 생존 상태로 되돌리고 체력을 가득 채웁니다(ReviveableHealth와 같은 순서).
        //    RagdollController는 복제된 IsDead를 보고 래그돌을 끄고 캐릭터 모델을 다시 켭니다.
        if (!lifeState.TryRevive())
        {
            return false;
        }

        health.TryRestoreFullHealth();

        // 2) 쓰러진 자리가 아니라 처음 생성될 때와 같은 규칙으로 고른 빈 스폰 지점으로 옮기고(자기 콜라이더는 검사에서 뺌),
        //    클라이언트가 누적한 시선이 다음 틱에 방향을 되돌리지 않도록 시선을 스폰 방향에 맞춥니다.
        Transform spawnPoint = spawnManager.ChooseSpawnPoint(playerObject.transform);
        characterController.Teleport(spawnPoint.position, spawnPoint.rotation);
        if (playerObject.TryGetComponent(out PlayerLook look))
        {
            look.SnapYaw(spawnPoint.eulerAngles.y);
        }

        // 3) 사망 시 PlayerStatus가 내린 이동 가능 상태를 되돌리고 스태미나를 채웁니다.
        status.CanMove = true;
        status.Stamina = status.MaxStamina;

        Debug.Log(
            $"[Lobby] 플레이어 {player.Player}가 스폰 지점에서 부활했습니다.",
            this);
        return true;
    }

    private void RemoveStalePendingRespawns()
    {
        // 세션을 떠나 사라진 플레이어의 타이머가 남지 않게 정리합니다.
        staleEntries.Clear();
        foreach (NetworkObject playerObject in pendingRespawns.Keys)
        {
            if (playerObject == null || !playerObject.IsValid)
            {
                staleEntries.Add(playerObject);
            }
        }

        foreach (NetworkObject playerObject in staleEntries)
        {
            pendingRespawns.Remove(playerObject);
        }
    }
}

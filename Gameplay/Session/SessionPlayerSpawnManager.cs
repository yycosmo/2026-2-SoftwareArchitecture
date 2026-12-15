using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

[MovedFrom(true, sourceClassName: "InGamePlayerSpawnManager")]
public sealed class SessionPlayerSpawnManager : MonoBehaviour
{
    [Header("Fusion Spawn")]
    [Tooltip("씬 세션이 시작될 때 자동으로 플레이어를 생성합니다.")]
    [SerializeField] private bool spawnOnStart = true;
    [Tooltip("Fusion으로 생성할 네트워크 플레이어 프리팹입니다.")]
    [SerializeField] private NetworkObject networkPlayerPrefab;

    [Header("Spawn Points")]
    [Tooltip("후보 스폰 지점입니다. 플레이어 캡슐이 다른 플레이어나 지형에 막히지 않는 지점 중 무작위로 고르고, 모두 막혀 있으면 아무 지점이나 고릅니다.")]
    [SerializeField] private Transform[] spawnPoints;

    private readonly Dictionary<PlayerRef, NetworkObject> spawnedNetworkPlayers = new Dictionary<PlayerRef, NetworkObject>();
    private readonly List<Transform> candidateSpawnPoints = new List<Transform>();
    private readonly Collider[] spawnOverlapBuffer = new Collider[8];

    private NetworkRunner networkRunner;
    private RunnerCallbackHub callbackHub;
    private ISceneTransitionStateService transitionStateService;
    // [재접속] 같은 플레이어 키의 아바타가 남아 있으면 새로 만들지 않고 돌려줍니다. Runner 오브젝트에 붙어 있습니다.
    private PlayerRebindService rebindService;
    private bool hasReportedFatalSpawnFailure;

    public event Action<NetworkRunner, PlayerRef, string> FatalSpawnFailed;

    public void BindSession(
        NetworkRunner runner,
        RunnerCallbackHub callbacks,
        ISceneTransitionStateService activeTransitionStateService)
    {
        UnbindSession();
        networkRunner = runner;
        callbackHub = callbacks;
        transitionStateService = activeTransitionStateService;
        rebindService = runner != null ? runner.GetComponent<PlayerRebindService>() : null;
        hasReportedFatalSpawnFailure = false;
        if (networkRunner == null || callbackHub == null)
        {
            return;
        }

        callbackHub.PlayerJoined += HandlePlayerJoined;
        callbackHub.PlayerLeft += HandlePlayerLeft;
        callbackHub.Shutdown += HandleShutdown;
        callbackHub.SceneLoadCompleted += HandleSceneLoadCompleted;
        callbackHub.SceneLoadStarted += HandleSceneLoadStarted;
        if (rebindService != null)
        {
            rebindService.ResumeCompleted += HandleResumeCompleted;
        }

        if (spawnOnStart)
        {
            TrySpawnActiveNetworkPlayers(networkRunner, true);
        }
    }

    public void UnbindSession()
    {
        if (callbackHub != null)
        {
            callbackHub.PlayerJoined -= HandlePlayerJoined;
            callbackHub.PlayerLeft -= HandlePlayerLeft;
            callbackHub.Shutdown -= HandleShutdown;
            callbackHub.SceneLoadCompleted -= HandleSceneLoadCompleted;
            callbackHub.SceneLoadStarted -= HandleSceneLoadStarted;
        }

        if (rebindService != null)
        {
            rebindService.ResumeCompleted -= HandleResumeCompleted;
        }

        callbackHub = null;
        networkRunner = null;
        transitionStateService = null;
        rebindService = null;
        hasReportedFatalSpawnFailure = false;
    }

    private void OnDisable() => UnbindSession();

    private void OnDrawGizmosSelected()
    {
        if (spawnPoints == null)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        foreach (Transform point in spawnPoints)
        {
            if (point != null)
            {
                Gizmos.DrawWireSphere(point.position, 0.35f);
            }
        }
    }

    public NetworkObject SpawnNetworkPlayer(NetworkRunner runner, PlayerRef player)
    {
        if (runner == null || runner != networkRunner || !runner.IsRunning)
        {
            ReportFatalSpawnFailure(
                runner,
                player,
                "현재 씬에 바인딩된 실행 중 Runner가 없습니다.");
            return null;
        }

        if (networkPlayerPrefab == null)
        {
            ReportFatalSpawnFailure(
                runner,
                player,
                "네트워크 플레이어 프리팹이 연결되지 않았습니다.");
            return null;
        }

        if (spawnedNetworkPlayers.TryGetValue(
                player,
                out NetworkObject existingPlayer))
        {
            if (IsUsablePlayerObject(existingPlayer))
            {
                try
                {
                    if (runner.GetPlayerObject(player) != existingPlayer)
                    {
                        runner.SetPlayerObject(player, existingPlayer);
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, this);
                    ReportFatalSpawnFailure(
                        runner,
                        player,
                        "기존 플레이어의 SetPlayerObject 복구 중 예외가 발생했습니다.");
                    return null;
                }

                return existingPlayer;
            }

            spawnedNetworkPlayers.Remove(player);
        }

        // [재접속] 연결이 끊겼던 플레이어가 유예 안에 돌아왔다면, 남겨 둔 아바타를 소지품과 함께 그대로 돌려줍니다.
        if (rebindService != null &&
            rebindService.TryRebind(player, out NetworkObject reboundPlayer))
        {
            ForgetAvatarOwnedByOtherPlayer(reboundPlayer);
            spawnedNetworkPlayers[player] = reboundPlayer;
            return reboundPlayer;
        }

        Transform spawnPoint = ChooseSpawnPoint(null);

        // [재접속] 아바타에 주인의 플레이어 키를 기록해, 연결이 끊겼다 돌아왔을 때 이 아바타를 찾을 수 있게 합니다.
        PlayerKey playerKey = default;
        rebindService?.TryGetPlayerKey(player, out playerKey);

        NetworkObject spawnedPlayer = null;
        try
        {
            spawnedPlayer = runner.Spawn(
                networkPlayerPrefab,
                spawnPoint.position,
                spawnPoint.rotation,
                player,
                (spawnRunner, spawnedObject) =>
                {
                    if (spawnedObject.TryGetComponent(
                            out PlayerConnectionPresence presence))
                    {
                        presence.AssignKey(playerKey);
                    }

                    // 로비에서 고른 외형이 스냅샷에 있으면 이어받고, 없으면(로비 첫 입장) 새로 고릅니다.
                    if (spawnedObject.TryGetComponent(
                            out PlayerAppearance appearance))
                    {
                        int appearanceIndex;
                        if (transitionStateService == null ||
                            !transitionStateService.TryPeekAppearance(
                                player,
                                out appearanceIndex))
                        {
                            appearanceIndex = appearance.PickRandomIndex();
                        }

                        appearance.TryAssign(appearanceIndex);
                    }
                });
            if (!IsUsablePlayerObject(spawnedPlayer))
            {
                ReportFatalSpawnFailure(
                    runner,
                    player,
                    "Runner.Spawn이 유효한 플레이어 오브젝트를 반환하지 않았습니다.");
                return null;
            }

            runner.SetPlayerObject(player, spawnedPlayer);
            spawnedNetworkPlayers.Add(player, spawnedPlayer);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            RollbackSpawn(runner, player, spawnedPlayer);
            spawnedNetworkPlayers.Remove(player);
            ReportFatalSpawnFailure(
                runner,
                player,
                "플레이어 Spawn 또는 SetPlayerObject 처리 중 예외가 발생했습니다.");
            return null;
        }

        if (spawnedPlayer.TryGetComponent(out PlayerInventory inventory))
        {
            try
            {
                bool hadSnapshot =
                    transitionStateService != null &&
                    transitionStateService.TryRestorePlayer(player);
                if (!hadSnapshot)
                {
                    if (!inventory.InitializeDefaultLoadout())
                    {
                        Debug.LogError(
                            $"{nameof(SessionPlayerSpawnManager)}: 플레이어 {player} 기본 로드아웃을 초기화하지 못했습니다.",
                            this);
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    $"{nameof(SessionPlayerSpawnManager)}: 플레이어 {player} 로드아웃 복원에 실패해 기본 로드아웃을 적용합니다.\n{exception}",
                    this);
                try
                {
                    if (!inventory.InitializeDefaultLoadout())
                    {
                        Debug.LogError(
                            $"{nameof(SessionPlayerSpawnManager)}: 플레이어 {player} 기본 로드아웃을 초기화하지 못했습니다.",
                            this);
                    }
                }
                catch (Exception fallbackException)
                {
                    Debug.LogError(
                        $"{nameof(SessionPlayerSpawnManager)}: 플레이어 {player} 기본 로드아웃 적용에도 실패했습니다.\n{fallbackException}",
                        this);
                }
            }
        }

        return spawnedPlayer;
    }

    /// <summary>
    /// 후보 스폰 지점 중 플레이어 캡슐이 다른 플레이어나 지형에 막히지 않는 지점을 무작위로 고르고,
    /// 모두 막혀 있으면 아무 지점이나 고릅니다. 첫 스폰과 로비 부활이 같은 규칙을 씁니다.
    /// 부활처럼 이미 씬에 있는 플레이어를 옮길 때는 ignoredPlayer로 그 플레이어 자신의 콜라이더를 검사에서 뺍니다.
    /// </summary>
    public Transform ChooseSpawnPoint(Transform ignoredPlayer)
    {
        candidateSpawnPoints.Clear();
        if (spawnPoints != null)
        {
            // autoSyncTransforms가 꺼져 있으므로, 같은 루프에서 방금 생성한 플레이어 위치를 물리에 먼저 반영합니다.
            Physics.SyncTransforms();
            CharacterController shape = networkPlayerPrefab.GetComponent<CharacterController>();
            // 레이어 충돌 행렬에서 플레이어 레이어와 충돌하는(이동을 막는) 레이어만 검사합니다.
            int blockingLayers = 0;
            for (int layer = 0; layer < 32; layer++)
            {
                if (!Physics.GetIgnoreLayerCollision(shape.gameObject.layer, layer))
                {
                    blockingLayers |= 1 << layer;
                }
            }

            foreach (Transform point in spawnPoints)
            {
                if (point != null && IsSpawnPointClear(point, shape, blockingLayers, ignoredPlayer))
                {
                    candidateSpawnPoints.Add(point);
                }
            }

            if (candidateSpawnPoints.Count == 0)
            {
                foreach (Transform point in spawnPoints)
                {
                    if (point != null)
                    {
                        candidateSpawnPoints.Add(point);
                    }
                }
            }
        }

        return candidateSpawnPoints.Count > 0
            ? candidateSpawnPoints[UnityEngine.Random.Range(0, candidateSpawnPoints.Count)]
            : transform;
    }

    private bool IsSpawnPointClear(
        Transform point,
        CharacterController shape,
        int blockingLayers,
        Transform ignoredPlayer)
    {
        // 프리팹의 몸 캡슐을 지점에 놓아 보고, 이동을 막는 콜라이더와 겹치는지 봅니다.
        Vector3 center = point.position + point.rotation * shape.center;
        Vector3 halfSegment = point.up * Mathf.Max(0f, shape.height * 0.5f - shape.radius);
        int overlapCount = Physics.OverlapCapsuleNonAlloc(
            center + halfSegment,
            center - halfSegment,
            shape.radius,
            spawnOverlapBuffer,
            blockingLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < overlapCount; index++)
        {
            if (ignoredPlayer == null ||
                !spawnOverlapBuffer[index].transform.IsChildOf(ignoredPlayer))
            {
                return false;
            }
        }

        return true;
    }

    private void TrySpawnActiveNetworkPlayers(NetworkRunner runner, bool requireSceneReady)
    {
        if (runner != networkRunner || !CanSpawnNetworkPlayers(runner))
        {
            return;
        }

        if (requireSceneReady && runner.IsSceneManagerBusy)
        {
            return;
        }

        // 씬 로드가 끝나 동기 Spawn이 가능한 시점에, 탑승자 좌석 복원보다 먼저 짐칸 아이템을 내려놓습니다.
        transitionStateService?.RestoreVehicleCargo();
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            if (SpawnNetworkPlayer(runner, player) == null)
            {
                break;
            }
        }
    }

    private bool CanSpawnNetworkPlayers(NetworkRunner runner)
    {
        // [호스트 승계] 승계한 Runner에서 스냅샷의 아바타를 되살리기 전이면, 지금 만들면 같은 플레이어 아바타가 둘이 됩니다.
        // 복원이 끝나면 HandleResumeCompleted가 다시 확인합니다.
        if (rebindService != null && rebindService.IsAwaitingAvatarResume)
        {
            return false;
        }

        return runner != null && runner.IsRunning && (runner.IsServer || runner.IsSharedModeMasterClient);
    }

    /// <summary>
    /// [호스트 승계] 아바타 복원이 끝나면 접속 중인 플레이어마다 아바타를 되찾게 하거나(재연결), 없으면 새로 만듭니다.
    /// </summary>
    private void HandleResumeCompleted()
    {
        if (spawnOnStart && networkRunner != null)
        {
            TrySpawnActiveNetworkPlayers(networkRunner, true);
        }
    }

    private void HandlePlayerJoined(NetworkRunner runner, PlayerRef player)
    {
        // 씬을 불러오는 중에는 Spawn할 수 없으므로, 로드가 끝나면 HandleSceneLoadCompleted가 접속자 전원을 생성합니다.
        if (runner != networkRunner ||
            !CanSpawnNetworkPlayers(runner) ||
            runner.IsSceneManagerBusy)
        {
            return;
        }

        SpawnNetworkPlayer(runner, player);
    }

    private void HandlePlayerLeft(NetworkRunner runner, PlayerRef player)
    {
        if (runner != networkRunner)
        {
            return;
        }

        if (spawnedNetworkPlayers.TryGetValue(player, out NetworkObject playerObject))
        {
            if (runner.IsServer && playerObject != null)
            {
                // [재접속 유예] 아바타를 바로 지우지 않고 유예 시간 동안 그 자리에 둡니다.
                // 유예를 쓸 수 없는 아바타(PlayerConnectionPresence가 없는 프리팹 등)는 예전처럼
                // 들고 있던 아이템을 바닥에 내려놓은 뒤 지웁니다.
                if (rebindService == null ||
                    !rebindService.TryHoldForReconnect(player, playerObject))
                {
                    PlayerDepartureCleanup.DropCarriedItemsAndDespawn(runner, playerObject);
                }
            }
        }

        spawnedNetworkPlayers.Remove(player);
    }

    /// <summary>
    /// 아바타가 새 PlayerRef로 넘어갔으므로, 같은 아바타를 가리키던 이전 PlayerRef 항목을 지웁니다.
    /// 이전 연결의 PlayerLeft가 나중에 와도 이 아바타를 건드리지 않게 하기 위함입니다.
    /// </summary>
    private void ForgetAvatarOwnedByOtherPlayer(NetworkObject avatar)
    {
        PlayerRef staleOwner = PlayerRef.None;
        foreach (KeyValuePair<PlayerRef, NetworkObject> entry in spawnedNetworkPlayers)
        {
            if (entry.Value == avatar)
            {
                staleOwner = entry.Key;
                break;
            }
        }

        if (staleOwner != PlayerRef.None)
        {
            spawnedNetworkPlayers.Remove(staleOwner);
        }
    }

    private void HandleShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
    {
        if (runner == networkRunner)
        {
            spawnedNetworkPlayers.Clear();
        }
    }

    private void HandleSceneLoadCompleted(NetworkRunner runner)
    {
        if (runner != networkRunner || !spawnOnStart)
        {
            return;
        }

        TrySpawnActiveNetworkPlayers(runner, false);
    }
    private void HandleSceneLoadStarted(NetworkRunner runner)
    {
        if (runner != networkRunner)
        {
            return;
        }

        spawnedNetworkPlayers.Clear();
    }

    private static bool IsUsablePlayerObject(NetworkObject playerObject)
    {
        return playerObject != null &&
               playerObject.IsValid &&
               playerObject.IsInSimulation;
    }

    private void RollbackSpawn(
        NetworkRunner runner,
        PlayerRef player,
        NetworkObject spawnedPlayer)
    {
        if (runner == null ||
            spawnedPlayer == null ||
            !spawnedPlayer.IsInSimulation)
        {
            return;
        }

        try
        {
            if (runner.GetPlayerObject(player) == spawnedPlayer)
            {
                runner.SetPlayerObject(player, null);
            }
            runner.Despawn(spawnedPlayer);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void ReportFatalSpawnFailure(
        NetworkRunner runner,
        PlayerRef player,
        string reason)
    {
        if (hasReportedFatalSpawnFailure)
        {
            return;
        }

        hasReportedFatalSpawnFailure = true;
        Debug.LogError(
            $"{nameof(SessionPlayerSpawnManager)}: 플레이어 {player} 생성 실패. {reason}",
            this);
        FatalSpawnFailed?.Invoke(runner, player, reason);
    }
}

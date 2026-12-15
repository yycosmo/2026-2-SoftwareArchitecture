using System.Collections;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;

/// <summary>
/// 로비 자동차 출발 조건과 세션 잠금, 네트워크 씬 전환을 조율합니다.
/// 출발 조건(전원 탑승, 목적지 선택)은 모든 피어에서 같은 함수로 판단해, 운전석 플레이어 화면에 실패 이유를 띄우는 데도 씁니다.
/// 출발이 확정되면 출발 연출 시간만큼 기다린 뒤 Host는 씬을 바꾸고, 나머지 피어는 같은 시점에 화면을 먼저 덮습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyDepartureCoordinator : MonoBehaviour, IVehicleDepartureRule
{
    private const string NotAllBoardedReason = "Everyone must board";
    private const string NoDestinationReason = "Choose a destination first";

    [Tooltip("출발이 확정된 뒤 화면이 어두워지기 시작할 때까지 출발 연출을 보여 주는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float departureDelaySeconds = 2f;

    private ISessionRuntime runtime;
    private LobbySessionState state;
    private ISessionCoordinator sessionService;
    private ISceneFlowService sceneFlowService;
    private VehicleBoardingState vehicle;
    private IPlayerRegistry players;
    private Coroutine departureRoutine;
    private Coroutine clientFadeRoutine;

    public void BindVehicle(
        VehicleBoardingState activeVehicle,
        IPlayerRegistry playerRegistry)
    {
        players = playerRegistry;
        if (vehicle == activeVehicle)
        {
            return;
        }

        UnbindVehicle();
        vehicle = activeVehicle;
        if (vehicle != null)
        {
            vehicle.DepartureRequested += HandleDepartureRequested;
            vehicle.DepartureConfirmationChanged += HandleDepartureConfirmationChanged;
            vehicle.BindDepartureRule(this);
        }
    }

    public bool TryGetBlockReason(out string reason)
    {
        if (!AreAllPlayersBoarded())
        {
            reason = NotAllBoardedReason;
            return true;
        }

        if (state == null || state.SelectedMap != LobbyMapId.Mansion)
        {
            reason = NoDestinationReason;
            return true;
        }

        reason = null;
        return false;
    }

    // 로비에서는 전원이 타야만 출발하므로 남겨질 사람이 없습니다.
    public int CountLeftBehind() => 0;

    private bool AreAllPlayersBoarded()
    {
        if (vehicle == null || players == null)
        {
            return false;
        }

        int playerCount = 0;
        foreach (RegisteredPlayer player in players.Players)
        {
            playerCount++;
            if (player.PlayerObject == null ||
                !vehicle.IsPlayerBoarded(player.PlayerObject))
            {
                return false;
            }
        }

        return playerCount >= SessionRules.MinimumPlayerCount;
    }

    public void BindServices(
        ISessionCoordinator activeSessionService,
        ISceneFlowService activeSceneFlowService,
        ISessionRuntime activeRuntime)
    {
        sessionService = activeSessionService;
        sceneFlowService = activeSceneFlowService;
        runtime = activeRuntime;
        NetworkRunner runner = runtime?.Runner;

        if (runner != null &&
            runner.IsServer &&
            sessionService != null &&
            sessionService.CurrentRuntime == runtime &&
            !sessionService.TrySetMatchInProgress(false))
        {
            Debug.LogWarning(
                "[Lobby] 방 참가 상태를 다시 열지 못했습니다.",
                this);
        }

        // [호스트 승계] 출발을 확정한 뒤 씬을 넘기기 전에 이전 Host가 떠났다면 확정 상태만 남아 차량이 모든 상호작용을 막습니다.
        // 새 Host에서는 그 출발이 진행되고 있지 않으므로 확정을 되돌려 다시 출발할 수 있게 합니다.
        if (runner != null &&
            runner.IsServer &&
            runner.IsResume &&
            vehicle != null &&
            vehicle.DepartureConfirmed &&
            vehicle.TryRollbackDeparture())
        {
            Debug.Log("[Lobby] 호스트 승계로 끊긴 출발 확정을 되돌렸습니다. 다시 출발할 수 있습니다.", this);
        }
    }

    public void BindState(LobbySessionState activeState)
    {
        state = activeState;
    }

    public void Unbind()
    {
        UnbindVehicle();
        UnbindSession();
    }

    public void UnbindSession()
    {
        state = null;
        runtime = null;
        sessionService = null;
        sceneFlowService = null;
    }

    private void UnbindVehicle()
    {
        if (departureRoutine != null)
        {
            StopCoroutine(departureRoutine);
            departureRoutine = null;
        }

        StopClientFade();
        if (vehicle != null)
        {
            vehicle.DepartureRequested -= HandleDepartureRequested;
            vehicle.DepartureConfirmationChanged -= HandleDepartureConfirmationChanged;
            vehicle.BindDepartureRule(null);
        }

        vehicle = null;
    }

    private void HandleDepartureConfirmationChanged(bool isConfirmed)
    {
        StopClientFade();
        NetworkRunner runner = runtime?.Runner;
        if (!isConfirmed || runner == null || runner.IsSceneAuthority)
        {
            return;
        }

        clientFadeRoutine = StartCoroutine(FadeOutBeforeHostLoad());
    }

    // Host는 확정 후 같은 시간을 기다렸다가 씬을 바꾸므로, 그 로드가 도착해 플레이어가 지워지기 전에 화면을 덮습니다.
    private IEnumerator FadeOutBeforeHostLoad()
    {
        yield return new WaitForSecondsRealtime(departureDelaySeconds);
        clientFadeRoutine = null;
        sceneFlowService?.FadeOutForHostSceneLoad();
    }

    private void StopClientFade()
    {
        if (clientFadeRoutine != null)
        {
            StopCoroutine(clientFadeRoutine);
            clientFadeRoutine = null;
        }
    }

    private void HandleDepartureRequested(VehicleBoardingState source)
    {
        if (source != vehicle || departureRoutine != null)
        {
            return;
        }

        departureRoutine = StartCoroutine(StartDepartureAtEndOfFrame());
    }

    private IEnumerator StartDepartureAtEndOfFrame()
    {
        yield return new WaitForEndOfFrame();
        departureRoutine = null;
        _ = TryStartAsync(vehicle);
    }

    private async Task<bool> TryStartAsync(
        VehicleBoardingState departureSource)
    {
        NetworkRunner runner = runtime?.Runner;
        if (!HasReadySession())
        {
            Debug.LogWarning(
                "[Lobby] 출발 실패: 실행 중인 네트워크 세션을 찾지 못했습니다.",
                this);
            return false;
        }

        if (!runner.IsServer ||
            departureSource == null ||
            departureSource.Runner != runner ||
            !departureSource.StateBufferIsValid ||
            !departureSource.HasStateAuthority)
        {
            Debug.LogWarning(
                "[Lobby] 출발 실패: 자동차 출발 권한을 확인하지 못했습니다.",
                this);
            return false;
        }

        if (TryGetBlockReason(out string blockReason))
        {
            Debug.LogWarning(
                $"[Lobby] 출발 실패: 출발 조건이 맞지 않습니다({blockReason}).",
                this);
            return false;
        }

        if (sceneFlowService == null ||
            sceneFlowService.IsLoading ||
            runner.IsSceneManagerBusy ||
            !runner.IsSceneAuthority)
        {
            Debug.LogWarning(
                "[Lobby] 출발 실패: 네트워크 씬 전환을 시작할 수 없습니다.",
                this);
            return false;
        }

        bool didLockSession =
            sessionService.TrySetMatchInProgress(true);
        if (!didLockSession)
        {
            Debug.LogWarning(
                "[Lobby] 출발 실패: 방 참가 상태를 닫지 못했습니다.",
                this);
            return false;
        }

        if (!departureSource.TryConfirmDeparture())
        {
            sessionService.TrySetMatchInProgress(false);
            return false;
        }

        // 출발 연출을 보여 준 뒤 씬을 바꿉니다. 기다리는 동안 세션이 끝나면 아래 실패 경로로 정리합니다.
        float loadAt = Time.realtimeSinceStartup + departureDelaySeconds;
        while (this != null && Time.realtimeSinceStartup < loadAt)
        {
            await Task.Yield();
        }

        bool didStartLoad = this != null &&
                            HasReadySession() &&
                            await sceneFlowService.LoadNetworkInGameAsync();
        if (didStartLoad)
        {
            Debug.Log(
                "[Lobby] 출발 성공: InGame 씬 로드를 시작합니다.",
                this);
            return true;
        }

        if (sessionService != null &&
            sessionService.CurrentRuntime == runtime)
        {
            sessionService.TrySetMatchInProgress(false);
        }
        if (departureSource != null)
        {
            departureSource.TryRollbackDeparture();
        }

        Debug.LogWarning(
            "[Lobby] 출발 실패: InGame 네트워크 씬 로드를 완료하지 못했습니다.",
            this);
        if (sessionService != null &&
            sessionService.CurrentRuntime == runtime)
        {
            await sessionService.LeaveSessionAsync();
        }

        return false;
    }

    private bool HasReadySession()
    {
        NetworkRunner runner = runtime?.Runner;
        return runtime != null &&
               sessionService != null &&
               sessionService.CurrentRuntime == runtime &&
               sceneFlowService != null &&
               runner != null &&
               runtime.Phase == SessionRuntimePhase.Running &&
               runner.IsRunning &&
               state != null &&
               state.IsInitialized;
    }
}

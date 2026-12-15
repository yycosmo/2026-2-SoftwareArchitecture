using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 로컬 플레이어가 사망하면 먼저 쓰러진 내 래그돌을 3인칭으로 비춘 뒤, 살아있는 아군으로 카메라를 순환 전환합니다.
/// 데스캠은 정해진 시간이 지나야 끝나고, 살아있는 아군이 없으면 관전 화면 없이 내 래그돌을 계속 비춥니다.
/// 차량 출발에 늦어 죽은 경우(MissedDeparture)와 전원 사망은 곧 씬이 전환되므로, 아군 관전으로 넘어가지 않고 전환될 때까지 내 래그돌을 비춥니다.
/// 전원 사망은 싱글에서 내 사망과 같은 틱에 오므로, 어느 알림이 먼저 와도 데스캠이 빠지지 않습니다.
/// </summary>
public sealed class SpectatorController : IDisposable
{
    private readonly IPlayerStatusReadModel localStatus;
    private readonly ISpectatorTargetReadModel targets;
    private readonly ILocalCameraPort camera;
    private readonly ILocalInputEvents input;
    private readonly IInputModeService inputModes;
    private readonly IInGameMatchState matchState;
    private int currentTargetPlayerId = int.MinValue;
    private int spectatorModeToken;
    private bool isSpectating;
    private bool isDeathCameraTimerRunning;
    private float deathCameraRemainingSeconds;
    // [출발 사망·전원 사망 데스캠] 내 래그돌만 계속 비추는 중인지입니다. 켜져 있으면 아군 관전으로 넘어가지 않습니다.
    private bool isHoldingLocalRagdoll;

    /// <summary>
    /// 아군을 관전하는 동안 카메라가 비추는 아군 플레이어 루트입니다. 데스캠·래그돌 유지·관전 종료 중에는 null입니다.
    /// </summary>
    public Transform Target { get; private set; }
    public bool IsVisible => Target != null;
    /// <summary>
    /// 아군 관전이 켜지거나 꺼질 때, 그리고 관전 대상이 바뀔 때 알립니다.
    /// </summary>
    public event Action<bool> VisibilityChanged;

    public SpectatorController(
        LocalPlayerContext context,
        IInGameMatchState matchState)
    {
        localStatus = context.StatusReadModel;
        targets = context.SpectatorTargets;
        camera = context.Camera;
        input = context.InputEvents;
        inputModes = context.InputModes;
        this.matchState = matchState;

        if (localStatus != null)
        {
            localStatus.StatusSnapshotChanged += HandleLocalStatusChanged;
        }

        if (targets != null)
        {
            targets.TargetsChanged += HandleTargetsChanged;
        }

        if (input != null)
        {
            input.PreviousSpectatorRequested += HandlePreviousRequested;
            input.NextSpectatorRequested += HandleNextRequested;
        }

        if (this.matchState != null)
        {
            this.matchState.SnapshotChanged += HandleMatchChanged;
        }

        // 이미 죽은 채로 다시 연결된 경우에는 사망 순간이 지났으므로 데스캠 없이 바로 관전합니다.
        if (localStatus != null && ShouldSpectate(localStatus.StatusSnapshot))
        {
            EnterSpectateMode(false, localStatus.StatusSnapshot.MissedDeparture);
        }
    }

    public void Dispose()
    {
        if (localStatus != null)
        {
            localStatus.StatusSnapshotChanged -= HandleLocalStatusChanged;
        }

        if (targets != null)
        {
            targets.TargetsChanged -= HandleTargetsChanged;
        }

        if (input != null)
        {
            input.PreviousSpectatorRequested -= HandlePreviousRequested;
            input.NextSpectatorRequested -= HandleNextRequested;
        }

        if (matchState != null)
        {
            matchState.SnapshotChanged -= HandleMatchChanged;
        }

        ExitSpectateMode();
    }

    /// <summary>
    /// 데스캠 남은 시간을 줄이고, 다 지나면 살아있는 아군 관전으로 넘어갑니다.
    /// </summary>
    public void Tick(float deltaTime)
    {
        if (!isDeathCameraTimerRunning)
        {
            return;
        }

        deathCameraRemainingSeconds -= deltaTime;
        if (deathCameraRemainingSeconds > 0f)
        {
            return;
        }

        isDeathCameraTimerRunning = false;
        CycleTarget(1);
    }

    private void HandleLocalStatusChanged(PlayerStatusSnapshot snapshot)
    {
        if (ShouldSpectate(snapshot))
        {
            EnterSpectateMode(true, snapshot.MissedDeparture);
        }
    }

    // 차량 출발에 늦어 죽은 경우와 전원 사망도 일반 사망처럼 데스캠으로 들어가, 1인칭 자리에 카메라가 남지 않고 래그돌을 비춥니다.
    private static bool ShouldSpectate(PlayerStatusSnapshot snapshot)
    {
        return snapshot.IsDead;
    }

    private bool IsAllPlayersDead =>
        matchState?.Snapshot.Result == InGameMatchResult.AllPlayersDead;

    private void HandleTargetsChanged()
    {
        // 데스캠 중이거나 출발 사망으로 래그돌을 붙잡고 있으면, 아군 상태가 바뀌어도 내 래그돌을 계속 비춥니다.
        if (!isSpectating || isDeathCameraTimerRunning || isHoldingLocalRagdoll)
        {
            return;
        }

        IReadOnlyList<SpectatorTargetSnapshot> alive = GetAliveTeammates();
        bool currentTargetIsAlive = false;
        for (int i = 0; i < alive.Count; i++)
        {
            if (alive[i].PlayerId == currentTargetPlayerId)
            {
                currentTargetIsAlive = true;
                break;
            }
        }

        if (!currentTargetIsAlive)
        {
            CycleTarget(1);
        }
    }

    // 전원 사망이면 관전할 아군이 없으므로, 아군을 비추던 중이어도 내 래그돌로 돌아와 씬 전환까지 비춥니다.
    private void HandleMatchChanged(MatchSnapshot snapshot)
    {
        if (snapshot.Result == InGameMatchResult.AllPlayersDead && isSpectating)
        {
            HoldLocalRagdoll();
        }
    }

    private void HandlePreviousRequested() => RequestCycleTarget(-1);
    private void HandleNextRequested() => RequestCycleTarget(1);

    private void RequestCycleTarget(int direction)
    {
        if (isDeathCameraTimerRunning || isHoldingLocalRagdoll)
        {
            return;
        }

        CycleTarget(direction);
    }

    // missedDeparture거나 전원 사망이면 데스캠 시간과 관계없이 씬 전환까지 내 래그돌만 비추고, 아군 관전으로 넘어가지 않습니다.
    private void EnterSpectateMode(bool showDeathCamera, bool missedDeparture)
    {
        if (isSpectating)
        {
            return;
        }

        isSpectating = true;
        // 전원 사망 뒤에는 MatchResultUI가 GameOver 입력 모드로 넘겼으므로 관전 입력 모드를 얹지 않습니다.
        spectatorModeToken = inputModes != null && !IsAllPlayersDead
            ? inputModes.PushMode(LocalInputMode.Spectator)
            : 0;

        if (missedDeparture || IsAllPlayersDead)
        {
            HoldLocalRagdoll();
            return;
        }

        // 데스캠 시간은 카메라 설정이 소유하므로 사망 순간에 읽어, 조정한 값이 다음 사망부터 반영되게 합니다.
        float deathCameraDuration = camera != null
            ? camera.DeathCameraDuration
            : 0f;
        if (!showDeathCamera || deathCameraDuration <= 0f)
        {
            CycleTarget(1);
            return;
        }

        currentTargetPlayerId = int.MinValue;
        ShowLocalRagdoll();
        isDeathCameraTimerRunning = true;
        deathCameraRemainingSeconds = deathCameraDuration;
        Publish(null);
    }

    // 남은 아군이 차에 타 떠났거나 모두 죽어 곧 씬이 넘어가므로, 관전 대상을 돌리지 않고 쓰러진 내 래그돌을 데스캠으로 비춥니다.
    private void HoldLocalRagdoll()
    {
        isHoldingLocalRagdoll = true;
        isDeathCameraTimerRunning = false;
        currentTargetPlayerId = int.MinValue;
        ShowLocalRagdoll();
        Publish(null);
    }

    private void ExitSpectateMode()
    {
        if (isSpectating)
        {
            inputModes?.PopMode(spectatorModeToken);
        }

        isSpectating = false;
        isDeathCameraTimerRunning = false;
        isHoldingLocalRagdoll = false;
        spectatorModeToken = 0;
        currentTargetPlayerId = int.MinValue;
        Publish(null);
    }

    private void CycleTarget(int direction)
    {
        IReadOnlyList<SpectatorTargetSnapshot> alive = GetAliveTeammates();
        if (alive.Count == 0)
        {
            currentTargetPlayerId = int.MinValue;
            ShowLocalRagdoll();
            Publish(null);
            return;
        }

        int currentIndex = -1;
        for (int i = 0; i < alive.Count; i++)
        {
            if (alive[i].PlayerId == currentTargetPlayerId)
            {
                currentIndex = i;
                break;
            }
        }

        int nextIndex = currentIndex >= 0
            ? (currentIndex + direction + alive.Count) % alive.Count
            : 0;
        SetTarget(alive[nextIndex]);
    }

    private void SetTarget(SpectatorTargetSnapshot target)
    {
        currentTargetPlayerId = target.PlayerId;
        camera?.SetSpectatorTarget(target.CameraTarget);
        Publish(target.CameraTarget);
    }

    private void ShowLocalRagdoll()
    {
        Transform localBody = FindLocalCameraTarget();
        if (localBody != null)
        {
            camera?.SetDeathCameraTarget(localBody);
        }
        else
        {
            camera?.ClearTarget();
        }
    }

    private Transform FindLocalCameraTarget()
    {
        IReadOnlyList<SpectatorTargetSnapshot> snapshots = targets?.Targets;
        if (snapshots == null)
        {
            return null;
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            if (snapshots[i].IsLocalPlayer)
            {
                return snapshots[i].CameraTarget;
            }
        }

        return null;
    }

    private IReadOnlyList<SpectatorTargetSnapshot> GetAliveTeammates()
    {
        List<SpectatorTargetSnapshot> alive = new();
        IReadOnlyList<SpectatorTargetSnapshot> snapshots = targets?.Targets;
        if (snapshots == null)
        {
            return alive;
        }

        for (int i = 0; i < snapshots.Count; i++)
        {
            SpectatorTargetSnapshot target = snapshots[i];
            if (!target.IsLocalPlayer &&
                target.IsAlive &&
                target.CameraTarget != null)
            {
                alive.Add(target);
            }
        }

        alive.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
        return alive;
    }

    private void Publish(Transform target)
    {
        Target = target;
        VisibilityChanged?.Invoke(IsVisible);
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 로비에서 로컬 플레이어가 사망하면 쓰러진 내 래그돌을 데스캠으로 비추고, 되살아나면 1인칭 시점으로 되돌립니다.
/// 인게임의 SpectatorController와 달리 아군 관전으로 넘어가지 않으며, 데스캠을 끝내는 시간도 직접 재지 않습니다.
/// State Authority의 LobbyRespawnCoordinator가 같은 데스캠 시간 뒤에 플레이어를 되살리면 복제된 사망 상태가 바뀌므로,
/// 그 변화를 보고 시점을 되돌려 부활과 시점 복귀가 어긋나지 않게 합니다.
/// LobbyManager가 로컬 플레이어가 연결될 때 만들고 연결이 풀릴 때 Dispose합니다.
/// </summary>
public sealed class LobbyDeathCameraController : IDisposable
{
    private readonly IPlayerStatusReadModel localStatus;
    private readonly ISpectatorTargetReadModel targets;
    private readonly ILocalCameraPort camera;
    private readonly IInputModeService inputModes;
    private int deathCameraModeToken;
    private bool isShowingDeathCamera;

    public LobbyDeathCameraController(LocalPlayerContext context)
    {
        localStatus = context.StatusReadModel;
        targets = context.SpectatorTargets;
        camera = context.Camera;
        inputModes = context.InputModes;

        if (localStatus != null)
        {
            localStatus.StatusSnapshotChanged += HandleLocalStatusChanged;
            // 이미 죽은 채로 연결된 경우에도 되살아날 때까지 데스캠을 보여 줍니다.
            HandleLocalStatusChanged(localStatus.StatusSnapshot);
        }
    }

    public void Dispose()
    {
        if (localStatus != null)
        {
            localStatus.StatusSnapshotChanged -= HandleLocalStatusChanged;
        }

        // 카메라 대상은 LocalPlayerManager가 플레이어 연결을 풀 때 정리하므로 여기서는 입력 모드만 되돌립니다.
        ExitDeathCamera(false);
    }

    private void HandleLocalStatusChanged(PlayerStatusSnapshot snapshot)
    {
        // 차량 출발에 늦어 죽은 경우는 곧 씬이 전환되므로 지금처럼 데스캠 없이 둡니다.
        if (snapshot.IsDead && !snapshot.MissedDeparture)
        {
            EnterDeathCamera();
        }
        else
        {
            ExitDeathCamera(true);
        }
    }

    private void EnterDeathCamera()
    {
        if (isShowingDeathCamera)
        {
            return;
        }

        isShowingDeathCamera = true;
        // 죽어 있는 동안 시선 입력을 데스캠 궤도 회전으로 돌리고 게임플레이 입력을 막습니다.
        deathCameraModeToken = inputModes != null
            ? inputModes.PushMode(LocalInputMode.Spectator)
            : 0;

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

    private void ExitDeathCamera(bool restoreFirstPerson)
    {
        if (!isShowingDeathCamera)
        {
            return;
        }

        isShowingDeathCamera = false;
        inputModes?.PopMode(deathCameraModeToken);
        deathCameraModeToken = 0;
        if (!restoreFirstPerson)
        {
            return;
        }

        // 되살아난 몸의 눈 위치로 돌아갑니다. 스폰 지점으로 옮겨진 위치는 복제된 Transform이 이미 반영합니다.
        Transform localBody = FindLocalCameraTarget();
        if (localBody != null)
        {
            camera?.SetTarget(localBody);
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
}

using Fusion;
using UnityEngine;

/// <summary>
/// 로컬 플레이어가 차량에 타면 3인칭 궤도 시점으로, 내리면 1인칭으로 카메라를 되돌립니다.
/// 탑승 중에는 타고 있는 차량의 차체를 함께 넘겨 카메라가 차 안으로 들어가지 않게 합니다.
/// 카메라 이동은 PlayerCamera가, 사망 후 관전은 SpectatorController가 맡습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class VehicleCameraSwitcher : MonoBehaviour
{
    LocalPlayerManager localPlayerManager;
    ILocalCameraPort cameraPort;
    Transform localPlayer;
    IPlayerStatusReadModel statusReadModel;
    bool isBoardedView;
    // 탑승 중 카메라에 넘긴 차체입니다. 아직 찾지 못했으면 null입니다.
    Transform boardedVehicle;

    void Awake()
    {
        localPlayerManager = GetComponentInParent<LocalPlayerManager>();
    }

    void OnEnable()
    {
        if (localPlayerManager == null)
        {
            return;
        }

        localPlayerManager.ContextBound += HandleContextBound;
        localPlayerManager.ContextUnbinding += HandleContextUnbinding;
        if (localPlayerManager.TryGetContext(out LocalPlayerContext context))
        {
            HandleContextBound(context);
        }
    }

    void OnDisable()
    {
        if (localPlayerManager != null)
        {
            localPlayerManager.ContextBound -= HandleContextBound;
            localPlayerManager.ContextUnbinding -= HandleContextUnbinding;
        }

        Unbind();
    }

    void Update()
    {
        // 탑승 상태가 좌석 정보보다 먼저 도착하면 차체 없이 궤도로 보다가, 좌석이 보이는 대로 차체를 넘깁니다.
        if (!isBoardedView ||
            boardedVehicle != null ||
            statusReadModel == null)
        {
            return;
        }

        PlayerStatusSnapshot snapshot = statusReadModel.StatusSnapshot;
        if (snapshot.IsDead || !snapshot.IsBoarded)
        {
            return;
        }

        boardedVehicle = FindBoardedVehicle();
        if (boardedVehicle != null)
        {
            cameraPort.SetVehicleTarget(localPlayer, boardedVehicle);
        }
    }

    void HandleContextBound(LocalPlayerContext context)
    {
        Unbind();
        statusReadModel = context.StatusReadModel;
        cameraPort = context.Camera;
        // 바인딩 직후 카메라는 로컬 플레이어를 1인칭으로 비추고 있습니다.
        localPlayer = cameraPort?.ViewTarget;
        if (statusReadModel == null || localPlayer == null)
        {
            return;
        }

        statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
        HandleStatusChanged(statusReadModel.StatusSnapshot);
    }

    void HandleContextUnbinding(LocalPlayerContext context)
    {
        Unbind();
    }

    void Unbind()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
            statusReadModel = null;
        }

        cameraPort = null;
        localPlayer = null;
        isBoardedView = false;
        boardedVehicle = null;
    }

    void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        // 사망하면 관전 카메라가 넘겨받으므로 덮어쓰지 않습니다.
        if (snapshot.IsDead || isBoardedView == snapshot.IsBoarded)
        {
            return;
        }

        isBoardedView = snapshot.IsBoarded;
        boardedVehicle = null;
        if (isBoardedView)
        {
            boardedVehicle = FindBoardedVehicle();
            cameraPort.SetVehicleTarget(localPlayer, boardedVehicle);
        }
        else
        {
            cameraPort.SetTarget(localPlayer);
        }
    }

    // 로컬 플레이어가 앉아 있는 차량의 차체를 찾습니다. 좌석 정보가 아직 없으면 null입니다.
    Transform FindBoardedVehicle()
    {
        if (!localPlayer.TryGetComponent(out NetworkObject playerObject))
        {
            return null;
        }

        foreach (VehicleBoardingState vehicle in
                 FindObjectsByType<VehicleBoardingState>(FindObjectsSortMode.None))
        {
            if (vehicle.Object != null &&
                vehicle.Object.IsValid &&
                vehicle.IsPlayerBoarded(playerObject))
            {
                return vehicle.BodyRoot;
            }
        }

        return null;
    }
}

using Fusion;
using UnityEngine;

public interface IEnvironmentInteractor
{
    NetworkObject PlayerObject { get; }
    Transform PlayerTransform { get; }
    bool HasInputAuthority { get; }

    /// <summary>
    /// 상호작용을 실행하지 못한 이유처럼, 이 플레이어 화면에 잠깐 띄울 알림을 냅니다.
    /// </summary>
    void ShowNotice(string message);
}

public interface ILobbyWorldActions
{
    NetworkObject AuthorityObject { get; }
    void RequestOpenMapPanel();
}

public interface IVehicleBoardingActions
{
    NetworkObject InteractionObject { get; }
    bool DepartureConfirmed { get; }
    bool DepartureLocked { get; }

    /// <summary>
    /// 씬마다 다른 출발 조건입니다. 연결되지 않았으면 null입니다.
    /// </summary>
    IVehicleDepartureRule DepartureRule { get; }
    bool IsPlayerBoarded(NetworkObject playerObject);
    bool IsDriver(NetworkObject playerObject);
}

/// <summary>
/// 씬마다 다른 차량 출발 조건입니다. 모든 피어에서 네트워크 상태만 읽어 판단합니다.
/// </summary>
public interface IVehicleDepartureRule
{
    /// <summary>
    /// 지금 출발할 수 없으면 그 이유를 돌려줍니다.
    /// </summary>
    bool TryGetBlockReason(out string reason);

    /// <summary>
    /// 지금 출발하면 차 밖에 남겨질 살아 있는 플레이어 수입니다.
    /// </summary>
    int CountLeftBehind();
}

public interface IVehiclePassenger
{
    NetworkObject PassengerObject { get; }
    bool IsAlive { get; }
    bool IsAttacking { get; }
    bool CanMove { get; }
    void SetVehicleBoarded(bool isBoarded);
    bool ForceDeath();
    bool TryGetActiveCarryItem(out NetworkObject itemObject);
}

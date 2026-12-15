using Fusion;
using UnityEngine;

/// <summary>
/// 자동차 문짝 하나의 탑승·하차·출발 입력을 차량 상태로 전달합니다.
/// 탑승 요청은 이 문짝 Collider로 시선을 검증하도록 옵션 ID에 문짝 번호를 담습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class VehicleBoardingInteractable :
    EnvironmentInteractableBehaviour
{
    internal const byte ExitOptionId = 1;
    internal const byte DepartOptionId = 2;
    private const byte FirstBoardOptionId = 3;
    private const int BoardedPriorityBonus = 100;

    private IVehicleBoardingActions vehicle;
    private int doorIndex;

    protected override bool HasRequiredActions => vehicle != null;
    protected override string MissingActionsWarning =>
        "차량 탑승 동작이 연결되지 않아 상호작용을 비활성화합니다.";

    public void Initialize(IVehicleBoardingActions boardingActions, int index)
    {
        vehicle = boardingActions;
        doorIndex = index;
        if (vehicle == null)
        {
            ValidateRequiredActions();
        }
    }

    internal static bool TryParseBoardOption(byte optionId, out int index)
    {
        index = optionId - FirstBoardOptionId;
        return optionId >= FirstBoardOptionId;
    }

    protected override bool CanInteract(IEnvironmentInteractor interactor)
    {
        return interactor.PlayerObject != null && !vehicle.DepartureConfirmed;
    }

    protected override EnvironmentInteractionInfo GetInteractionInfo(
        IEnvironmentInteractor interactor)
    {
        NetworkObject playerObject = interactor.PlayerObject;
        if (!vehicle.IsPlayerBoarded(playerObject))
        {
            return CreateInteractionInfo(
                EnvironmentInteractionMode.Press,
                "Board");
        }

        // 이어받은 탑승은 전원이 한 번 내리기 전까지 출발 안내를 숨깁니다.
        bool canDepart = vehicle.IsDriver(playerObject) &&
                         !vehicle.DepartureLocked;
        return CreateInteractionInfo(
            canDepart
                ? EnvironmentInteractionMode.Press | EnvironmentInteractionMode.Hold
                : EnvironmentInteractionMode.Press,
            "Exit",
            BoardedPriorityBonus,
            holdVerb: canDepart ? GetDepartVerb() : null);
    }

    // 출발하면 차 밖에 남겨질 살아 있는 인원을 출발 안내 뒤에 붙입니다.
    // 인원 수가 들어간 문구는 HUD가 통째로 번역할 수 없으므로 여기서 GameText 번역 표의 현재 언어 형식으로 채웁니다.
    private string GetDepartVerb()
    {
        int leftBehind = vehicle.DepartureRule?.CountLeftBehind() ?? 0;
        return leftBehind > 0
            ? GameText.Format("Depart ({0} left behind)", leftBehind)
            : "Depart";
    }

    protected override void ExecuteInteraction(
        IEnvironmentInteractor interactor,
        EnvironmentInteractionMode mode)
    {
        // 출발 조건이 안 되면 요청을 보내지 않고 이유를 운전석 플레이어 화면에 띄웁니다.
        if (mode == EnvironmentInteractionMode.Hold &&
            vehicle.DepartureRule != null &&
            vehicle.DepartureRule.TryGetBlockReason(out string blockReason))
        {
            interactor.ShowNotice(blockReason);
            return;
        }

        NetworkObject playerObject = interactor.PlayerObject;
        bool isBoarded = vehicle.IsPlayerBoarded(playerObject);
        byte optionId = mode == EnvironmentInteractionMode.Hold
            ? DepartOptionId
            : isBoarded
                ? ExitOptionId
                : (byte)(FirstBoardOptionId + doorIndex);
        TryRequestAuthorizedInteraction(
            interactor,
            vehicle.InteractionObject,
            InteractionSlot.Context,
            mode,
            optionId);
    }

    internal InteractionAuthorityRequirements GetBoardingRequirements()
    {
        return InteractionAuthorityRequirements.Gaze(InteractionCollider);
    }
}

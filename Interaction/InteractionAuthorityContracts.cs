using Fusion;
using UnityEngine;

public enum InteractionSlot : byte
{
    Context,
    Item
}

public enum InteractionGesture : byte
{
    Press,
    Hold
}

public enum InteractionResult : byte
{
    Success,
    InvalidActor,
    InvalidTarget,
    RateLimited,
    Unavailable,
    OutOfRange,
    Blocked,
    DomainRejected,
    Misconfigured
}

public readonly struct InteractionRequest
{
    public InteractionRequest(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId)
    {
        TargetObject = targetObject;
        Slot = slot;
        Gesture = gesture;
        OptionId = optionId;
    }

    public NetworkObject TargetObject { get; }
    public InteractionSlot Slot { get; }
    public InteractionGesture Gesture { get; }
    public byte OptionId { get; }
}

public readonly struct InteractionAuthorityContext
{
    public InteractionAuthorityContext(
        NetworkRunner runner,
        NetworkObject actorObject,
        PlayerStatus actorStatus,
        PlayerLook actorLook,
        PlayerActionAreaData areaData,
        LayerMask obstructionMask)
    {
        Runner = runner;
        ActorObject = actorObject;
        ActorStatus = actorStatus;
        ActorLook = actorLook;
        AreaData = areaData;
        ObstructionMask = obstructionMask;
    }

    public NetworkRunner Runner { get; }
    public NetworkObject ActorObject { get; }
    public PlayerStatus ActorStatus { get; }
    public PlayerLook ActorLook { get; }
    public Transform ActorTransform =>
        ActorObject != null ? ActorObject.transform : null;
    public PlayerActionAreaData AreaData { get; }
    public LayerMask ObstructionMask { get; }
}

public readonly struct InteractionAuthorityRequirements
{
    private InteractionAuthorityRequirements(
        Collider interactionCollider,
        bool requiresSpatialValidation,
        float gazeAssistBonus)
    {
        InteractionCollider = interactionCollider;
        RequiresSpatialValidation = requiresSpatialValidation;
        GazeAssistBonus = Mathf.Max(0f, gazeAssistBonus);
    }

    public static InteractionAuthorityRequirements NoSpatialValidation =>
        new(null, false, 0f);

    /// <summary>
    /// 행위자의 시선이 막힘 없이 대상에 닿아야 하는 요청입니다.
    /// </summary>
    /// <param name="interactionCollider">시선을 판정할 Collider입니다. null이면 대상의 모든 Collider로 판정합니다.</param>
    public static InteractionAuthorityRequirements Gaze(
        Collider interactionCollider) =>
        new(interactionCollider, true, 0f);

    /// <summary>
    /// 행위자의 시선이 막힘 없이 대상에 닿아야 하되, 시선 보정 반경을 gazeAssistBonus(m)만큼 더 넓게 인정하는 요청입니다.
    /// 작은 아이템 줍기(ItemDefinition.pickupGazeAssistRadius)처럼 클라이언트가 넓힌 보정 반경을 서버 검증에도 맞출 때 씁니다.
    /// </summary>
    /// <param name="interactionCollider">시선을 판정할 Collider입니다. null이면 대상의 모든 Collider로 판정합니다.</param>
    /// <param name="gazeAssistBonus">PlayerActionAreaData.gazeAssistRadius에 더할 보정 반경(m)입니다.</param>
    public static InteractionAuthorityRequirements Gaze(
        Collider interactionCollider,
        float gazeAssistBonus) =>
        new(interactionCollider, true, gazeAssistBonus);

    public Collider InteractionCollider { get; }
    public bool RequiresSpatialValidation { get; }

    /// <summary>
    /// 서버 시선 검증에서 PlayerActionAreaData.gazeAssistRadius에 더하는 보정 반경(m)입니다.
    /// </summary>
    public float GazeAssistBonus { get; }
}

public interface IAuthorizedInteractionHandler
{
    InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements);

    InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request);
}

public interface IPlayerItemInteractionAuthorityHandler :
    IAuthorizedInteractionHandler
{
}

public interface IInteractionAuthorityRequester
{
    void RequestInteraction(
        NetworkObject targetObject,
        InteractionSlot slot,
        InteractionGesture gesture,
        byte optionId);
}

using Fusion;
using UnityEngine;

internal static class InteractionValidationPipeline
{
    // RPC 도착 시점과 입력 틱이 어긋나 서버의 시선이 클라이언트보다 늦을 수 있어 두는 여유입니다.
    private const float GazeDistanceTolerance = 0.5f;
    private const float GazeAssistTolerance = 0.5f;

    public static InteractionResult TryExecute(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        IAuthorizedInteractionHandler handler)
    {
        if ((request.Slot != InteractionSlot.Context &&
             request.Slot != InteractionSlot.Item) ||
            (request.Gesture != InteractionGesture.Press &&
             request.Gesture != InteractionGesture.Hold))
        {
            return InteractionResult.InvalidTarget;
        }

        if (context.Runner == null ||
            context.ActorObject == null ||
            !context.ActorObject.IsValid ||
            !context.ActorObject.HasStateAuthority ||
            context.ActorObject.Runner != context.Runner ||
            !context.ActorObject.InputAuthority.IsRealPlayer ||
            context.Runner.GetPlayerObject(
                context.ActorObject.InputAuthority) != context.ActorObject ||
            context.ActorStatus == null ||
            context.ActorStatus.IsDead ||
            context.ActorStatus.IsAttacking ||
            context.ActorStatus.IsHeld)
        {
            return InteractionResult.InvalidActor;
        }

        NetworkObject targetObject = request.TargetObject;
        if (targetObject == null ||
            !targetObject.IsValid ||
            !targetObject.HasStateAuthority ||
            targetObject.Runner != context.Runner ||
            handler == null)
        {
            return InteractionResult.InvalidTarget;
        }

        InteractionResult validationResult = handler.ValidateInteraction(
            context,
            request,
            out InteractionAuthorityRequirements requirements);
        if (validationResult != InteractionResult.Success)
        {
            return validationResult;
        }

        InteractionResult spatialResult = ValidateSpatialRequirements(
            context,
            request,
            requirements);
        if (spatialResult != InteractionResult.Success)
        {
            return spatialResult;
        }

        return handler.ExecuteInteraction(context, request);
    }

    private static InteractionResult ValidateSpatialRequirements(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        in InteractionAuthorityRequirements requirements)
    {
        if (!requirements.RequiresSpatialValidation)
        {
            return InteractionResult.Success;
        }

        if (context.AreaData == null ||
            context.ActorLook == null)
        {
            return InteractionResult.Misconfigured;
        }

        Collider configuredCollider = requirements.InteractionCollider;
        if (configuredCollider != null)
        {
            // 구성 Collider는 권한 핸들러가 서버 씬에서 선택한 신뢰 대상입니다.
            // 로비 세션처럼 RPC 대상과 공간 대상이 다른 경우도 허용합니다.
            if (!configuredCollider.enabled)
            {
                return InteractionResult.Misconfigured;
            }

            return IsGazeOnCollider(context, configuredCollider, requirements.GazeAssistBonus)
                ? InteractionResult.Success
                : InteractionResult.OutOfRange;
        }

        NetworkObject targetObject = request.TargetObject;
        Collider[] targetColliders =
            targetObject.GetComponentsInChildren<Collider>(false);
        bool hasUsableCollider = false;
        foreach (Collider targetCollider in targetColliders)
        {
            if (targetCollider == null ||
                !targetCollider.enabled ||
                targetCollider.GetComponentInParent<NetworkObject>() !=
                targetObject)
            {
                continue;
            }

            hasUsableCollider = true;
            if (IsGazeOnCollider(context, targetCollider, requirements.GazeAssistBonus))
            {
                return InteractionResult.Success;
            }
        }

        return hasUsableCollider
            ? InteractionResult.OutOfRange
            : InteractionResult.Misconfigured;
    }

    // gazeAssistBonus는 요청이 따로 넓힌 보정 반경(예: 작은 아이템 줍기)으로, 공용 보정 반경과 지연 여유에 더합니다.
    private static bool IsGazeOnCollider(
        in InteractionAuthorityContext context,
        Collider targetCollider,
        float gazeAssistBonus)
    {
        Ray viewRay = new(
            context.ActorLook.SimulationViewOrigin,
            context.ActorLook.SimulationViewRotation * Vector3.forward);
        return InteractionGazeUtility.TryEvaluate(
            viewRay,
            targetCollider,
            context.AreaData.gazeMaxDistance + GazeDistanceTolerance,
            context.AreaData.gazeAssistRadius + gazeAssistBonus + GazeAssistTolerance,
            context.ObstructionMask,
            out _,
            out _);
    }
}

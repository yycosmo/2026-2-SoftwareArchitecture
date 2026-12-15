using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public enum VehicleExitSide : byte
{
    Left,
    Right
}

/// <summary>
/// 최대 네 명의 자동차 좌석과 운전자, 출발 상태를 State Authority에서 관리합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class VehicleBoardingState :
    NetworkBehaviour,
    IVehicleBoardingActions,
    IAuthorizedInteractionHandler
{
    public const int SeatCapacity = 4;
    private const int ExitOverlapBufferSize = 32;
    private const float ExitCapsuleClearance = 0.02f;

    [Header("자동차 좌석")]
    [Tooltip("0번 운전석부터 순서대로 사용할 네 개의 좌석 위치입니다.")]
    [SerializeField] private Transform[] seatPoints =
        new Transform[SeatCapacity];

    [Tooltip("좌석 순서대로의 왼쪽 하차 위치입니다. 파란색 Z축(Forward)은 차량 바깥쪽을 향해야 하며, 오른쪽 하차는 차량 중심 기준으로 거울상입니다.")]
    [SerializeField] private Transform[] exitPoints =
        new Transform[SeatCapacity];

    [Header("자동차 하차")]
    [Tooltip("이 자동차에서 우선 사용할 하차 방향입니다.")]
    [SerializeField] private VehicleExitSide exitSide = VehicleExitSide.Left;

    [Tooltip("차량 주변을 둘러보며 하차 자리를 찾을 때 시도할 방향(도)입니다. 하차 방향 기준 시계 방향이 양수입니다.")]
    [SerializeField] private float[] exitSearchAngles =
        { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };

    [Tooltip("기본 하차 위치가 막혔을 때 바깥쪽 후보를 늘릴 간격입니다.")]
    [SerializeField, Min(0.1f)] private float unboardSearchStep = 0.5f;

    [Tooltip("선택 방향과 차량 주변에서 하차 위치를 찾을 최대 추가 거리입니다.")]
    [SerializeField, Min(0.5f)] private float unboardSearchMaxDistance = 10f;

    [Tooltip("하차 위치의 플레이어 캡슐과 겹치는지 검사할 물리 레이어입니다.")]
    [SerializeField] private LayerMask unboardObstructionLayers = ~0;

    [Header("자동차 상호작용")]
    [Tooltip("탑승을 받는 문짝별 상호작용 컴포넌트입니다. 탑승 요청은 요청한 문짝의 Collider로 시선을 검증합니다.")]
    [SerializeField] private VehicleBoardingInteractable[] boardingInteractables;

    [Header("효과음 피드백")]
    [Tooltip("효과음 재생 시 사용할 컴포넌트입니다.")]
    [SerializeField] private InteractionFeedbackAdapter feedbackAdapter;

    [Networked, Capacity(SeatCapacity)]
    private NetworkArray<NetworkObject> SeatOccupants => default;

    [Networked] public NetworkObject DriverObject { get; private set; }
    [Networked] public NetworkBool DepartureConfirmed { get; private set; }

    /// <summary>
    /// 씬 전환으로 이어받은 탑승은 전원이 한 번 내리기 전까지 출발할 수 없습니다.
    /// 호스트가 PendingExitPlayers를 기준으로 매 틱 갱신합니다.
    /// </summary>
    [Networked] public NetworkBool DepartureLocked { get; private set; }

    /// <summary>
    /// 씬 전환으로 좌석이 복원되어, 출발 전에 한 번 차 밖으로 나가야 하는 플레이어입니다.
    /// 교대로 내렸다 타도 각자 한 번 내린 것으로 인정하도록 플레이어별로 추적합니다.
    /// </summary>
    [Networked, Capacity(SeatCapacity)]
    private NetworkArray<PlayerRef> PendingExitPlayers => default;

    NetworkObject IVehicleBoardingActions.InteractionObject => Object;
    bool IVehicleBoardingActions.DepartureConfirmed => DepartureConfirmed;
    bool IVehicleBoardingActions.DepartureLocked => DepartureLocked;

    /// <summary>
    /// 씬 Manager가 연결한 출발 조건입니다(로비: 전원 탑승·목적지, 인게임: 남겨질 인원).
    /// </summary>
    public IVehicleDepartureRule DepartureRule { get; private set; }

    /// <summary>
    /// 차체 콜라이더와 모델을 함께 담은 차량 루트입니다. 탑승 카메라가 이 아래 콜라이더를 차체로 보고 차 안으로 들어가지 않습니다.
    /// 차체 콜라이더(Collision)는 이 컴포넌트가 있는 오브젝트의 형제이므로 부모(VehicleRoot)를 차체로 봅니다.
    /// </summary>
    public Transform BodyRoot => transform.parent != null ? transform.parent : transform;

    private sealed class RendererVisibilityState
    {
        public Renderer Renderer;
        public bool WasEnabled;
    }

    private readonly Dictionary<NetworkObject, RendererVisibilityState[]>
        hiddenPlayerRenderers = new();
    private readonly List<NetworkObject> presentationCleanup = new();
    private readonly Collider[] exitOverlapBuffer =
        new Collider[ExitOverlapBufferSize];
    private bool presentedDepartureConfirmed;

    public event Action<VehicleBoardingState> DepartureRequested;
    public event Action<bool> DepartureConfirmationChanged;

    // 직접 상호작용으로 승하차했을 때만 증가하는 순번입니다. 좌석 복원과 정리는 올리지 않습니다.
    [Networked] private int BoardFeedbackSequence { get; set; }
    [Networked] private int UnboardFeedbackSequence { get; set; }

    private int presentedBoardSequence;
    private int presentedUnboardSequence;

    private void Awake()
    {
        if (boardingInteractables == null ||
            boardingInteractables.Length == 0 ||
            Array.IndexOf(boardingInteractables, null) >= 0)
        {
            Debug.LogWarning(
                $"{nameof(VehicleBoardingState)}: 차량 탑승 상호작용 조립에 실패해 컨트롤러를 비활성화합니다.",
                this);
            enabled = false;
            return;
        }

        for (int index = 0; index < boardingInteractables.Length; index++)
        {
            boardingInteractables[index].Initialize(this, index);
        }
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            DriverObject = null;
            DepartureConfirmed = false;
            DepartureLocked = false;

            for (int index = 0; index < SeatCapacity; index++)
            {
                SeatOccupants.Set(index, null);
                PendingExitPlayers.Set(index, PlayerRef.None);
            }
        }

        RefreshPlayerPresentation();
        presentedDepartureConfirmed = DepartureConfirmed;
        if (presentedDepartureConfirmed)
        {
            NotifyDepartureConfirmationChanged(true);
        }

        presentedBoardSequence = BoardFeedbackSequence;
        presentedUnboardSequence = UnboardFeedbackSequence;
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        RestoreAllPlayerRenderers();
        presentedDepartureConfirmed = false;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        RemoveInvalidOccupants();
        UpdateDepartureLock();
    }

    public override void Render()
    {
        RefreshPlayerPresentation();
        PresentInteractionFeedback();
        bool isConfirmed = DepartureConfirmed;
        if (presentedDepartureConfirmed == isConfirmed)
        {
            return;
        }

        presentedDepartureConfirmed = isConfirmed;
        NotifyDepartureConfirmationChanged(isConfirmed);
    }

    public void BindDepartureRule(IVehicleDepartureRule rule)
    {
        DepartureRule = rule;
    }

    public bool IsPlayerBoarded(NetworkObject playerObject)
    {
        return GetSeatIndex(playerObject) >= 0;
    }

    public bool IsDriver(NetworkObject playerObject)
    {
        return playerObject != null && DriverObject == playerObject;
    }

    /// <summary>
    /// 현재 좌석 순서대로 탑승자 네트워크 오브젝트 목록을 만듭니다.
    /// </summary>
    public IReadOnlyList<NetworkObject> GetBoardedPlayerObjects()
    {
        List<NetworkObject> result = new(SeatCapacity);
        for (int index = 0; index < SeatCapacity; index++)
        {
            NetworkObject occupant = SeatOccupants[index];
            if (occupant != null)
            {
                result.Add(occupant);
            }
        }

        return result.AsReadOnly();
    }

    public InteractionResult ValidateInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request,
        out InteractionAuthorityRequirements requirements)
    {
        requirements = InteractionAuthorityRequirements.NoSpatialValidation;
        NetworkObject playerObject = context.ActorObject;
        if (request.TargetObject != Object ||
            request.Slot != InteractionSlot.Context ||
            DepartureConfirmed ||
            !playerObject.TryGetComponent(out IVehiclePassenger passenger) ||
            !passenger.IsAlive)
        {
            return InteractionResult.Unavailable;
        }

        int seatIndex = GetSeatIndex(playerObject);
        if (TryGetBoardingDoor(request.OptionId, out VehicleBoardingInteractable door))
        {
            if (request.Gesture != InteractionGesture.Press ||
                seatIndex >= 0 ||
                passenger.IsAttacking ||
                !passenger.CanMove ||
                FindBoardingSeatIndex() < 0)
            {
                return InteractionResult.DomainRejected;
            }

            requirements = door.GetBoardingRequirements();
            return InteractionResult.Success;
        }

        switch (request.OptionId)
        {
            case VehicleBoardingInteractable.ExitOptionId:
                return request.Gesture == InteractionGesture.Press &&
                       seatIndex >= 0
                    ? InteractionResult.Success
                    : InteractionResult.DomainRejected;

            case VehicleBoardingInteractable.DepartOptionId:
                return request.Gesture == InteractionGesture.Hold &&
                       seatIndex >= 0 &&
                       !DepartureLocked &&
                       DriverObject == playerObject
                    ? InteractionResult.Success
                    : InteractionResult.DomainRejected;

            default:
                return InteractionResult.Unavailable;
        }
    }

    public InteractionResult ExecuteInteraction(
        in InteractionAuthorityContext context,
        in InteractionRequest request)
    {
        NetworkObject playerObject = context.ActorObject;
        if (!HasStateAuthority ||
            !playerObject.TryGetComponent(out IVehiclePassenger passenger))
        {
            return InteractionResult.InvalidActor;
        }

        if (TryGetBoardingDoor(request.OptionId, out _))
        {
            int targetSeatIndex = FindBoardingSeatIndex();
            if (targetSeatIndex < 0)
            {
                return InteractionResult.DomainRejected;
            }

            if (ApplyBoard(playerObject, passenger, targetSeatIndex))
            {
                BoardFeedbackSequence++;
            }
            return InteractionResult.Success;
        }

        switch (request.OptionId)
        {
            case VehicleBoardingInteractable.ExitOptionId:
                int currentSeatIndex = GetSeatIndex(playerObject);
                if (currentSeatIndex < 0)
                {
                    return InteractionResult.DomainRejected;
                }

                ApplyUnboard(playerObject, passenger, currentSeatIndex);
                UnboardFeedbackSequence++;
                return InteractionResult.Success;

            case VehicleBoardingInteractable.DepartOptionId:
                NotifyDepartureRequested();
                return InteractionResult.Success;

            default:
                return InteractionResult.Unavailable;
        }
    }

    private bool TryGetBoardingDoor(
        byte optionId,
        out VehicleBoardingInteractable door)
    {
        door = null;
        if (!VehicleBoardingInteractable.TryParseBoardOption(
                optionId,
                out int doorIndex) ||
            doorIndex >= boardingInteractables.Length)
        {
            return false;
        }

        door = boardingInteractables[doorIndex];
        return true;
    }

    /// <summary>
    /// 씬 전환 전에 앉아 있던 좌석을 State Authority에서 그대로 복원합니다.
    /// 좌석이 비어 있고 탑승 가능한 플레이어일 때만 앉히며, 이어받은 탑승은 출발을 잠급니다.
    /// </summary>
    public bool TryRestoreBoarding(NetworkObject playerObject, int seatIndex)
    {
        if (!HasStateAuthority ||
            !StateBufferIsValid ||
            seatIndex < 0 ||
            seatIndex >= SeatCapacity ||
            playerObject == null ||
            SeatOccupants[seatIndex] != null ||
            GetSeatIndex(playerObject) >= 0 ||
            !playerObject.TryGetComponent(out IVehiclePassenger passenger) ||
            !passenger.IsAlive ||
            !ApplyBoard(playerObject, passenger, seatIndex))
        {
            return false;
        }

        // 이 플레이어가 한 번 내릴 때까지 출발을 잠급니다.
        // 다음 틱의 UpdateDepartureLock 전에도 잠금이 유지되도록 즉시 설정합니다.
        AddPendingExitPlayer(playerObject.InputAuthority);
        DepartureLocked = true;
        return true;
    }

    private void AddPendingExitPlayer(PlayerRef player)
    {
        int emptyIndex = -1;
        for (int index = 0; index < SeatCapacity; index++)
        {
            PlayerRef pendingPlayer = PendingExitPlayers[index];
            if (pendingPlayer == player)
            {
                return;
            }

            if (emptyIndex < 0 && pendingPlayer == PlayerRef.None)
            {
                emptyIndex = index;
            }
        }

        if (emptyIndex >= 0)
        {
            PendingExitPlayers.Set(emptyIndex, player);
        }
    }

    /// <summary>
    /// 좌석이 복원된 플레이어 중 차 밖으로 나간 플레이어를 대기 목록에서 지우고,
    /// 아직 한 번도 내리지 않은 플레이어가 남아 있는지에 따라 출발 잠금을 갱신합니다.
    /// </summary>
    private void UpdateDepartureLock()
    {
        bool hasPendingPlayer = false;
        for (int index = 0; index < SeatCapacity; index++)
        {
            PlayerRef player = PendingExitPlayers[index];
            if (player == PlayerRef.None)
            {
                continue;
            }

            // 직접 하차뿐 아니라 사망 정리나 세션 퇴장으로 좌석을 벗어난 경우도 내린 것으로 봅니다.
            // 그렇지 않으면 다시 내릴 수 없는 플레이어 때문에 출발이 영구히 잠깁니다.
            NetworkObject playerObject = Runner.GetPlayerObject(player);
            if (playerObject == null || GetSeatIndex(playerObject) < 0)
            {
                PendingExitPlayers.Set(index, PlayerRef.None);
                continue;
            }

            hasPendingPlayer = true;
        }

        if (DepartureLocked != hasPendingPlayer)
        {
            DepartureLocked = hasPendingPlayer;
        }
    }

    private bool ApplyBoard(
        NetworkObject playerObject,
        IVehiclePassenger passenger,
        int seatIndex)
    {
        Transform seatPoint = GetSeatPoint(seatIndex);
        if (seatPoint == null ||
            !playerObject.TryGetComponent(
                out NetworkCharacterController characterController))
        {
            return false;
        }

        SeatOccupants.Set(seatIndex, playerObject);
        // 운전석은 0번이므로 복원 순서와 무관하게 좌석 번호로 운전자를 정합니다.
        if (seatIndex == 0)
        {
            DriverObject = playerObject;
        }

        if (passenger.TryGetActiveCarryItem(out NetworkObject activeItemObject) &&
            activeItemObject.TryGetComponent(out FlashlightItem flashlight))
        {
            flashlight.SetLit(false);
        }

        passenger.SetVehicleBoarded(true);
        characterController.Teleport(
            seatPoint.position,
            seatPoint.rotation);
        SnapPlayerLook(playerObject, seatPoint.rotation);

        Debug.Log(
            $"{nameof(VehicleBoardingState)}: Player {playerObject.InputAuthority.PlayerId}가 {seatIndex}번 좌석에 탑승했습니다.",
            this);
        return true;
    }

    private void ApplyUnboard(
        NetworkObject playerObject,
        IVehiclePassenger passenger,
        int seatIndex)
    {
        SeatOccupants.Set(seatIndex, null);
        if (DriverObject == playerObject)
        {
            DriverObject = null;
        }

        passenger.SetVehicleBoarded(false);
        if (GetExitPoint(seatIndex) != null &&
            playerObject.TryGetComponent(
                out NetworkCharacterController characterController))
        {
            playerObject.TryGetComponent(
                out CharacterController collisionController);
            ResolveUnboardPose(
                playerObject,
                collisionController,
                seatIndex,
                out Vector3 targetPosition,
                out _);
            // 하차 위치는 차량 바깥쪽으로 찾되, 내린 뒤에는 앉아 있던 좌석 방향(차량 앞)을 그대로 바라봅니다.
            Transform seatPoint = GetSeatPoint(seatIndex);
            Quaternion targetRotation = Quaternion.Euler(
                0f,
                (seatPoint != null ? seatPoint : transform).eulerAngles.y,
                0f);
            characterController.Teleport(
                targetPosition,
                targetRotation);
            SnapPlayerLook(playerObject, targetRotation);
        }

        Debug.Log(
            $"{nameof(VehicleBoardingState)}: Player {playerObject.InputAuthority.PlayerId}가 자동차에서 내렸습니다.",
            this);
    }

    private static void SnapPlayerLook(
        NetworkObject playerObject,
        Quaternion worldRotation)
    {
        // 클라이언트가 누적한 시선이 강제로 바꾼 방향을 다음 틱에 되돌리지 않게 시선을 맞춥니다.
        if (playerObject.TryGetComponent(out PlayerLook look))
        {
            look.SnapYaw(worldRotation.eulerAngles.y);
        }
    }

    private void ResolveUnboardPose(
        NetworkObject playerObject,
        CharacterController collisionController,
        int seatIndex,
        out Vector3 targetPosition,
        out Quaternion targetRotation)
    {
        Pose preferredPose = GetExitPose(seatIndex, exitSide);
        targetPosition = preferredPose.position;
        targetRotation = preferredPose.rotation;
        if (collisionController == null)
        {
            return;
        }

        Vector3 preferredOutward = GetHorizontalOutward(preferredPose);
        if (TryFindAlongOutward(
                playerObject,
                collisionController,
                preferredPose,
                preferredOutward,
                out targetPosition,
                out targetRotation))
        {
            return;
        }

        VehicleExitSide oppositeSide = exitSide == VehicleExitSide.Left
            ? VehicleExitSide.Right
            : VehicleExitSide.Left;
        Pose oppositePose = GetExitPose(seatIndex, oppositeSide);
        if (TryFindAlongOutward(
                playerObject,
                collisionController,
                oppositePose,
                GetHorizontalOutward(oppositePose),
                out targetPosition,
                out targetRotation))
        {
            return;
        }

        if (TryFindAroundVehicle(
                playerObject,
                collisionController,
                preferredPose,
                preferredOutward,
                out targetPosition,
                out targetRotation))
        {
            return;
        }

        targetPosition = preferredPose.position +
                         preferredOutward * unboardSearchMaxDistance;
        targetRotation = preferredPose.rotation;
        Debug.LogWarning(
            $"{nameof(VehicleBoardingState)}: 빈 하차 위치를 찾지 못해 선택 방향의 최대 거리로 강제 하차합니다.",
            this);
    }

    private bool TryFindAlongOutward(
        NetworkObject playerObject,
        CharacterController collisionController,
        Pose basePose,
        Vector3 outward,
        out Vector3 targetPosition,
        out Quaternion targetRotation)
    {
        int stepCount = Mathf.CeilToInt(
            unboardSearchMaxDistance / unboardSearchStep);
        for (int stepIndex = 0; stepIndex <= stepCount; stepIndex++)
        {
            float distance = Mathf.Min(
                stepIndex * unboardSearchStep,
                unboardSearchMaxDistance);
            Vector3 candidatePosition =
                basePose.position + outward * distance;
            if (!IsExitPositionClear(
                    playerObject,
                    collisionController,
                    candidatePosition,
                    basePose.rotation))
            {
                continue;
            }

            targetPosition = candidatePosition;
            targetRotation = basePose.rotation;
            return true;
        }

        targetPosition = default;
        targetRotation = default;
        return false;
    }

    private bool TryFindAroundVehicle(
        NetworkObject playerObject,
        CharacterController collisionController,
        Pose preferredPose,
        Vector3 preferredOutward,
        out Vector3 targetPosition,
        out Quaternion targetRotation)
    {
        Vector3 vehicleUp = transform.up;
        float heightOffset = Vector3.Dot(
            preferredPose.position - transform.position,
            vehicleUp);
        Vector3 ringCenter = transform.position + vehicleUp * heightOffset;
        float baseRadius = Vector3.ProjectOnPlane(
            preferredPose.position - ringCenter,
            vehicleUp).magnitude;
        int ringCount = Mathf.CeilToInt(
            unboardSearchMaxDistance / unboardSearchStep);

        for (int ringIndex = 0; ringIndex <= ringCount; ringIndex++)
        {
            float radius = baseRadius + ringIndex * unboardSearchStep;
            foreach (float angle in exitSearchAngles)
            {
                Vector3 direction = Quaternion.AngleAxis(angle, vehicleUp) *
                                    preferredOutward;
                Quaternion rotation = Quaternion.LookRotation(
                    direction,
                    vehicleUp);
                Vector3 candidatePosition = ringCenter + direction * radius;
                if (!IsExitPositionClear(
                        playerObject,
                        collisionController,
                        candidatePosition,
                        rotation))
                {
                    continue;
                }

                targetPosition = candidatePosition;
                targetRotation = rotation;
                return true;
            }
        }

        targetPosition = default;
        targetRotation = default;
        return false;
    }

    private bool IsExitPositionClear(
        NetworkObject playerObject,
        CharacterController collisionController,
        Vector3 targetPosition,
        Quaternion targetRotation)
    {
        Transform playerTransform = playerObject.transform;
        Vector3 scale = playerTransform.lossyScale;
        float radiusScale = Mathf.Max(
            Mathf.Abs(scale.x),
            Mathf.Abs(scale.z));
        float radius = collisionController.radius * radiusScale +
                       ExitCapsuleClearance;
        float height = Mathf.Max(
            collisionController.height * Mathf.Abs(scale.y),
            radius * 2f);
        Vector3 scaledCenter = Vector3.Scale(
            collisionController.center,
            scale);
        Vector3 up = targetRotation * Vector3.up;
        Vector3 center = targetPosition + targetRotation * scaledCenter;
        float halfSegment = Mathf.Max(0f, height * 0.5f - radius);
        Vector3 top = center + up * halfSegment;
        Vector3 bottom = center - up * halfSegment;

        int overlapCount = Physics.OverlapCapsuleNonAlloc(
            top,
            bottom,
            radius,
            exitOverlapBuffer,
            unboardObstructionLayers,
            QueryTriggerInteraction.Ignore);
        if (overlapCount >= exitOverlapBuffer.Length)
        {
            return false;
        }

        for (int index = 0; index < overlapCount; index++)
        {
            Collider overlap = exitOverlapBuffer[index];
            if (overlap == null ||
                overlap.transform == playerTransform ||
                overlap.transform.IsChildOf(playerTransform))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private Transform GetExitPoint(int seatIndex)
    {
        return exitPoints != null &&
               seatIndex >= 0 &&
               seatIndex < exitPoints.Length
            ? exitPoints[seatIndex]
            : null;
    }

    private Pose GetExitPose(int seatIndex, VehicleExitSide side)
    {
        Transform exitPoint = GetExitPoint(seatIndex);
        Pose leftPose = new Pose(exitPoint.position, exitPoint.rotation);
        return side == VehicleExitSide.Left
            ? leftPose
            : MirrorPoseAcrossVehicle(leftPose, exitPoint);
    }

    private Pose MirrorPoseAcrossVehicle(Pose sourcePose, Transform exitPoint)
    {
        Vector3 vehicleUp = transform.up;
        Vector3 mirrorNormal = Vector3.ProjectOnPlane(
            exitPoint.forward,
            vehicleUp);
        if (mirrorNormal.sqrMagnitude <= Mathf.Epsilon)
        {
            mirrorNormal = transform.right;
        }

        mirrorNormal.Normalize();
        Vector3 centerToSource = sourcePose.position - transform.position;
        Vector3 mirroredPosition = sourcePose.position -
                                   2f * Vector3.Dot(
                                       centerToSource,
                                       mirrorNormal) * mirrorNormal;
        Vector3 worldForward = Vector3.Reflect(
            sourcePose.rotation * Vector3.forward,
            mirrorNormal).normalized;
        Vector3 worldUp = Vector3.Reflect(
            sourcePose.rotation * Vector3.up,
            mirrorNormal).normalized;
        return new Pose(
            mirroredPosition,
            Quaternion.LookRotation(worldForward, worldUp));
    }

    private Vector3 GetHorizontalOutward(Pose exitPose)
    {
        Vector3 outward = Vector3.ProjectOnPlane(
            exitPose.rotation * Vector3.forward,
            transform.up);
        return outward.sqrMagnitude > Mathf.Epsilon
            ? outward.normalized
            : -transform.right;
    }

    public bool TryConfirmDeparture()
    {
        if (!HasStateAuthority ||
            !StateBufferIsValid ||
            DepartureConfirmed ||
            DepartureLocked ||
            DriverObject == null)
        {
            return false;
        }

        DepartureConfirmed = true;
        return true;
    }

    public bool TryRollbackDeparture()
    {
        if (!HasStateAuthority ||
            !StateBufferIsValid ||
            !DepartureConfirmed)
        {
            return false;
        }

        DepartureConfirmed = false;
        return true;
    }

    private void NotifyDepartureRequested()
    {
        try
        {
            DepartureRequested?.Invoke(this);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private void NotifyDepartureConfirmationChanged(bool isConfirmed)
    {
        try
        {
            feedbackAdapter.PlayLocalLongInteractionFeedback();
            DepartureConfirmationChanged?.Invoke(isConfirmed);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private int FindBoardingSeatIndex()
    {
        int firstIndex = DriverObject == null ? 0 : 1;
        for (int index = firstIndex; index < SeatCapacity; index++)
        {
            if (SeatOccupants[index] == null && GetSeatPoint(index) != null)
            {
                return index;
            }
        }

        return -1;
    }

    public int GetSeatIndex(NetworkObject playerObject)
    {
        if (playerObject == null)
        {
            return -1;
        }

        for (int index = 0; index < SeatCapacity; index++)
        {
            if (SeatOccupants[index] == playerObject)
            {
                return index;
            }
        }

        return -1;
    }

    private Transform GetSeatPoint(int seatIndex)
    {
        return seatPoints != null &&
               seatIndex >= 0 &&
               seatIndex < seatPoints.Length
            ? seatPoints[seatIndex]
            : null;
    }

    private void RemoveInvalidOccupants()
    {
        for (int index = 0; index < SeatCapacity; index++)
        {
            NetworkObject occupant = SeatOccupants[index];
            if (occupant == null)
            {
                continue;
            }

            IVehiclePassenger passenger = null;
            bool isValid =
                occupant.IsInSimulation &&
                occupant.InputAuthority.IsRealPlayer &&
                Runner.GetPlayerObject(occupant.InputAuthority) == occupant &&
                occupant.TryGetComponent(out passenger) &&
                passenger.IsAlive;
            if (isValid)
            {
                continue;
            }

            SeatOccupants.Set(index, null);
            if (DriverObject == occupant)
            {
                DriverObject = null;
            }

            if (passenger != null && passenger.IsAlive)
            {
                passenger.SetVehicleBoarded(false);
            }
        }
    }

    private void RefreshPlayerPresentation()
    {
        for (int index = 0; index < SeatCapacity; index++)
        {
            NetworkObject occupant = SeatOccupants[index];
            if (occupant != null && !hiddenPlayerRenderers.ContainsKey(occupant))
            {
                HidePlayerRenderers(occupant);
                //feedbackAdapter.PlayLocalInteractionOnFeedback();
            }
        }

        presentationCleanup.Clear();
        foreach (NetworkObject playerObject in hiddenPlayerRenderers.Keys)
        {
            if (!IsPlayerBoarded(playerObject))
            {
                presentationCleanup.Add(playerObject);
            }
        }

        foreach (NetworkObject playerObject in presentationCleanup)
        {
            RestorePlayerRenderers(playerObject);
            //feedbackAdapter.PlayLocalInteractionOffFeedback();
        }
    }

    private void HidePlayerRenderers(NetworkObject playerObject)
    {
        Renderer[] renderers =
            playerObject.GetComponentsInChildren<Renderer>(true);
        RendererVisibilityState[] states =
            new RendererVisibilityState[renderers.Length];
        for (int index = 0; index < renderers.Length; index++)
        {
            Renderer renderer = renderers[index];
            states[index] = new RendererVisibilityState
            {
                Renderer = renderer,
                WasEnabled = renderer != null && renderer.enabled
            };

            if (renderer != null)
            {
                renderer.enabled = false;
            }
        }

        hiddenPlayerRenderers[playerObject] = states;
    }

    private void RestorePlayerRenderers(NetworkObject playerObject)
    {
        if (!hiddenPlayerRenderers.TryGetValue(
                playerObject,
                out RendererVisibilityState[] states))
        {
            return;
        }

        foreach (RendererVisibilityState state in states)
        {
            if (state.Renderer != null)
            {
                state.Renderer.enabled = state.WasEnabled;
            }
        }

        hiddenPlayerRenderers.Remove(playerObject);
    }

    private void RestoreAllPlayerRenderers()
    {
        presentationCleanup.Clear();
        presentationCleanup.AddRange(hiddenPlayerRenderers.Keys);
        foreach (NetworkObject playerObject in presentationCleanup)
        {
            RestorePlayerRenderers(playerObject);
        }
    }

    /// <summary>
    /// 직접 상호작용으로 승하차한 경우에만 효과음을 재생합니다.
    /// </summary>
    private void PresentInteractionFeedback()
    {
        if (presentedBoardSequence != BoardFeedbackSequence)
        {
            presentedBoardSequence = BoardFeedbackSequence;
            feedbackAdapter.PlayLocalInteractionOnFeedback();
        }

        if (presentedUnboardSequence != UnboardFeedbackSequence)
        {
            presentedUnboardSequence = UnboardFeedbackSequence;
            feedbackAdapter.PlayLocalInteractionOffFeedback();
        }
    }

    private void OnValidate()
    {
        if (seatPoints == null || seatPoints.Length != SeatCapacity)
        {
            System.Array.Resize(ref seatPoints, SeatCapacity);
        }

        if (exitPoints == null || exitPoints.Length != SeatCapacity)
        {
            System.Array.Resize(ref exitPoints, SeatCapacity);
        }

        unboardSearchStep = Mathf.Max(0.1f, unboardSearchStep);
        unboardSearchMaxDistance = Mathf.Max(
            unboardSearchStep,
            unboardSearchMaxDistance);
    }
}

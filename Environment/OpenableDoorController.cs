using Fusion;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 일반 문의 네트워크 상태 머신(Closed/Opening/Open/Closing/Broken)을 소유합니다.
/// 전환 시작 틱을 동기화해 모든 피어가 같은 문짝 각도를 계산하고,
/// 통과 가능 여부는 열린 문용 NavMeshLink 활성 상태로 몬스터 경로 계획에 반영합니다.
/// 문짝은 carve하는 NavMeshObstacle과 콜라이더를 달고 문짝과 함께 회전하며,
/// 부서지면(Broken) 문짝의 BreakableDoor가 둘을 끕니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkObject))]
public sealed class OpenableDoorController : NetworkBehaviour, IDoorway
{
    private const float SlabHalfThickness = 0.35f;

    [Header("문 상태")]
    [Tooltip("네트워크 생성 시 문을 열린 상태로 시작할지 결정합니다.")]
    [SerializeField] private bool startOpen;

    [Header("문짝")]
    [Tooltip("힌지 축(로컬 Y)을 중심으로 회전할 문짝입니다. 피벗이 힌지 모서리에 있어야 합니다.")]
    [SerializeField] private Transform doorLeaf;

    [Tooltip("문짝의 차단 Collider입니다. 항상 켜진 채 문짝과 함께 회전하며, 문턱 점유 판정의 기준 크기로도 씁니다.")]
    [FormerlySerializedAs("blockingCollider")]
    [SerializeField] private BoxCollider leafCollider;

    [Tooltip("문짝이 완전히 열렸을 때의 회전 각도(도)입니다. 부호는 ExitFront 쪽으로 열리는 방향을 뜻합니다.")]
    [SerializeField] private float openAngle = 90f;

    [Tooltip("문짝이 완전히 열리거나 닫히는 데 걸리는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float swingDuration = 0.6f;

    [Tooltip("이 진행도 이상 열리면 통과 가능으로 판정합니다.")]
    [SerializeField, Range(0f, 1f)] private float passableProgress = 0.6f;

    [Tooltip("부서진 문짝이 바닥까지 쓰러지는 데 걸리는 시간(초)입니다.")]
    [SerializeField, Min(0f)] private float fallDuration = 0.7f;

    [Header("문턱")]
    [Tooltip("문 폭의 절반(m)입니다. 몬스터가 문턱을 향해 가는지 판단할 때 씁니다.")]
    [SerializeField, Min(0.1f)] private float doorwayHalfWidth = 0.6f;

    [Tooltip("통과할 수 없을 때 몬스터가 문 평면에서 떨어져 대기할 거리(m)입니다.")]
    [SerializeField, Min(0.1f)] private float holdDistance = 1f;

    [Tooltip("문턱 점유 판정에 포함할 물리 레이어입니다. 플레이어와 몬스터 몸체 레이어를 지정합니다.")]
    [SerializeField] private LayerMask occupantLayers = 1 << 8;

    [Header("경로 계획")]
    [Tooltip("문이 통과 가능할 때만 활성화할 NavMeshLink(DoorOpen 영역)입니다. 열린 문만 지나는 몬스터가 이 링크로 문턱을 건넙니다. 문을 여는 몬스터용 Door 영역 링크는 항상 활성이라 여기서 다루지 않습니다. NavMesh가 없는 씬(로비)의 문은 비워 둡니다.")]
    [SerializeField] private NavMeshLink navMeshLink;

    [Header("피드백")]
    [Tooltip("열기 시작할 때(InteractionOn)와 완전히 닫혔을 때(InteractionOff) 효과음을 재생할 어댑터입니다.")]
    [SerializeField] private InteractionFeedbackAdapter feedbackAdapter;

    private DoorSwingOccupancyProbe occupancyProbe;
    private DoorLock doorLock;
    private Quaternion closedLeafLocalRotation;
    private Vector3 closedLeafLocalPosition;
    private Vector3 leafColliderLocalCenter;
    private bool hasAppliedNavigationState;
    private bool appliedLinkState;
    private bool hasAppliedClosedState;
    private bool appliedClosedState;

    [Networked] public OpenableDoorState State { get; private set; }
    [Networked] public int TransitionStartTick { get; private set; }
    [Networked] public int SwingSign { get; private set; }

    public bool HasRequiredReferences =>
        doorLeaf != null &&
        leafCollider != null;

    public Transform DoorLeaf => doorLeaf;

    /// <summary>네트워크 상태에 접근할 수 있는지(Spawned 이후인지) 여부입니다.</summary>
    public bool IsSpawned => Object != null && Object.IsValid;

    public bool IsOpenOrOpening =>
        IsSpawned &&
        (State == OpenableDoorState.Open ||
         State == OpenableDoorState.Opening);

    /// <summary>현재 시뮬레이션 틱 기준 열림 진행도(0=닫힘, 1=열림)입니다.</summary>
    public float SimulationOpenProgress => GetOpenProgress(0f);

    /// <summary>렌더 보간을 포함한 열림 진행도입니다.</summary>
    public float RenderOpenProgress =>
        GetOpenProgress(Runner != null ? Runner.LocalAlpha : 0f);

    public Vector3 Center => transform.position;
    public Vector3 Normal => transform.forward;
    public float HalfWidth => doorwayHalfWidth;
    public float HoldDistance => holdDistance;
    public bool CanRequestOpen =>
        !IsSpawned ||
        (State != OpenableDoorState.Broken && !IsLocked);

    /// <summary>잠긴 문은 열쇠로 잠금을 풀기 전까지 닫힌 상태에서 열리지 않습니다.</summary>
    private bool IsLocked =>
        doorLock != null && doorLock.IsSpawned && doorLock.IsLocked;

    public bool IsPassable =>
        IsSpawned &&
        (State == OpenableDoorState.Open ||
         State == OpenableDoorState.Broken ||
         (State != OpenableDoorState.Closed &&
          SimulationOpenProgress >= passableProgress));

    private void Awake()
    {
        if (!HasRequiredReferences)
        {
            Debug.LogError(
                $"{nameof(OpenableDoorController)}: 문짝과 문짝 Collider를 모두 연결해야 합니다.",
                this);
            enabled = false;
            return;
        }

        TryGetComponent(out doorLock);
        closedLeafLocalRotation = doorLeaf.localRotation;
        closedLeafLocalPosition = doorLeaf.localPosition;
        leafColliderLocalCenter = doorLeaf.InverseTransformPoint(
            leafCollider.transform.TransformPoint(leafCollider.center));
        occupancyProbe = new DoorSwingOccupancyProbe(
            leafCollider,
            transform,
            SlabHalfThickness);
    }

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            State = startOpen
                ? OpenableDoorState.Open
                : OpenableDoorState.Closed;
            TransitionStartTick = Runner.Tick;
            SwingSign = 1;
        }

        hasAppliedNavigationState = false;
        hasAppliedClosedState = false;
        ApplyNavigationState();
        DoorwayRegistry.Register(this);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        DoorwayRegistry.Unregister(this);
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority || !HasRequiredReferences)
        {
            return;
        }

        float openProgress = SimulationOpenProgress;
        switch (State)
        {
            case OpenableDoorState.Opening when openProgress >= 1f:
                State = OpenableDoorState.Open;
                break;
            case OpenableDoorState.Closing when IsClosedSlabOccupied():
                // 닫히는 도중 누군가 문턱에 들어오면 그 위에서 닫히지 않도록 되돌립니다.
                BeginTransition(OpenableDoorState.Opening, openProgress);
                break;
            case OpenableDoorState.Closing when openProgress <= 0f:
                State = OpenableDoorState.Closed;
                break;
        }

        ApplyNavigationState();
    }

    public override void Render()
    {
        ApplyNavigationState();
        ApplyClosedFeedback();
    }

    /// <summary>
    /// 상태 권한 측에서 문을 엽니다. 닫혀 있으면 요청자 반대편으로 열리는 방향을 정하고,
    /// 닫히는 중이면 현재 각도에서 그대로 되돌립니다.
    /// </summary>
    public bool TryRequestOpen(Vector3 requesterPosition)
    {
        if (!HasStateAuthority || !HasRequiredReferences)
        {
            return false;
        }

        switch (State)
        {
            case OpenableDoorState.Broken:
                return false;
            case OpenableDoorState.Open:
            case OpenableDoorState.Opening:
                return true;
            case OpenableDoorState.Closing:
                BeginTransition(
                    OpenableDoorState.Opening,
                    SimulationOpenProgress);
                return true;
            default:
                if (IsLocked)
                {
                    return false;
                }

                SwingSign = ResolveSwingSignAwayFrom(requesterPosition);
                BeginTransition(OpenableDoorState.Opening, 0f);
                return true;
        }
    }

    /// <summary>
    /// 상태 권한 측에서 문을 닫습니다. 문턱에 살아 있는 플레이어나 몬스터가 있으면 거절합니다.
    /// </summary>
    public bool TryRequestClose()
    {
        if (!HasStateAuthority ||
            !HasRequiredReferences ||
            !IsOpenOrOpening)
        {
            return false;
        }

        if (IsClosedSlabOccupied())
        {
            return false;
        }

        BeginTransition(OpenableDoorState.Closing, SimulationOpenProgress);
        return true;
    }

    /// <summary>
    /// 상태 권한 측에서 닫힌 문을 부숩니다. 문짝은 부순 쪽 반대편으로 쓰러지며 되돌아오지 않습니다.
    /// </summary>
    public bool TryBreak(Vector3 breakerPosition)
    {
        if (!HasStateAuthority ||
            !HasRequiredReferences ||
            State != OpenableDoorState.Closed)
        {
            return false;
        }

        SwingSign = ResolveFallSignAwayFrom(breakerPosition);
        TransitionStartTick = Runner.Tick;
        State = OpenableDoorState.Broken;
        return true;
    }

    /// <summary>
    /// 진행도에 해당하는 문짝 로컬 자세입니다. 여닫을 때는 힌지 회전만 바뀌고,
    /// 부서지면 넘어지는 쪽 바닥 모서리를 축으로 쓰러지므로 위치도 함께 바뀝니다.
    /// </summary>
    public void GetLeafLocalPose(
        float openProgress,
        out Vector3 localPosition,
        out Quaternion localRotation)
    {
        int sign = SwingSign == 0 ? 1 : SwingSign;
        if (IsSpawned && State == OpenableDoorState.Broken)
        {
            Vector3 fallEdge = new(
                0f,
                0f,
                leafColliderLocalCenter.z + sign * leafCollider.size.z * 0.5f);
            OpenableDoorSwingMath.GetFallenLeafLocalPose(
                closedLeafLocalPosition,
                closedLeafLocalRotation,
                fallEdge,
                sign,
                openProgress,
                out localPosition,
                out localRotation);
            return;
        }

        localPosition = closedLeafLocalPosition;
        localRotation = OpenableDoorSwingMath.GetLeafLocalRotation(
            closedLeafLocalRotation,
            openAngle,
            sign,
            openProgress);
    }

    private float GetOpenProgress(float alpha)
    {
        if (!IsSpawned)
        {
            return startOpen ? 1f : 0f;
        }

        switch (State)
        {
            case OpenableDoorState.Open:
                return 1f;
            case OpenableDoorState.Closed:
                return 0f;
        }

        if (Runner == null)
        {
            return State == OpenableDoorState.Closing ? 0f : 1f;
        }

        // Broken에서는 열림 진행도 대신 쓰러짐 진행도(0=서 있음, 1=바닥)를 뜻합니다.
        float transitionProgress = OpenableDoorSwingMath.ProgressFromTicks(
            Runner.Tick,
            TransitionStartTick,
            alpha,
            Runner.DeltaTime,
            State == OpenableDoorState.Broken ? fallDuration : swingDuration);
        return State == OpenableDoorState.Closing
            ? 1f - transitionProgress
            : transitionProgress;
    }

    private void BeginTransition(
        OpenableDoorState target,
        float openProgressAtStart)
    {
        float elapsedFraction = target == OpenableDoorState.Opening
            ? openProgressAtStart
            : 1f - openProgressAtStart;
        int elapsedTicks = Runner.DeltaTime > Mathf.Epsilon
            ? Mathf.RoundToInt(
                Mathf.Clamp01(elapsedFraction) * swingDuration / Runner.DeltaTime)
            : 0;
        TransitionStartTick = Runner.Tick - elapsedTicks;
        State = target;
    }

    private int ResolveSwingSignAwayFrom(Vector3 requesterPosition)
    {
        float side = Vector3.Dot(requesterPosition - Center, Normal);
        return side > 0f ? -1 : 1;
    }

    // 쓰러짐은 문짝 두께축(로컬 Z) 기준이라 문짝의 닫힌 월드 회전으로 앞뒤를 판단합니다.
    private int ResolveFallSignAwayFrom(Vector3 breakerPosition)
    {
        Quaternion closedWorldRotation = doorLeaf.parent != null
            ? doorLeaf.parent.rotation * closedLeafLocalRotation
            : closedLeafLocalRotation;
        Vector3 leafForward = closedWorldRotation * Vector3.forward;
        float side = Vector3.Dot(breakerPosition - doorLeaf.position, leafForward);
        return side > 0f ? -1 : 1;
    }

    private bool IsClosedSlabOccupied()
    {
        if (occupancyProbe == null || doorLeaf.parent == null)
        {
            return false;
        }

        Transform leafParent = doorLeaf.parent;
        Quaternion closedWorldRotation =
            leafParent.rotation * closedLeafLocalRotation;
        Vector3 closedLeafOrigin =
            leafParent.TransformPoint(doorLeaf.localPosition);
        Vector3 closedCenter = closedLeafOrigin +
            closedWorldRotation *
            Vector3.Scale(leafColliderLocalCenter, doorLeaf.lossyScale);
        return occupancyProbe.IsClosedSlabOccupied(
            closedCenter,
            closedWorldRotation,
            occupantLayers);
    }

    private void ApplyNavigationState()
    {
        if (navMeshLink == null)
        {
            return;
        }

        bool shouldActivateLink = IsPassable;
        if (hasAppliedNavigationState && appliedLinkState == shouldActivateLink)
        {
            return;
        }

        navMeshLink.activated = shouldActivateLink;
        appliedLinkState = shouldActivateLink;
        hasAppliedNavigationState = true;
    }

    // 닫힘을 벗어나면 여는 소리, 닫힘에 도달하면 닫는 소리를 냅니다.
    // 닫히다 문턱 점유로 되열리면 닫힘에 닿지 않았으므로 소리가 없습니다.
    private void ApplyClosedFeedback()
    {
        // 부서진 문은 여닫는 소리 대신 BreakableDoor가 파괴 소리를 냅니다.
        if (State == OpenableDoorState.Broken)
        {
            return;
        }

        bool closed = State == OpenableDoorState.Closed;
        if (hasAppliedClosedState && appliedClosedState == closed)
        {
            return;
        }

        // 초기 상태 적용(Spawned 직후)이 아니라 실제 상태 변화일 때만 효과음을 재생합니다.
        bool shouldPlayFeedback = hasAppliedClosedState;
        appliedClosedState = closed;
        hasAppliedClosedState = true;

        if (!shouldPlayFeedback || feedbackAdapter == null)
        {
            return;
        }

        if (closed)
        {
            feedbackAdapter.PlayLocalInteractionOffFeedback();
        }
        else
        {
            feedbackAdapter.PlayLocalInteractionOnFeedback();
        }
    }

    private void OnValidate()
    {
        swingDuration = Mathf.Max(0f, swingDuration);
        fallDuration = Mathf.Max(0f, fallDuration);
        doorwayHalfWidth = Mathf.Max(0.1f, doorwayHalfWidth);
        holdDistance = Mathf.Max(0.1f, holdDistance);
    }
}

using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent), typeof(CapsuleCollider))]
public sealed class MonsterMotor : MonoBehaviour
{
    private const float CornerReachDistance = 0.001f;
    private const float MovementAlignmentTolerance = 0.5f;

    // 에이전트는 NavMesh 표면을 따라서만 움직여 문 링크처럼 NavMesh가 끊긴 구간이나 경계 모서리에서 몸보다 뒤처질 수 있습니다.
    // 몸과 이 거리 이상 벌어지면 몸의 위치로 에이전트를 다시 붙여, 다음 경로가 항상 몸의 위치에서 시작되게 합니다.
    private const float AgentResyncTolerance = 0.05f;
    // 몸 아래에서 다닐 수 있는 NavMesh를 찾는 반경입니다. 문턱처럼 NavMesh가 끊긴 곳에서는 찾지 못하고 다음 틱에 다시 시도합니다.
    private const float AgentResyncSampleDistance = 0.5f;
    // 이미 NavMesh 밖으로 벗어난 몸을 가장 가까운 허용 NavMesh로 되돌릴 때 찾는 반경입니다.
    private const float BodyRecoverySampleDistance = 3f;
    // 다른 몬스터 몸과 맞닿지 않고 이만큼 더 떨어져 서도록 밀어냅니다.
    private const float MonsterSeparationSkin = 0.1f;

    // 이동할 때 겹치지 않게 비켜 설 다른 몬스터들입니다. 이동은 호스트에서만 하므로 호스트에서만 읽습니다.
    private static readonly List<MonsterMotor> activeMotors = new();

    [Header("이동 연결")]
    [Tooltip("경로 계산과 NavMesh 위치 제약에 사용할 NavMeshAgent입니다. 실제 위치 이동은 네트워크 틱에서 직접 처리합니다.")]
    [SerializeField] private NavMeshAgent navMeshAgent;

    private CapsuleCollider bodyCollider;
    private MonsterNavigationPath navigationPath;
    private MonsterPlayerCollisionResolver playerCollisionResolver;
    private MonsterDoorTraversal doorTraversal;
    private MonsterDoorPolicy doorPolicy = MonsterDoorPolicy.None;
    private float doorHoldDistance;
    private Vector3 currentMoveDirection;
    private float inPlaceTurnSpeed;
    private bool warnedMissingNavMesh;

    public bool HasDestination =>
        navigationPath != null && navigationPath.HasDestination;
    public int AreaMask => navMeshAgent != null ? navMeshAgent.areaMask : 0;

    /// <summary>직전 이동 시뮬레이션에서 통과 불가 문턱 앞에 멈췄는지 여부입니다.</summary>
    public bool IsBlockedByDoorway =>
        doorTraversal != null && doorTraversal.IsBlocked;

    /// <summary>직전 이동 시뮬레이션에서 이동을 막은 문입니다. 막히지 않았으면 null입니다.</summary>
    public IDoorway BlockingDoorway => doorTraversal?.BlockingDoorway;

    /// <summary>멈춘 문을 이 몬스터가 열 수 있는 정책인지 여부입니다.</summary>
    public bool CanOpenBlockingDoorway =>
        doorTraversal != null && doorTraversal.CanOpenBlockingDoorway;

    /// <summary>직전 이동 시뮬레이션에서 몸 앞을 막아 걸음을 줄인 플레이어입니다. 막히지 않았으면 null입니다.</summary>
    public NetworkObject BlockingPlayer { get; private set; }

    /// <summary>
    /// 이 플레이어가 몸을 막아 세운 거리 안에 아직 서 있는지 알려줍니다. 막은 플레이어가 비켜섰는지 판단할 때 씁니다.
    /// </summary>
    public bool IsPlayerWithinBlockingClearance(NetworkObject player)
    {
        return playerCollisionResolver != null &&
               playerCollisionResolver.IsWithinBlockingClearance(player);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetActiveMotors()
    {
        activeMotors.Clear();
    }

    private void Awake()
    {
        EnsureReferences();
    }

    private void OnEnable()
    {
        activeMotors.Add(this);
    }

    private void OnDisable()
    {
        activeMotors.Remove(this);
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    public void SetSimulationEnabled(bool enabled)
    {
        EnsureReferences();
        if (navMeshAgent == null)
        {
            return;
        }

        if (!enabled)
        {
            Stop();
            navMeshAgent.enabled = false;
            return;
        }

        navMeshAgent.enabled = true;
        ConfigureScriptDrivenPosition();
    }

    /// <param name="inPlaceAngularSpeed">RotateTowards로 제자리에서 돌 때 쓰는 초당 회전 각도입니다.</param>
    public void ConfigureMovement(float inPlaceAngularSpeed)
    {
        inPlaceTurnSpeed = Mathf.Max(0f, inPlaceAngularSpeed);
    }

    public void ConfigureDoorPolicy(MonsterDoorPolicy policy)
    {
        doorPolicy = policy;
        EnsureReferences();
        doorTraversal?.Configure(doorPolicy, doorHoldDistance);
    }

    /// <summary>
    /// 통과할 수 없는 문 앞에서 문마다 정한 대기 거리보다 멀리 서야 할 때 최소 대기 거리를 지정합니다.
    /// </summary>
    public void ConfigureDoorHoldDistance(float holdDistance)
    {
        doorHoldDistance = Mathf.Max(0f, holdDistance);
        EnsureReferences();
        doorTraversal?.Configure(doorPolicy, doorHoldDistance);
    }

    public bool CanMove()
    {
        bool canMove = navMeshAgent != null &&
                       navMeshAgent.enabled &&
                       navMeshAgent.isOnNavMesh;

        if (canMove)
        {
            warnedMissingNavMesh = false;
        }
        else if (!warnedMissingNavMesh)
        {
            warnedMissingNavMesh = true;
            Debug.LogWarning(
                $"{name}: 활성화된 NavMeshAgent가 NavMesh 위에 없어 몬스터 이동을 실행할 수 없습니다.",
                this);
        }

        return canMove;
    }

    public bool TrySetDestination(Vector3 destination)
    {
        // 문 링크를 건너는 도중에 경로를 다시 계산하면 링크 시작점으로 되돌아가는 경로가 나오므로,
        // 링크 끝에 도착할 때까지 기존 경로를 유지하고 다음 갱신에서 새 경로를 받습니다.
        // 단, 닫힌 문 앞에서 대기 중이면 문이 끝내 열리지 않을 수 있으므로 다른 경로를 찾도록 허용합니다.
        if (navigationPath != null &&
            navigationPath.IsOnLinkSegment &&
            !IsBlockedByDoorway)
        {
            return true;
        }

        ClearActivePath();
        // 경로는 에이전트 위치에서 계산되므로, 먼저 에이전트를 몸의 위치에 맞춥니다.
        EnsureAgentAtBody();
        if (!CanMove() ||
            navigationPath == null ||
            !navigationPath.TrySetDestination(destination))
        {
            return false;
        }

        SynchronizeAgentPosition();
        return true;
    }

    /// <param name="stoppingDistance">이번 이동에만 쓰는 정지 거리입니다. 에이전트 정지 거리보다 짧으면 에이전트 값을 씁니다.</param>
    public bool SimulateMovement(float speed, float deltaTime, float stoppingDistance = 0f)
    {
        currentMoveDirection = Vector3.zero;
        BlockingPlayer = null;

        float validDeltaTime = Mathf.Max(0f, deltaTime);
        float movementBudget = Mathf.Max(0f, speed) * validDeltaTime;
        if (!HasDestination ||
            movementBudget <= Mathf.Epsilon ||
            validDeltaTime <= Mathf.Epsilon)
        {
            return false;
        }

        if (!CanMove())
        {
            ClearActivePath();
            return false;
        }

        Vector3 currentPosition = transform.position;
        float travelledDistance = 0f;
        navigationPath.SkipReachedCorners(currentPosition);
        doorTraversal?.Tick(validDeltaTime);

        // NavMeshAgent처럼 남은 경로가 정지 거리 안이면 더 다가가지 않습니다. 마지막 코너는 남아 있어 계속 목적지를 바라봅니다.
        // 멈춘 동안에도 아래에서 다른 몬스터와 겹친 만큼은 비켜 섭니다.
        // NavMeshAgent가 오프메시 링크를 끝까지 건너듯 링크 구간에서는 멈추지 않습니다.
        // 링크 위에서는 새 경로를 받지 않으므로(TrySetDestination), 여기서 멈추면 경로가 영영 갱신되지 않습니다.
        if (!navigationPath.IsOnLinkSegment)
        {
            movementBudget = Mathf.Min(
                movementBudget,
                navigationPath.GetRemainingDistance(currentPosition) -
                Mathf.Max(navMeshAgent.stoppingDistance, stoppingDistance));
        }

        while (movementBudget > Mathf.Epsilon &&
               navigationPath.TryGetCurrentCorner(out Vector3 corner))
        {
            // 이동은 수평으로만 계산합니다. 높이는 이동 뒤 NavMesh 표면에서 받습니다.
            Vector3 segment = corner - currentPosition;
            segment.y = 0f;
            float segmentDistance = segment.magnitude;
            if (segmentDistance <= CornerReachDistance)
            {
                currentPosition.x = corner.x;
                currentPosition.z = corner.z;
                navigationPath.AdvanceCorner();
                continue;
            }

            Vector3 direction = segment / segmentDistance;
            float requestedStepDistance = Mathf.Min(
                movementBudget,
                segmentDistance);
            // 문턱은 문 NavMeshLink 구간으로만 건너므로, 문을 건너는 경로(링크 구간과 그 링크로 다가가는 구간)에서만 문을 확인합니다.
            // 링크 끝점이 문 평면에서 1m라, 진입 구간도 봐야 그보다 먼 대기 거리에서 멈출 수 있습니다. 문 앞을 스쳐 지나는 경로는 막지 않습니다.
            // 통과 불가 문턱을 향하면 대기 거리까지만 허용합니다. 열 수 있는 몬스터는 여기서 열기를 요청합니다.
            float doorAllowedDistance = doorTraversal != null &&
                                        (navigationPath.IsOnLinkSegment ||
                                         navigationPath.IsApproachingLinkSegment)
                ? doorTraversal.GetAllowedStepDistance(
                    currentPosition,
                    direction,
                    requestedStepDistance)
                : requestedStepDistance;
            NetworkObject stepBlockingPlayer = null;
            float stepDistance = playerCollisionResolver != null
                ? playerCollisionResolver.GetSafeStepDistance(
                    currentPosition,
                    direction,
                    doorAllowedDistance,
                    out stepBlockingPlayer)
                : doorAllowedDistance;
            if (stepBlockingPlayer != null)
            {
                BlockingPlayer = stepBlockingPlayer;
            }

            currentMoveDirection = direction;
            if (stepDistance <= Mathf.Epsilon)
            {
                if (IsBlockedByDoorway && !CanOpenBlockingDoorway)
                {
                    // 열 수 없는 문 앞에서는 경로를 버려 배회는 즉시, 추격은 다음 갱신에서 다시 찾게 합니다.
                    navigationPath.Clear();
                }

                break;
            }

            currentPosition += direction * stepDistance;
            travelledDistance += stepDistance;
            movementBudget -= stepDistance;

            if (stepDistance >= requestedStepDistance - CornerReachDistance &&
                requestedStepDistance >= segmentDistance - CornerReachDistance)
            {
                currentPosition.x = corner.x;
                currentPosition.z = corner.z;
                navigationPath.AdvanceCorner();
            }

            if (stepDistance < requestedStepDistance - CornerReachDistance)
            {
                break;
            }
        }

        if (!navigationPath.IsOnLinkSegment)
        {
            currentPosition = SeparateFromOtherMonsters(currentPosition);
        }

        if (navigationPath.IsOnLinkSegment &&
            navigationPath.TryGetCurrentSegment(
                out Vector3 linkStart,
                out Vector3 linkEnd))
        {
            // 링크 구간은 NavMesh가 끊긴 문턱을 지나므로 에이전트를 움직이지 않고 몸만 옮깁니다.
            // 높이는 링크 양 끝을 잇고, 링크 끝 코너를 지나 일반 구간에 들어서면 아래에서 에이전트를 다시 붙입니다.
            currentPosition.y = GetLinkHeight(linkStart, linkEnd, currentPosition);
        }
        else
        {
            // 높이는 NavMesh 표면에 클램프된 에이전트 위치에서 받습니다. 코너 사이 직선 보간은 계단에서 바닥과 어긋납니다.
            navMeshAgent.nextPosition = currentPosition;
            Vector3 agentPosition = navMeshAgent.nextPosition;

            // 링크를 막 건넜거나 경계 모서리를 돌 때 에이전트가 표면을 따라오지 못하고 뒤처질 수 있습니다.
            // 몸이 다닐 수 있는 NavMesh 위에 있으면 그 지점으로 에이전트를 옮겨 둘을 다시 맞춥니다.
            // 그대로 두면 다음 경로가 뒤처진 에이전트 위치에서 시작되어 몸이 벽을 뚫고 지나가고,
            // 높이도 에이전트를 따르기 때문에 계단을 오르지 못합니다.
            if (GetHorizontalDistance(agentPosition, currentPosition) > AgentResyncTolerance &&
                TryWarpAgentToNavMesh(
                    currentPosition,
                    AgentResyncSampleDistance,
                    out Vector3 resyncedPosition))
            {
                agentPosition = resyncedPosition;
            }

            currentPosition.y = agentPosition.y;
        }

        transform.position = currentPosition;
        return travelledDistance > Mathf.Epsilon;
    }

    /// <returns>대상 쪽으로 다 돌았으면 true입니다.</returns>
    public bool RotateTowards(Vector3 targetPosition, float deltaTime)
    {
        if (!CanMove())
        {
            return false;
        }

        return RotateTowardsDirection(
            targetPosition - transform.position,
            deltaTime,
            inPlaceTurnSpeed,
            out _);
    }

    /// <param name="angularSpeed">이번에 쓸 초당 회전 각도입니다. 제자리 회전인지 이동 중 회전인지에 따라 AI가 정합니다.</param>
    /// <param name="remainingAngle">돌고 난 뒤에도 몸 정면과 가려는 방향 사이에 남은 각도(도)입니다. AI가 이만큼 감속합니다.</param>
    public bool RotateTowardsMovement(
        Vector3 fallbackTargetPosition,
        float deltaTime,
        float angularSpeed,
        out float remainingAngle)
    {
        remainingAngle = 0f;
        if (!CanMove())
        {
            return false;
        }

        navigationPath?.SkipReachedCorners(transform.position);
        Vector3 movementDirection = GetDesiredMovementDirection(
            fallbackTargetPosition);
        return RotateTowardsDirection(
            movementDirection,
            deltaTime,
            angularSpeed,
            out remainingAngle);
    }

    private Vector3 GetDesiredMovementDirection(
        Vector3 fallbackTargetPosition)
    {
        if (navigationPath != null &&
            navigationPath.TryGetCurrentCorner(out Vector3 corner))
        {
            return corner - transform.position;
        }

        if (currentMoveDirection.sqrMagnitude > Mathf.Epsilon)
        {
            return currentMoveDirection;
        }

        return fallbackTargetPosition - transform.position;
    }

    private bool RotateTowardsDirection(
        Vector3 direction,
        float deltaTime,
        float angularSpeed,
        out float remainingAngle)
    {
        remainingAngle = 0f;
        Vector3 flatDirection = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (flatDirection.sqrMagnitude <= Mathf.Epsilon)
        {
            return true;
        }

        Quaternion targetRotation = Quaternion.LookRotation(
            flatDirection.normalized,
            Vector3.up);
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            Mathf.Max(0f, angularSpeed) *
            Mathf.Max(0f, deltaTime));
        remainingAngle = Quaternion.Angle(transform.rotation, targetRotation);
        return remainingAngle <= MovementAlignmentTolerance;
    }

    public bool TryGetReachableDestination(
        Vector3 samplePosition,
        float sampleDistance,
        out Vector3 destination)
    {
        return TryGetReachableDestination(
            samplePosition,
            sampleDistance,
            out destination,
            out _);
    }

    public bool TryGetReachableDestination(
        Vector3 samplePosition,
        float sampleDistance,
        out Vector3 destination,
        out float pathDistance)
    {
        destination = default;
        pathDistance = 0f;
        // 도달 가능 여부도 에이전트 위치에서 계산되므로 몸의 위치에 맞춘 뒤 판단합니다.
        EnsureAgentAtBody();
        return CanMove() &&
               navigationPath != null &&
               navigationPath.TryGetReachableDestination(
                   samplePosition,
                   sampleDistance,
                   out destination,
                   out pathDistance);
    }

    /// <summary>
    /// 대상까지 길이 끊겨 있어도 걸어갈 수 있는 곳 중 대상에 가장 가까운 지점을 구합니다.
    /// </summary>
    public bool TryGetClosestReachableDestination(
        Vector3 targetPosition,
        out Vector3 destination)
    {
        destination = default;
        // 경로도 에이전트 위치에서 계산되므로 몸의 위치에 맞춘 뒤 판단합니다.
        EnsureAgentAtBody();
        return CanMove() &&
               navigationPath != null &&
               navigationPath.TryGetClosestReachableDestination(
                   targetPosition,
                   out destination);
    }

    public bool TryGetNavigablePosition(
        Vector3 samplePosition,
        float sampleDistance,
        out Vector3 destination)
    {
        destination = default;
        return navigationPath != null &&
               navigationPath.TryGetNavigablePosition(
                   samplePosition,
                   sampleDistance,
                   out destination);
    }

    public void Stop()
    {
        ClearActivePath();
        if (navMeshAgent == null ||
            !navMeshAgent.enabled ||
            !navMeshAgent.isOnNavMesh)
        {
            return;
        }

        navMeshAgent.ResetPath();
        navMeshAgent.isStopped = true;
        SynchronizeAgentPosition();
    }

    public bool HasReachedDestination(float reachDistance)
    {
        return HasDestination &&
               CanMove() &&
               navigationPath.HasReachedDestination(
                   transform.position,
                   reachDistance,
                   navMeshAgent.stoppingDistance);
    }

    private void ClearActivePath()
    {
        navigationPath?.Clear();
        doorTraversal?.Reset();
        currentMoveDirection = Vector3.zero;
    }

    private void EnsureReferences()
    {
        if (navMeshAgent == null)
        {
            navMeshAgent = GetComponent<NavMeshAgent>();
        }

        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<CapsuleCollider>();
        }

        if (navMeshAgent != null &&
            (navigationPath == null || !navigationPath.Uses(navMeshAgent)))
        {
            navigationPath = new MonsterNavigationPath(
                navMeshAgent,
                transform);
        }

        if (bodyCollider != null &&
            (playerCollisionResolver == null ||
             !playerCollisionResolver.Uses(bodyCollider)))
        {
            playerCollisionResolver = new MonsterPlayerCollisionResolver(
                transform,
                bodyCollider);
        }

        if (bodyCollider != null &&
            (doorTraversal == null || !doorTraversal.Uses(transform)))
        {
            doorTraversal = new MonsterDoorTraversal(transform, BodyRadius);
            doorTraversal.Configure(doorPolicy, doorHoldDistance);
        }
    }

    private float BodyRadius
    {
        get
        {
            Vector3 scale = transform.lossyScale;
            return bodyCollider.radius *
                   Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        }
    }

    /// <summary>
    /// 이동한 위치가 다른 몬스터 몸과 겹치면 겹친 만큼 수평으로 밀어내, 같은 대상을 쫓는 몬스터들이
    /// 한 경로 위에 포개지지 않고 옆으로 비켜 서게 합니다. NavMeshAgent 자체 회피는 이동을 네트워크 틱에서
    /// 직접 하므로 쓰지 않습니다. 쓰러져 몸 콜라이더가 꺼진 몬스터와 몸 높이보다 위·아래에 있는 몬스터는 제외하고,
    /// 밀려나는 길도 경로 이동처럼 살아 있는 플레이어 몸 앞과 NavMesh 가장자리에서 멈춥니다.
    /// </summary>
    private Vector3 SeparateFromOtherMonsters(Vector3 position)
    {
        float bodyHeight = bodyCollider.height * Mathf.Abs(transform.lossyScale.y);
        Vector3 push = Vector3.zero;
        foreach (MonsterMotor other in activeMotors)
        {
            if (other == this ||
                other.bodyCollider == null ||
                !other.bodyCollider.enabled)
            {
                continue;
            }

            Vector3 offset = position - other.transform.position;
            if (Mathf.Abs(offset.y) >= bodyHeight)
            {
                continue;
            }

            offset.y = 0f;
            float minimumDistance =
                BodyRadius + other.BodyRadius + MonsterSeparationSkin;
            float sqrDistance = offset.sqrMagnitude;
            if (sqrDistance >= minimumDistance * minimumDistance)
            {
                continue;
            }

            // 정확히 같은 자리에 있으면 방향이 없으므로, 두 몬스터가 서로 반대쪽 월드 축으로 비킵니다.
            float distance = Mathf.Sqrt(sqrDistance);
            Vector3 away = distance > Mathf.Epsilon
                ? offset / distance
                : GetInstanceID() > other.GetInstanceID() ? Vector3.right : Vector3.left;
            push += away * (minimumDistance - distance);
        }

        if (push.sqrMagnitude <= Mathf.Epsilon)
        {
            return position;
        }

        // 옆 몬스터에 밀려 플레이어 캡슐 안으로 들어가면 CharacterController가 겹침을 풀며 플레이어를 밀어냅니다.
        float pushDistance = push.magnitude;
        Vector3 pushDirection = push / pushDistance;
        if (playerCollisionResolver != null)
        {
            pushDistance = playerCollisionResolver.GetSafeStepDistance(
                position,
                pushDirection,
                pushDistance,
                out _);
        }

        Vector3 separatedPosition = position + pushDirection * pushDistance;
        NavMeshQueryFilter queryFilter = new()
        {
            agentTypeID = navMeshAgent.agentTypeID,
            areaMask = navMeshAgent.areaMask
        };
        if (NavMesh.Raycast(position, separatedPosition, out NavMeshHit hit, queryFilter))
        {
            separatedPosition = hit.position;
        }

        separatedPosition.y = position.y;
        return separatedPosition;
    }

    private void ConfigureScriptDrivenPosition()
    {
        navMeshAgent.updatePosition = false;
        navMeshAgent.updateRotation = false;
        navMeshAgent.autoBraking = false;

        // 활성화될 때 에이전트가 겹쳐 구운 다른 표면이나 다닐 수 없는 영역에 붙을 수 있으므로,
        // 이 몬스터가 다닐 수 있는 영역 기준으로 몸의 위치에 다시 붙입니다.
        // 배치가 NavMesh에서 조금 벗어나 있으면 이때만 몸을 가장 가까운 허용 지점으로 옮깁니다.
        EnsureAgentAtBody(true);

        if (!navMeshAgent.isOnNavMesh)
        {
            return;
        }

        navMeshAgent.ResetPath();
        navMeshAgent.isStopped = true;
        SynchronizeAgentPosition();
    }

    private void SynchronizeAgentPosition()
    {
        if (navMeshAgent != null &&
            navMeshAgent.enabled &&
            navMeshAgent.isOnNavMesh)
        {
            navMeshAgent.nextPosition = transform.position;
        }
    }

    /// <summary>
    /// 경로를 계산하기 전에 에이전트가 몸의 위치에 있는지 확인하고, 벌어져 있으면 다시 붙입니다.
    /// allowBodyRecovery가 true이면 몸이 NavMesh 밖에 있을 때 가장 가까운 허용 NavMesh로 몸을 옮겨 복구합니다.
    /// 문턱을 건너는 도중에는 몸이 잠시 NavMesh 밖에 있으므로, 몸을 옮기는 복구는 스폰 시점에만 사용합니다.
    /// </summary>
    private void EnsureAgentAtBody(bool allowBodyRecovery = false)
    {
        if (navMeshAgent == null || !navMeshAgent.enabled)
        {
            return;
        }

        Vector3 bodyPosition = transform.position;
        if (navMeshAgent.isOnNavMesh &&
            GetHorizontalDistance(navMeshAgent.nextPosition, bodyPosition) <=
            AgentResyncTolerance)
        {
            return;
        }

        if (TryWarpAgentToNavMesh(
                bodyPosition,
                AgentResyncSampleDistance,
                out _) ||
            !allowBodyRecovery)
        {
            return;
        }

        if (!TryWarpAgentToNavMesh(
                bodyPosition,
                BodyRecoverySampleDistance,
                out Vector3 recoveredPosition))
        {
            return;
        }

        transform.position = recoveredPosition;
        Debug.LogWarning(
            $"{name}: 다닐 수 있는 NavMesh 밖에 있어 가장 가까운 지점 {recoveredPosition}(으)로 위치를 복구했습니다.",
            this);
    }

    /// <summary>
    /// 몸 근처에서 이 몬스터가 다닐 수 있는 영역의 NavMesh 지점을 찾아 에이전트를 그곳으로 옮깁니다.
    /// 영역 마스크로 먼저 찾은 정확한 지점으로 옮기므로 겹친 다른 표면에 붙지 않습니다.
    /// </summary>
    private bool TryWarpAgentToNavMesh(
        Vector3 bodyPosition,
        float sampleDistance,
        out Vector3 navMeshPosition)
    {
        navMeshPosition = default;
        if (navMeshAgent == null ||
            !navMeshAgent.enabled ||
            navigationPath == null ||
            !navigationPath.TryGetNavigablePosition(
                bodyPosition,
                sampleDistance,
                out navMeshPosition))
        {
            return false;
        }

        // Warp는 updatePosition이 꺼져 있어도 Transform까지 옮기므로, 에이전트만 옮기고 몸은 원래 위치로 되돌립니다.
        // 되돌리지 않으면 문턱 같은 곳에서 몸이 매 틱 뒤쪽 NavMesh 가장자리로 끌려가 제자리걸음을 합니다.
        Vector3 currentBodyPosition = transform.position;
        Quaternion currentBodyRotation = transform.rotation;
        bool warped = navMeshAgent.Warp(navMeshPosition);
        transform.SetPositionAndRotation(
            currentBodyPosition,
            currentBodyRotation);
        return warped;
    }

    /// <summary>
    /// 링크 구간 위의 위치에 해당하는 높이를 링크 시작점과 끝점 사이에서 보간합니다.
    /// </summary>
    private static float GetLinkHeight(
        Vector3 linkStart,
        Vector3 linkEnd,
        Vector3 position)
    {
        Vector3 segment = linkEnd - linkStart;
        segment.y = 0f;
        float segmentLengthSqr = segment.sqrMagnitude;
        if (segmentLengthSqr <= Mathf.Epsilon)
        {
            return linkEnd.y;
        }

        Vector3 offset = position - linkStart;
        offset.y = 0f;
        float progress = Mathf.Clamp01(
            Vector3.Dot(offset, segment) / segmentLengthSqr);
        return Mathf.Lerp(linkStart.y, linkEnd.y, progress);
    }

    private static float GetHorizontalDistance(Vector3 from, Vector3 to)
    {
        Vector3 offset = to - from;
        offset.y = 0f;
        return offset.magnitude;
    }
}

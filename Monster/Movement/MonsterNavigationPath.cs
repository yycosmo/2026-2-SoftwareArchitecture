using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// MonsterMotor가 사용하는 NavMesh 경로의 계산 결과와 진행 상태를 소유합니다.
/// </summary>
internal sealed class MonsterNavigationPath
{
    private const float CornerReachDistance = 0.001f;
    // 링크를 건너는 경로 코너는 NavMesh 위에 투영된 점이라 링크 끝선과 조금 어긋날 수 있습니다.
    private const float LinkEdgeTolerance = 0.25f;

    private readonly NavMeshAgent navMeshAgent;
    private readonly Transform ownerTransform;

    private NavMeshPath activePath;
    private NavMeshPath reachabilityPath;
    private NavMeshLink[] sceneLinks;
    private Vector3[] activeCorners;
    // linkSegments[i]는 코너 i-1에서 코너 i로 가는 구간이 NavMesh 표면으로 이어지지 않는 링크 구간인지 나타냅니다.
    private bool[] linkSegments;
    private Vector3 activeDestination;
    private int nextCornerIndex;
    private bool hasActiveDestination;

    public MonsterNavigationPath(
        NavMeshAgent navMeshAgent,
        Transform ownerTransform)
    {
        this.navMeshAgent = navMeshAgent;
        this.ownerTransform = ownerTransform;
    }

    public bool HasDestination => hasActiveDestination;

    /// <summary>
    /// 지금 진행 중인 구간이 문 NavMeshLink처럼 NavMesh 표면으로 이어지지 않는 구간인지 여부입니다.
    /// 이 구간에서는 에이전트가 표면을 따라 이동할 수 없으므로 몸만 직선으로 옮깁니다.
    /// </summary>
    public bool IsOnLinkSegment =>
        hasActiveDestination &&
        linkSegments != null &&
        nextCornerIndex > 0 &&
        nextCornerIndex < linkSegments.Length &&
        linkSegments[nextCornerIndex];

    /// <summary>
    /// 지금 구간이 끝나는 코너에서 링크 구간이 시작되는지, 즉 문을 건너려고 링크로 다가가는 중인지 여부입니다.
    /// </summary>
    public bool IsApproachingLinkSegment =>
        hasActiveDestination &&
        linkSegments != null &&
        nextCornerIndex + 1 < linkSegments.Length &&
        linkSegments[nextCornerIndex + 1];

    public bool Uses(NavMeshAgent candidate)
    {
        return navMeshAgent == candidate;
    }

    public bool TrySetDestination(Vector3 destination)
    {
        Clear();
        activePath ??= new NavMeshPath();
        if (navMeshAgent == null ||
            !navMeshAgent.CalculatePath(destination, activePath) ||
            activePath.status != NavMeshPathStatus.PathComplete)
        {
            return false;
        }

        Vector3[] pathCorners = activePath.corners;
        if (pathCorners == null || pathCorners.Length == 0)
        {
            return false;
        }

        activeCorners = pathCorners;
        linkSegments = DetectLinkSegments(pathCorners);
        activeDestination = pathCorners[pathCorners.Length - 1];
        hasActiveDestination = true;
        nextCornerIndex = 0;
        SkipReachedCorners(ownerTransform.position);
        return true;
    }

    /// <summary>
    /// 현재 진행 중인 구간의 시작 코너와 끝 코너를 반환합니다.
    /// </summary>
    public bool TryGetCurrentSegment(out Vector3 start, out Vector3 end)
    {
        start = default;
        end = default;
        if (activeCorners == null ||
            nextCornerIndex <= 0 ||
            nextCornerIndex >= activeCorners.Length)
        {
            return false;
        }

        start = activeCorners[nextCornerIndex - 1];
        end = activeCorners[nextCornerIndex];
        return true;
    }

    /// <summary>
    /// 연속한 두 코너가 씬에 있는 NavMeshLink의 시작선과 끝선 위에 놓이면 링크 구간으로 표시합니다.
    /// NavMesh.Raycast는 계단처럼 표면이 기울거나 층이 겹친 곳에서 이어진 구간도 막힘으로 보고하므로 쓰지 않습니다.
    /// </summary>
    private bool[] DetectLinkSegments(Vector3[] corners)
    {
        if (sceneLinks == null || sceneLinks.Length == 0)
        {
            sceneLinks = Object.FindObjectsByType<NavMeshLink>(FindObjectsSortMode.None);
        }

        bool[] segments = new bool[corners.Length];
        for (int index = 1; index < corners.Length; index++)
        {
            segments[index] = IsLinkSegment(corners[index - 1], corners[index]);
        }

        return segments;
    }

    private bool IsLinkSegment(Vector3 from, Vector3 to)
    {
        foreach (NavMeshLink link in sceneLinks)
        {
            if (link == null || link.agentTypeID != navMeshAgent.agentTypeID)
            {
                continue;
            }

            Vector3 start = GetLinkWorldPoint(link, link.startTransform, link.startPoint);
            Vector3 end = GetLinkWorldPoint(link, link.endTransform, link.endPoint);
            Vector3 direction = end - start;
            direction.y = 0f;
            if (direction.sqrMagnitude <= Mathf.Epsilon)
            {
                continue;
            }

            // 링크 끝선은 시작→끝 방향에 수직으로 폭만큼 뻗습니다.
            Vector3 right = Vector3.Cross(Vector3.up, direction.normalized);
            float halfWidth = link.width * 0.5f;
            if ((IsOnLinkEdge(from, start, right, halfWidth) &&
                 IsOnLinkEdge(to, end, right, halfWidth)) ||
                (link.bidirectional &&
                 IsOnLinkEdge(from, end, right, halfWidth) &&
                 IsOnLinkEdge(to, start, right, halfWidth)))
            {
                return true;
            }
        }

        return false;
    }

    private static Vector3 GetLinkWorldPoint(
        NavMeshLink link,
        Transform pointTransform,
        Vector3 localPoint)
    {
        // NavMeshLink는 스케일 없이 위치·회전만으로 로컬 점을 월드로 옮깁니다.
        return pointTransform != null
            ? pointTransform.position
            : link.transform.position + link.transform.rotation * localPoint;
    }

    private static bool IsOnLinkEdge(
        Vector3 point,
        Vector3 edgeCenter,
        Vector3 edgeRight,
        float halfWidth)
    {
        Vector3 offset = point - edgeCenter;
        offset.y = 0f;
        float along = Mathf.Clamp(Vector3.Dot(offset, edgeRight), -halfWidth, halfWidth);
        return HorizontalDistance(point, edgeCenter + edgeRight * along) <= LinkEdgeTolerance;
    }

    public bool TryGetCurrentCorner(out Vector3 corner)
    {
        if (activeCorners == null || nextCornerIndex >= activeCorners.Length)
        {
            corner = default;
            return false;
        }

        corner = activeCorners[nextCornerIndex];
        return true;
    }

    public void AdvanceCorner()
    {
        if (activeCorners != null && nextCornerIndex < activeCorners.Length)
        {
            nextCornerIndex++;
        }
    }

    public void SkipReachedCorners(Vector3 position)
    {
        // 높이는 NavMesh 표면에서 따로 받으므로 코너 도달은 수평 거리로 판단합니다.
        while (TryGetCurrentCorner(out Vector3 corner) &&
               HorizontalDistance(position, corner) <= CornerReachDistance)
        {
            position = corner;
            nextCornerIndex++;
        }
    }

    public bool TryGetReachableDestination(
        Vector3 samplePosition,
        float sampleDistance,
        out Vector3 destination,
        out float pathDistance)
    {
        destination = default;
        pathDistance = 0f;
        reachabilityPath ??= new NavMeshPath();
        if (!TryGetNavigablePosition(
                samplePosition,
                sampleDistance,
                out destination) ||
            !navMeshAgent.CalculatePath(destination, reachabilityPath) ||
            reachabilityPath.status != NavMeshPathStatus.PathComplete)
        {
            destination = default;
            return false;
        }

        Vector3[] pathCorners = reachabilityPath.corners;
        if (pathCorners == null || pathCorners.Length == 0)
        {
            destination = default;
            return false;
        }

        pathDistance = CalculatePathDistance(
            ownerTransform.position,
            pathCorners,
            0);
        return true;
    }

    /// <summary>
    /// 대상까지 길이 끊겨 있어도 걸어갈 수 있는 곳 중 대상에 가장 가까운 지점을 구합니다.
    /// 대상에 가장 가까운 NavMesh 지점까지 경로를 계산해, 끝까지 가지 못하는 부분 경로면 그 끝을 씁니다.
    /// </summary>
    public bool TryGetClosestReachableDestination(
        Vector3 targetPosition,
        out Vector3 destination)
    {
        destination = default;
        reachabilityPath ??= new NavMeshPath();
        // 몸이 NavMesh 위에 서 있으므로 몸까지의 거리에 에이전트 높이를 더한 반경 안에는 NavMesh가 반드시 있습니다.
        float sampleDistance =
            Vector3.Distance(ownerTransform.position, targetPosition) + navMeshAgent.height;
        if (!TryGetNavigablePosition(
                targetPosition,
                sampleDistance,
                out Vector3 nearestNavMeshPosition) ||
            !navMeshAgent.CalculatePath(nearestNavMeshPosition, reachabilityPath) ||
            reachabilityPath.status == NavMeshPathStatus.PathInvalid)
        {
            return false;
        }

        Vector3[] pathCorners = reachabilityPath.corners;
        if (pathCorners == null || pathCorners.Length == 0)
        {
            return false;
        }

        destination = pathCorners[pathCorners.Length - 1];
        return true;
    }

    public bool TryGetNavigablePosition(
        Vector3 samplePosition,
        float sampleDistance,
        out Vector3 destination)
    {
        destination = default;
        if (navMeshAgent == null || navMeshAgent.areaMask == 0)
        {
            return false;
        }

        NavMeshQueryFilter queryFilter = new()
        {
            agentTypeID = navMeshAgent.agentTypeID,
            areaMask = navMeshAgent.areaMask
        };
        if (!NavMesh.SamplePosition(
                samplePosition,
                out NavMeshHit hit,
                Mathf.Max(0f, sampleDistance),
                queryFilter))
        {
            return false;
        }

        destination = hit.position;
        return true;
    }

    public bool HasReachedDestination(
        Vector3 currentPosition,
        float reachDistance,
        float stoppingDistance)
    {
        if (!hasActiveDestination)
        {
            return false;
        }

        float validDistance = Mathf.Max(
            Mathf.Max(0f, reachDistance),
            stoppingDistance);
        return GetRemainingDistance(currentPosition) <= validDistance;
    }

    public void Clear()
    {
        activeCorners = null;
        linkSegments = null;
        activeDestination = default;
        nextCornerIndex = 0;
        hasActiveDestination = false;
        activePath?.ClearCorners();
    }

    public float GetRemainingDistance(Vector3 currentPosition)
    {
        if (!TryGetCurrentCorner(out _))
        {
            return HorizontalDistance(currentPosition, activeDestination);
        }

        return CalculatePathDistance(
            currentPosition,
            activeCorners,
            nextCornerIndex);
    }

    /// <summary>
    /// 몸에서 첫 코너까지는 수평 거리로 잽니다. 몸의 높이가 NavMesh와 어긋나도 도달 판정이 막히지 않게 하기 위해서입니다.
    /// 코너끼리는 NavMesh 위 점이므로 3D 거리로 실제 경로 길이를 더합니다.
    /// </summary>
    private static float CalculatePathDistance(
        Vector3 currentPosition,
        Vector3[] pathCorners,
        int firstCornerIndex)
    {
        float pathDistance = HorizontalDistance(
            currentPosition,
            pathCorners[firstCornerIndex]);
        for (int cornerIndex = firstCornerIndex;
             cornerIndex < pathCorners.Length - 1;
             cornerIndex++)
        {
            pathDistance += Vector3.Distance(
                pathCorners[cornerIndex],
                pathCorners[cornerIndex + 1]);
        }

        return pathDistance;
    }

    private static float HorizontalDistance(Vector3 from, Vector3 to)
    {
        Vector3 offset = to - from;
        offset.y = 0f;
        return offset.magnitude;
    }
}

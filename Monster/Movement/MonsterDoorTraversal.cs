using UnityEngine;

/// <summary>
/// 몬스터 이동 선분이 통과할 수 없는 문턱을 향하면 대기 거리에서 이동을 멈추고,
/// 정책이 허용하면 문 열기를 요청합니다. MonsterMotor가 소유하는 일반 C# 클래스로,
/// 문은 IDoorway 계약과 DoorwayRegistry를 통해서만 알고 몬스터 AI는 이 클래스를 모릅니다.
/// </summary>
internal sealed class MonsterDoorTraversal
{
    private const float LookAheadDistance = 3f;
    private const float OpenRequestCooldown = 0.5f;

    private readonly Transform ownerTransform;
    private readonly float bodyRadius;

    private MonsterDoorPolicy policy = MonsterDoorPolicy.None;
    private float minimumHoldDistance;
    private float requestCooldown;

    public MonsterDoorTraversal(Transform ownerTransform, float bodyRadius)
    {
        this.ownerTransform = ownerTransform;
        this.bodyRadius = Mathf.Max(0f, bodyRadius);
    }

    /// <summary>이번 이동 계산에서 통과 불가 문턱 때문에 이동이 줄었는지 여부입니다.</summary>
    public bool IsBlocked { get; private set; }

    /// <summary>이동을 막은 문입니다. IsBlocked가 false면 null입니다.</summary>
    public IDoorway BlockingDoorway { get; private set; }

    /// <summary>막은 문을 이 몬스터가 열 수 있는지 여부입니다.</summary>
    public bool CanOpenBlockingDoorway =>
        IsBlocked &&
        policy == MonsterDoorPolicy.OpenDoors &&
        BlockingDoorway != null &&
        BlockingDoorway.CanRequestOpen;

    public bool Uses(Transform candidate)
    {
        return ownerTransform == candidate;
    }

    /// <param name="holdDistance">문마다 정한 대기 거리보다 멀리 서야 하는 몬스터용 최소 대기 거리입니다. 0이면 문 값을 씁니다.</param>
    public void Configure(MonsterDoorPolicy doorPolicy, float holdDistance)
    {
        policy = doorPolicy;
        minimumHoldDistance = Mathf.Max(0f, holdDistance);
    }

    public void Reset()
    {
        IsBlocked = false;
        BlockingDoorway = null;
    }

    /// <summary>
    /// 이동 시뮬레이션 한 번마다 호출해 열기 요청 쿨다운을 진행합니다.
    /// </summary>
    public void Tick(float deltaTime)
    {
        requestCooldown = Mathf.Max(
            0f,
            requestCooldown - Mathf.Max(0f, deltaTime));
    }

    /// <summary>
    /// origin에서 direction으로 requestedDistance만큼 가려는 이동을 문턱 기준으로 제한한 거리를 돌려줍니다.
    /// 통과 불가 문턱을 향하면 대기 거리까지만 허용하고, 열 수 있는 정책이면 쿨다운마다 열기를 요청합니다.
    /// </summary>
    public float GetAllowedStepDistance(
        Vector3 origin,
        Vector3 direction,
        float requestedDistance)
    {
        IsBlocked = false;
        BlockingDoorway = null;

        if (policy == MonsterDoorPolicy.None ||
            requestedDistance <= Mathf.Epsilon)
        {
            return requestedDistance;
        }

        float allowedDistance = requestedDistance;
        float lookAheadSqr = LookAheadDistance * LookAheadDistance;
        var doorways = DoorwayRegistry.Doorways;
        for (int index = 0; index < doorways.Count; index++)
        {
            IDoorway doorway = doorways[index];
            if (!DoorwayRegistry.IsAlive(doorway) ||
                doorway.IsPassable ||
                (doorway.Center - origin).sqrMagnitude > lookAheadSqr)
            {
                continue;
            }

            if (!TryGetHoldDistance(
                    doorway,
                    origin,
                    direction,
                    requestedDistance,
                    out float holdStepDistance) ||
                holdStepDistance >= allowedDistance)
            {
                continue;
            }

            allowedDistance = holdStepDistance;
            IsBlocked = true;
            BlockingDoorway = doorway;
        }

        if (IsBlocked)
        {
            TryRequestOpenBlockingDoorway(origin);
        }

        return allowedDistance;
    }

    private bool TryGetHoldDistance(
        IDoorway doorway,
        Vector3 origin,
        Vector3 direction,
        float requestedDistance,
        out float holdStepDistance)
    {
        holdStepDistance = requestedDistance;

        Vector3 normal = doorway.Normal;
        normal.y = 0f;
        if (normal.sqrMagnitude <= Mathf.Epsilon)
        {
            return false;
        }

        normal.Normalize();
        Vector3 toOrigin = origin - doorway.Center;
        float signedDistance = Vector3.Dot(toOrigin, normal);
        float side = signedDistance >= 0f ? 1f : -1f;

        // 평면을 향해 다가가는 성분만 고려합니다. 멀어지거나 평행하면 막지 않습니다.
        float approachSpeed = -side * Vector3.Dot(direction, normal);
        if (approachSpeed <= Mathf.Epsilon)
        {
            return false;
        }

        // 이동 선분의 양 끝이 모두 문 폭 바깥이면 문턱을 지나지 않습니다.
        Vector3 right = Vector3.Cross(Vector3.up, normal);
        float lateralLimit = doorway.HalfWidth + bodyRadius;
        float startLateral = Mathf.Abs(Vector3.Dot(toOrigin, right));
        Vector3 toEnd = toOrigin + direction * requestedDistance;
        float endLateral = Mathf.Abs(Vector3.Dot(toEnd, right));
        if (startLateral > lateralLimit && endLateral > lateralLimit)
        {
            return false;
        }

        float distanceToPlane = Mathf.Abs(signedDistance);
        float remainingToHold = distanceToPlane -
                                Mathf.Max(doorway.HoldDistance, minimumHoldDistance);
        holdStepDistance = Mathf.Max(0f, remainingToHold / approachSpeed);
        return true;
    }

    private void TryRequestOpenBlockingDoorway(Vector3 origin)
    {
        if (!CanOpenBlockingDoorway || requestCooldown > 0f)
        {
            return;
        }

        BlockingDoorway.TryRequestOpen(origin);
        requestCooldown = OpenRequestCooldown;
    }
}

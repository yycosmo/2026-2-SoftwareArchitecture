using Fusion;
using UnityEngine;

/// <summary>
/// 몬스터가 네트워크 틱에서 이동할 때 살아 있는 플레이어를 밀고 통과하지 않도록
/// 허용 가능한 이동 거리를 계산합니다.
/// 플레이어 CharacterController는 반지름 바깥 스킨 폭 안에 들어온 콜라이더를 피해 다음 Move 때 스스로 비켜나므로,
/// 플레이어 몸은 반지름 + 스킨 폭으로 보고 그 바깥에서 멈춥니다.
/// </summary>
internal sealed class MonsterPlayerCollisionResolver
{
    private const float PlayerCollisionSkin = 0.01f;
    // 걸음 끝 주변에서 플레이어 후보를 찾는 여유입니다. 플레이어 스킨 폭보다 넉넉하면 결과가 같습니다.
    private const float PlayerSearchMargin = 0.5f;
    // 몬스터를 막아 세운 플레이어가 그 거리에서 이만큼 더 떨어지면 비켜선 것으로 봅니다.
    private const float BlockReleaseTolerance = 0.1f;
    private const int InitialPlayerOverlapBufferSize = 8;

    private readonly Transform ownerTransform;
    private readonly CapsuleCollider bodyCollider;
    private Collider[] playerOverlaps =
        new Collider[InitialPlayerOverlapBufferSize];

    public MonsterPlayerCollisionResolver(
        Transform ownerTransform,
        CapsuleCollider bodyCollider)
    {
        this.ownerTransform = ownerTransform;
        this.bodyCollider = bodyCollider;
    }

    public bool Uses(CapsuleCollider candidate)
    {
        return bodyCollider == candidate;
    }

    /// <param name="blockingPlayer">걸음을 가장 짧게 줄인 플레이어입니다. 줄이지 않았으면 null입니다.</param>
    public float GetSafeStepDistance(
        Vector3 originPosition,
        Vector3 direction,
        float requestedDistance,
        out NetworkObject blockingPlayer)
    {
        blockingPlayer = null;
        if (bodyCollider == null ||
            !bodyCollider.enabled ||
            requestedDistance <= Mathf.Epsilon)
        {
            return requestedDistance;
        }

        GetBodyCapsule(
            originPosition,
            out Vector3 firstPoint,
            out Vector3 secondPoint,
            out float radius);
        Vector3 flatDirection = direction;
        flatDirection.y = 0f;
        if (flatDirection.sqrMagnitude <= Mathf.Epsilon)
        {
            return requestedDistance;
        }

        flatDirection.Normalize();
        int overlapCount = OverlapPlayerCandidates(
            firstPoint,
            secondPoint,
            radius + requestedDistance + PlayerSearchMargin);

        float safeDistance = requestedDistance;
        for (int overlapIndex = 0; overlapIndex < overlapCount; overlapIndex++)
        {
            if (!IsBlockingPlayerCollider(
                    playerOverlaps[overlapIndex],
                    out CharacterController controller,
                    out PlayerStatus playerStatus) ||
                !TryGetPlayerClearance(
                    controller,
                    firstPoint,
                    secondPoint,
                    radius,
                    out Vector3 offset,
                    out float clearance))
            {
                continue;
            }

            float allowedDistance = GetDistanceUntilClearance(offset, flatDirection, clearance);
            if (allowedDistance < safeDistance)
            {
                safeDistance = allowedDistance;
                blockingPlayer = playerStatus.Object;
            }
        }

        return safeDistance;
    }

    /// <summary>
    /// 이 플레이어가 몬스터를 막아 세운 거리 안에 아직 서 있는지 알려줍니다. 막은 거리에서 BlockReleaseTolerance보다 더 떨어지면 비켜선 것으로 봅니다.
    /// </summary>
    public bool IsWithinBlockingClearance(NetworkObject player)
    {
        if (bodyCollider == null ||
            !bodyCollider.enabled ||
            player == null ||
            !player.TryGetComponent(out CharacterController controller))
        {
            return false;
        }

        GetBodyCapsule(
            ownerTransform.position,
            out Vector3 firstPoint,
            out Vector3 secondPoint,
            out float radius);
        return TryGetPlayerClearance(
                   controller,
                   firstPoint,
                   secondPoint,
                   radius,
                   out Vector3 offset,
                   out float clearance) &&
               offset.magnitude <= clearance + BlockReleaseTolerance;
    }

    // 플레이어 쪽으로 나아갈 때 두 몸 중심 사이 수평 거리가 clearance가 되는 순간까지의 이동 거리입니다.
    // 플레이어 쪽으로 가지 않거나 옆으로 스쳐 지나가면 제한하지 않습니다.
    private static float GetDistanceUntilClearance(
        Vector3 offset,
        Vector3 flatDirection,
        float clearance)
    {
        float approach = Vector3.Dot(flatDirection, offset);
        if (approach <= 0f)
        {
            return float.PositiveInfinity;
        }

        float excess = offset.sqrMagnitude - clearance * clearance;
        if (excess <= 0f)
        {
            return 0f;
        }

        float discriminant = approach * approach - excess;
        if (discriminant <= 0f)
        {
            return float.PositiveInfinity;
        }

        return Mathf.Max(0f, approach - Mathf.Sqrt(discriminant));
    }

    // 플레이어 몸 중심까지의 수평 오프셋과, 두 몸이 닿지 않아야 할 중심 사이 수평 거리(몬스터 반지름 + 플레이어 반지름 + 스킨 폭)를 구합니다.
    // 높이 구간이 겹치지 않는(다른 층에 있는) 플레이어는 false입니다.
    private bool TryGetPlayerClearance(
        CharacterController controller,
        Vector3 firstPoint,
        Vector3 secondPoint,
        float radius,
        out Vector3 offset,
        out float clearance)
    {
        Transform playerTransform = controller.transform;
        Vector3 scale = playerTransform.lossyScale;
        float playerRadius = controller.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
        float playerHalfHeight = Mathf.Max(controller.height * Mathf.Abs(scale.y) * 0.5f, playerRadius);
        Vector3 playerCenter = playerTransform.TransformPoint(controller.center);

        float bodyBottom = Mathf.Min(firstPoint.y, secondPoint.y) - radius;
        float bodyTop = Mathf.Max(firstPoint.y, secondPoint.y) + radius;
        offset = playerCenter - (firstPoint + secondPoint) * 0.5f;
        offset.y = 0f;
        clearance = radius + playerRadius + controller.skinWidth + PlayerCollisionSkin;
        return playerCenter.y - playerHalfHeight < bodyTop &&
               playerCenter.y + playerHalfHeight > bodyBottom;
    }

    private int OverlapPlayerCandidates(
        Vector3 firstPoint,
        Vector3 secondPoint,
        float searchRadius)
    {
        while (true)
        {
            int overlapCount = Physics.OverlapCapsuleNonAlloc(
                firstPoint,
                secondPoint,
                searchRadius,
                playerOverlaps,
                Physics.AllLayers,
                QueryTriggerInteraction.Ignore);
            if (overlapCount < playerOverlaps.Length)
            {
                return overlapCount;
            }

            System.Array.Resize(
                ref playerOverlaps,
                playerOverlaps.Length * 2);
        }
    }

    private bool IsBlockingPlayerCollider(
        Collider hitCollider,
        out CharacterController controller,
        out PlayerStatus playerStatus)
    {
        controller = null;
        playerStatus = null;
        if (hitCollider == null ||
            hitCollider.transform.IsChildOf(ownerTransform) ||
            Physics.GetIgnoreCollision(bodyCollider, hitCollider))
        {
            return false;
        }

        if (hitCollider is not CharacterController characterController)
        {
            return false;
        }

        playerStatus = hitCollider.GetComponentInParent<PlayerStatus>();
        if (playerStatus == null || !playerStatus.IsAlive)
        {
            return false;
        }

        controller = characterController;
        return true;
    }

    private void GetBodyCapsule(
        Vector3 originPosition,
        out Vector3 firstPoint,
        out Vector3 secondPoint,
        out float radius)
    {
        Vector3 absoluteScale = new(
            Mathf.Abs(ownerTransform.lossyScale.x),
            Mathf.Abs(ownerTransform.lossyScale.y),
            Mathf.Abs(ownerTransform.lossyScale.z));
        Vector3 localAxis;
        float heightScale;
        float radiusScale;

        switch (bodyCollider.direction)
        {
            case 0:
                localAxis = Vector3.right;
                heightScale = absoluteScale.x;
                radiusScale = Mathf.Max(absoluteScale.y, absoluteScale.z);
                break;
            case 2:
                localAxis = Vector3.forward;
                heightScale = absoluteScale.z;
                radiusScale = Mathf.Max(absoluteScale.x, absoluteScale.y);
                break;
            default:
                localAxis = Vector3.up;
                heightScale = absoluteScale.y;
                radiusScale = Mathf.Max(absoluteScale.x, absoluteScale.z);
                break;
        }

        radius = bodyCollider.radius * radiusScale;
        float height = Mathf.Max(
            bodyCollider.height * heightScale,
            radius * 2f);
        float halfSegment = Mathf.Max(0f, height * 0.5f - radius);
        Vector3 worldAxis =
            ownerTransform.TransformDirection(localAxis).normalized;
        Vector3 center =
            ownerTransform.TransformPoint(bodyCollider.center) +
            (originPosition - ownerTransform.position);
        firstPoint = center + worldAxis * halfSegment;
        secondPoint = center - worldAxis * halfSegment;
    }
}

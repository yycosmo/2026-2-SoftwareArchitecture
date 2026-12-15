using Fusion;
using UnityEngine;

/// <summary>
/// 시선이 상호작용 대상 Collider를 향하는지 판정합니다.
/// 클라이언트의 대상 탐색과 서버의 요청 검증이 같은 규칙을 쓰도록 함께 사용합니다.
/// </summary>
internal static class InteractionGazeUtility
{
    // 시선이 빗나간 거리 1m를 시선 거리 몇 m만큼 불리하게 볼지 정합니다.
    private const float MissScoreWeight = 4f;
    private const float InsideToleranceSqr = 0.0001f * 0.0001f;

    // 대상이 놓인 바닥이나 맞닿은 벽을 차폐물로 오인하지 않도록 조준 지점 앞에서 검사를 멈추는 거리입니다.
    private const float ObstructionSkin = 0.05f;

    /// <summary>
    /// 시선이 대상 Collider에 닿거나 보정 반경 안으로 스치고, 그 사이를 막는 것이 없는지 확인합니다.
    /// </summary>
    /// <param name="viewRay">눈 위치와 시선 방향입니다.</param>
    /// <param name="targetCollider">판정할 대상 Collider입니다.</param>
    /// <param name="maximumDistance">눈 위치에서 대상을 고를 수 있는 최대 거리입니다.</param>
    /// <param name="assistRadius">시선이 빗나가도 선택으로 인정하는 반경입니다.</param>
    /// <param name="obstructionMask">눈과 대상 사이를 막는 물리 레이어입니다.</param>
    /// <param name="score">작을수록 우선하는 선택 점수입니다.</param>
    /// <param name="isDirectHit">시선이 Collider에 직접 닿았으면 true, 보정 반경으로 인정됐으면 false입니다.</param>
    public static bool TryEvaluate(
        Ray viewRay,
        Collider targetCollider,
        float maximumDistance,
        float assistRadius,
        LayerMask obstructionMask,
        out float score,
        out bool isDirectHit)
    {
        score = Mathf.Infinity;
        isDirectHit = false;
        if (targetCollider == null ||
            !targetCollider.enabled ||
            !targetCollider.gameObject.activeInHierarchy)
        {
            return false;
        }

        // 눈이 Collider 안에 있으면 어디를 보는지 판정할 수 없으므로 고르지 않습니다.
        // 상호작용 Collider는 눈이 들어갈 수 없는 크기로 맞춥니다.
        Vector3 closestToEye = GetClosestPoint(targetCollider, viewRay.origin);
        if ((closestToEye - viewRay.origin).sqrMagnitude <= InsideToleranceSqr)
        {
            return false;
        }

        float validDistance = Mathf.Max(0f, maximumDistance);
        Vector3 aimPoint;
        if (targetCollider.Raycast(viewRay, out RaycastHit hit, validDistance))
        {
            score = hit.distance;
            aimPoint = hit.point;
            isDirectHit = true;
        }
        else
        {
            if (assistRadius <= 0f)
            {
                return false;
            }

            // 시선이 빗나간 경우 시선과 Collider가 가장 가까워지는 지점을 근사해 보정 반경 안인지 확인합니다.
            float rayDistance = GetClampedRayDistance(
                viewRay,
                targetCollider.bounds.center,
                validDistance);
            Vector3 colliderPoint = GetClosestPoint(
                targetCollider,
                viewRay.GetPoint(rayDistance));
            rayDistance = GetClampedRayDistance(
                viewRay,
                colliderPoint,
                validDistance);
            Vector3 rayPoint = viewRay.GetPoint(rayDistance);
            colliderPoint = GetClosestPoint(targetCollider, rayPoint);

            // 보정 반경은 옆으로 빗나간 조준만 허용합니다. 최대 거리 너머나 눈 뒤의 대상까지 닿게 하지 않습니다.
            float alongRay = Vector3.Dot(
                colliderPoint - viewRay.origin,
                viewRay.direction);
            float missDistance = Vector3.Distance(rayPoint, colliderPoint);
            if (alongRay < 0f ||
                alongRay > validDistance ||
                missDistance > assistRadius)
            {
                return false;
            }

            score = rayDistance + missDistance * MissScoreWeight;
            aimPoint = colliderPoint;
        }

        if (IsObstructed(
                viewRay.origin,
                aimPoint,
                targetCollider,
                obstructionMask))
        {
            score = Mathf.Infinity;
            isDirectHit = false;
            return false;
        }

        return true;
    }

    private static bool IsObstructed(
        Vector3 viewOrigin,
        Vector3 aimPoint,
        Collider targetCollider,
        LayerMask obstructionMask)
    {
        Vector3 offset = aimPoint - viewOrigin;
        float distance = offset.magnitude - ObstructionSkin;
        if (obstructionMask.value == 0 ||
            distance <= 0f ||
            !Physics.Raycast(
                viewOrigin,
                offset.normalized,
                out RaycastHit hit,
                distance,
                obstructionMask,
                QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        // 대상 자신의 몸체 Collider는 차폐물이 아닙니다.
        NetworkObject targetObject =
            targetCollider.GetComponentInParent<NetworkObject>();
        Transform targetRoot = targetObject != null
            ? targetObject.transform
            : targetCollider.transform;
        return !hit.collider.transform.IsChildOf(targetRoot);
    }

    private static float GetClampedRayDistance(
        Ray viewRay,
        Vector3 point,
        float maximumDistance)
    {
        return Mathf.Clamp(
            Vector3.Dot(point - viewRay.origin, viewRay.direction),
            0f,
            maximumDistance);
    }

    private static Vector3 GetClosestPoint(Collider targetCollider, Vector3 point)
    {
        // 볼록하지 않은 MeshCollider는 ClosestPoint를 지원하지 않아 경계 상자로 대신합니다.
        if (targetCollider is MeshCollider meshCollider && !meshCollider.convex)
        {
            return targetCollider.bounds.ClosestPoint(point);
        }

        return targetCollider.ClosestPoint(point);
    }
}

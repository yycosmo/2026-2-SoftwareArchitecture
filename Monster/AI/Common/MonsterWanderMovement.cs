using Fusion;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 배회 상태를 사용하는 몬스터의 목적지 샘플링을 담당합니다.
/// 최대 배회 거리가 있으면 현재 위치 주변에서, 없으면 NavMesh를 삼각형
/// 단위로 면적 가중 샘플링해 무작위 목적지를 고릅니다. 배회 영역이 정해져
/// 있으면 그 밖의 후보는 버립니다. 목적지 도착 후 대기 시간을 관리합니다. NetworkBehaviour가 아닌 일반 C# 클래스로,
/// 각 몬스터 AI가 인스턴스를 만들어 위임하는 방식으로 씁니다.
/// </summary>
public sealed class MonsterWanderMovement
{
    private const int WanderCandidateAttempts = 16;
    private const float WanderNavMeshSampleDistance = 1f;
    private const float WanderRetryDelay = 1f;
    private const float MinimumTriangleArea = 0.0001f;

    private readonly MonoBehaviour owner;
    private readonly MonsterMotor motor;
    private readonly float wanderPointReachDistance;
    private readonly float wanderMinimumDistance;
    private readonly float wanderMaximumDistance;
    private readonly float wanderWaitMinDuration;
    private readonly float wanderWaitMaxDuration;

    private readonly System.Collections.Generic.List<int> patrolTriangleIndices = new();
    private readonly System.Collections.Generic.List<float> patrolTriangleCumulativeAreas = new();
    private NavMeshTriangulation patrolTriangulation;
    private float totalPatrolTriangleArea;
    private Vector3 wanderDestination;
    private bool hasWanderDestination;
    private TickTimer wanderWaitTimer;
    private bool warnedMissingWanderDestination;
    private System.Func<Vector3, bool> patrolArea;

    public MonsterWanderMovement(
        MonoBehaviour owner,
        MonsterMotor motor,
        float wanderPointReachDistance,
        float wanderMinimumDistance,
        float wanderMaximumDistance,
        float wanderWaitMinDuration,
        float wanderWaitMaxDuration)
    {
        this.owner = owner;
        this.motor = motor;
        this.wanderPointReachDistance = wanderPointReachDistance;
        this.wanderMinimumDistance = wanderMinimumDistance;
        this.wanderMaximumDistance = wanderMaximumDistance;
        this.wanderWaitMinDuration = wanderWaitMinDuration;
        this.wanderWaitMaxDuration = wanderWaitMaxDuration;
    }

    public Vector3 Destination => wanderDestination;

    public float ReachDistance => wanderPointReachDistance;

    /// <summary>
    /// 배회 목적지를 이 영역 안에서만 고르게 합니다. null이면 제한하지 않습니다.
    /// </summary>
    public void SetPatrolArea(System.Func<Vector3, bool> contains)
    {
        patrolArea = contains;
    }

    public bool RefreshPatrolTriangles()
    {
        patrolTriangleIndices.Clear();
        patrolTriangleCumulativeAreas.Clear();
        totalPatrolTriangleArea = 0f;

        if (motor == null || motor.AreaMask == 0)
        {
            patrolTriangulation = default;
            return false;
        }

        if (wanderMaximumDistance > 0f)
        {
            patrolTriangulation = default;
            return true;
        }

        patrolTriangulation = NavMesh.CalculateTriangulation();
        int triangleCount = Mathf.Min(
            patrolTriangulation.indices.Length / 3,
            patrolTriangulation.areas.Length);
        for (int triangleIndex = 0;
             triangleIndex < triangleCount;
             triangleIndex++)
        {
            int areaIndex = patrolTriangulation.areas[triangleIndex];
            if (areaIndex < 0 || areaIndex >= 32 ||
                (motor.AreaMask & (1 << areaIndex)) == 0)
            {
                continue;
            }

            int indexOffset = triangleIndex * 3;
            Vector3 pointA = patrolTriangulation.vertices[
                patrolTriangulation.indices[indexOffset]];
            Vector3 pointB = patrolTriangulation.vertices[
                patrolTriangulation.indices[indexOffset + 1]];
            Vector3 pointC = patrolTriangulation.vertices[
                patrolTriangulation.indices[indexOffset + 2]];
            float triangleArea =
                Vector3.Cross(pointB - pointA, pointC - pointA).magnitude * 0.5f;
            if (triangleArea <= MinimumTriangleArea)
            {
                continue;
            }

            totalPatrolTriangleArea += triangleArea;
            patrolTriangleIndices.Add(triangleIndex);
            patrolTriangleCumulativeAreas.Add(totalPatrolTriangleArea);
        }

        return patrolTriangleIndices.Count > 0;
    }

    /// <summary>
    /// 현재 목적지가 유효하지 않으면 새 배회 목적지를 확보합니다.
    /// 실패하면 재시도 대기를 시작하고 false를 반환합니다.
    /// </summary>
    public bool TryEnsureDestination(NetworkRunner runner, Vector3 currentPosition)
    {
        if (hasWanderDestination && !motor.HasDestination)
        {
            hasWanderDestination = false;
        }

        if (hasWanderDestination)
        {
            return true;
        }

        if (TrySelectWanderDestination(currentPosition))
        {
            return true;
        }

        StartWait(runner, WanderRetryDelay);
        WarnMissingWanderDestination();
        return false;
    }

    /// <summary>
    /// 대기 타이머가 진행 중이면 true를 반환합니다(만료 시 내부에서 정리).
    /// </summary>
    public bool IsWaiting(NetworkRunner runner)
    {
        if (!wanderWaitTimer.IsRunning)
        {
            return false;
        }

        if (!wanderWaitTimer.Expired(runner))
        {
            return true;
        }

        wanderWaitTimer = TickTimer.None;
        return false;
    }

    public void StartWait(NetworkRunner runner, float duration)
    {
        hasWanderDestination = false;
        wanderWaitTimer = duration > 0f
            ? TickTimer.CreateFromSeconds(runner, duration)
            : TickTimer.None;
    }

    public void StartRandomWait(NetworkRunner runner)
    {
        StartWait(
            runner,
            UnityEngine.Random.Range(wanderWaitMinDuration, wanderWaitMaxDuration));
    }

    public void Reset()
    {
        hasWanderDestination = false;
        wanderWaitTimer = TickTimer.None;
    }

    private bool TrySelectWanderDestination(Vector3 currentPosition)
    {
        if (motor == null ||
            (wanderMaximumDistance <= 0f &&
             patrolTriangleIndices.Count == 0 &&
             !RefreshPatrolTriangles()))
        {
            return false;
        }

        for (int attempt = 0; attempt < WanderCandidateAttempts; attempt++)
        {
            if (!TryGetPatrolSample(
                    currentPosition,
                    out Vector3 samplePosition) ||
                !motor.TryGetReachableDestination(
                    samplePosition,
                    WanderNavMeshSampleDistance,
                    out Vector3 candidate,
                    out float pathDistance) ||
                (patrolArea != null && !patrolArea(candidate)))
            {
                continue;
            }

            Vector3 flatOffset = candidate - currentPosition;
            flatOffset.y = 0f;
            // 최대 경로 거리를 사용하지 않는 기존 몬스터는 종전의
            // 수평 직선거리 기준을 유지합니다.
            float candidateDistance = wanderMaximumDistance > 0f
                ? pathDistance
                : flatOffset.magnitude;
            if (candidateDistance < wanderMinimumDistance ||
                (wanderMaximumDistance > 0f &&
                 candidateDistance > wanderMaximumDistance))
            {
                continue;
            }

            if (!motor.TrySetDestination(candidate))
            {
                continue;
            }

            wanderDestination = candidate;
            hasWanderDestination = true;
            return true;
        }

        if (wanderMaximumDistance <= 0f)
        {
            RefreshPatrolTriangles();
        }

        return false;
    }

    private bool TryGetPatrolSample(
        Vector3 currentPosition,
        out Vector3 samplePosition)
    {
        return wanderMaximumDistance > 0f
            ? TryGetRandomLocalPatrolSample(
                currentPosition,
                out samplePosition)
            : TryGetRandomPatrolSample(out samplePosition);
    }

    private bool TryGetRandomLocalPatrolSample(
        Vector3 currentPosition,
        out Vector3 samplePosition)
    {
        float minimumRadius = Mathf.Max(0f, wanderMinimumDistance);
        float maximumRadius = Mathf.Max(
            minimumRadius,
            wanderMaximumDistance);
        float radius = Mathf.Sqrt(UnityEngine.Random.Range(
            minimumRadius * minimumRadius,
            maximumRadius * maximumRadius));
        float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        samplePosition = currentPosition + new Vector3(
            Mathf.Cos(angle) * radius,
            0f,
            Mathf.Sin(angle) * radius);
        return true;
    }

    private bool TryGetRandomPatrolSample(out Vector3 samplePosition)
    {
        samplePosition = default;
        if (patrolTriangleIndices.Count == 0 ||
            totalPatrolTriangleArea <= 0f)
        {
            return false;
        }

        float randomArea = UnityEngine.Random.value * totalPatrolTriangleArea;
        int selectionIndex = 0;
        while (selectionIndex < patrolTriangleCumulativeAreas.Count - 1 &&
               randomArea > patrolTriangleCumulativeAreas[selectionIndex])
        {
            selectionIndex++;
        }

        int triangleIndex = patrolTriangleIndices[selectionIndex];
        int indexOffset = triangleIndex * 3;
        Vector3 pointA = patrolTriangulation.vertices[
            patrolTriangulation.indices[indexOffset]];
        Vector3 pointB = patrolTriangulation.vertices[
            patrolTriangulation.indices[indexOffset + 1]];
        Vector3 pointC = patrolTriangulation.vertices[
            patrolTriangulation.indices[indexOffset + 2]];
        samplePosition = GetRandomPointInTriangle(pointA, pointB, pointC);
        return true;
    }

    private static Vector3 GetRandomPointInTriangle(
        Vector3 pointA,
        Vector3 pointB,
        Vector3 pointC)
    {
        float root = Mathf.Sqrt(UnityEngine.Random.value);
        float edgeWeight = UnityEngine.Random.value;
        return (1f - root) * pointA +
               root * (1f - edgeWeight) * pointB +
               root * edgeWeight * pointC;
    }

    private void WarnMissingWanderDestination()
    {
        if (warnedMissingWanderDestination)
        {
            return;
        }

        warnedMissingWanderDestination = true;
        Debug.LogWarning(
            $"{owner.name}: 허용된 NavMesh 영역에서 도달 가능한 배회 목적지를 찾지 못했습니다.",
            owner);
    }
}

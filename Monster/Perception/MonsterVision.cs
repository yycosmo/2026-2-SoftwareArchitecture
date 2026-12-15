using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MonsterVision : MonoBehaviour
{
    private const int VisionArcSegments = 20;

    [Header("시야 연결")]
    [Tooltip("시야 검사를 시작할 눈 위치입니다. 비어 있으면 몬스터 위치를 사용합니다.")]
    [SerializeField] private Transform eyePoint;
    [Tooltip("벽처럼 몬스터의 시야를 가리는 레이어만 선택합니다.")]
    [SerializeField] private LayerMask visionObstacleMask;

    private float playerVisionHeight = 0.8f;
    private float visionRange = 10f;
    private float nightVisionRange = 10f;
    private float visionAngle = 100f;
    private float proximityRange = 3f;
    private IMonsterDefinitionSource definitionSource;

    /// <summary>
    /// 지금의 시야 거리입니다. 밤이 깊을수록 낮 값에서 밤 끝 값으로 늘어납니다.
    /// </summary>
    public float VisionRange =>
        Mathf.Lerp(visionRange, nightVisionRange, definitionSource?.NightProgress ?? 0f);

    private void Awake()
    {
        EnsureReferences();
        ApplyDefinition();
    }

    private void OnValidate()
    {
        EnsureReferences();
        ApplyDefinition();
    }

    private void EnsureReferences()
    {
        if (definitionSource == null)
        {
            definitionSource = GetComponent<IMonsterDefinitionSource>();
        }
    }

    private void ApplyDefinition()
    {
        MonsterVisionConfig config = definitionSource?.Definition?.Vision;
        if (config == null)
        {
            return;
        }

        playerVisionHeight = Mathf.Max(0f, config.PlayerVisionHeight);
        visionRange = Mathf.Max(0f, config.VisionRange);
        nightVisionRange = Mathf.Max(0f, config.NightVisionRange);
        visionAngle = Mathf.Clamp(config.VisionAngle, 0f, 360f);
        proximityRange = Mathf.Max(0f, config.ProximityRange);
    }

    public Vector3 GetPlayerVisionPosition(NetworkObject playerObject)
    {
        return playerObject.transform.position + Vector3.up * playerVisionHeight;
    }

    /// <summary>
    /// 정면 시야각 안이면 시야 거리까지, 시야각 밖(등 뒤·옆)이면 근접 거리까지 벽에 가리지 않은 플레이어를 봅니다.
    /// </summary>
    public bool CanSeePlayer(NetworkObject playerObject)
    {
        if (!PlayerTargetUtility.IsTargetable(playerObject))
        {
            return false;
        }

        Vector3 visionPosition = GetPlayerVisionPosition(playerObject);
        return CanSeePoint(visionPosition) ||
               HasLineOfSightToPoint(visionPosition, proximityRange);
    }

    public bool CanSeePoint(Vector3 targetPosition)
    {
        Vector3 origin = eyePoint != null ? eyePoint.position : transform.position;
        Vector3 toTarget = targetPosition - origin;
        Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        Vector3 flatDirection = Vector3.ProjectOnPlane(toTarget, Vector3.up).normalized;
        if (flatForward == Vector3.zero)
        {
            flatForward = Vector3.forward;
        }

        if (flatDirection != Vector3.zero &&
            Vector3.Angle(flatForward, flatDirection) > visionAngle * 0.5f)
        {
            return false;
        }

        return HasLineOfSightToPoint(targetPosition, VisionRange);
    }

    public bool HasLineOfSightToPlayer(NetworkObject playerObject, float range)
    {
        return PlayerTargetUtility.IsTargetable(playerObject) &&
               HasLineOfSightToPoint(GetPlayerVisionPosition(playerObject), range);
    }

    public bool HasLineOfSightToPoint(Vector3 targetPosition, float range)
    {
        Vector3 origin = eyePoint != null ? eyePoint.position : transform.position;
        Vector3 toTarget = targetPosition - origin;
        float validRange = Mathf.Max(0f, range);
        float sqrDistance = toTarget.sqrMagnitude;
        if (sqrDistance > validRange * validRange)
        {
            return false;
        }

        float distance = Mathf.Sqrt(sqrDistance);
        if (distance <= Mathf.Epsilon)
        {
            return true;
        }

        return !Physics.Raycast(
            origin,
            toTarget / distance,
            distance,
            visionObstacleMask,
            QueryTriggerInteraction.Ignore);
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 origin = eyePoint != null ? eyePoint.position : transform.position;
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        if (forward == Vector3.zero)
        {
            forward = Vector3.forward;
        }

        Gizmos.color = Color.yellow;
        Vector3 previousPoint =
            origin + Quaternion.AngleAxis(-visionAngle * 0.5f, Vector3.up) * forward * visionRange;
        Gizmos.DrawLine(origin, previousPoint);

        for (int i = 1; i <= VisionArcSegments; i++)
        {
            float angle = Mathf.Lerp(
                -visionAngle * 0.5f,
                visionAngle * 0.5f,
                i / (float)VisionArcSegments);
            Vector3 nextPoint =
                origin + Quaternion.AngleAxis(angle, Vector3.up) * forward * visionRange;
            Gizmos.DrawLine(previousPoint, nextPoint);
            previousPoint = nextPoint;
        }

        Gizmos.DrawLine(origin, previousPoint);

        // 시야각 밖에서도 플레이어를 알아채는 근접 거리입니다.
        previousPoint = origin + forward * proximityRange;
        for (int i = 1; i <= VisionArcSegments; i++)
        {
            Vector3 nextPoint =
                origin + Quaternion.AngleAxis(360f * i / VisionArcSegments, Vector3.up) * forward * proximityRange;
            Gizmos.DrawLine(previousPoint, nextPoint);
            previousPoint = nextPoint;
        }
    }
}

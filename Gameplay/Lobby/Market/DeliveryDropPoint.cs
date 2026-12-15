using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 배송 상자가 떨어질 범위입니다. 트럭은 트렁크가 이 지점 옆을 지나는 순간을 가운데에 두고 상자를 던지고,
/// 상자는 이 지점 둘레 반지름 안의 무작위 자리에 떨어집니다. 범위는 씬에 주황 원으로 보이며, 도로에 걸리지 않게 둡니다.
/// 여러 개 두면 LobbyDeliveryService가 배송 칸 순서대로 돌아가며 씁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class DeliveryDropPoint : MonoBehaviour
{
    private const int GizmoCircleSegments = 32;

    [Tooltip("[로비 컴퓨터 배송] 트럭이 던지거나 트럭 없이 떨어뜨리는 상자가 이 지점 둘레 이 반지름(m) 안의 무작위 자리에 떨어집니다. 씬의 주황 원이 도로(트럭 경로)에 걸리지 않게 둡니다.")]
    [Min(0f)]
    [SerializeField] private float scatterRadius = 1f;

    /// <summary>
    /// 상자가 떨어질 무작위 자리입니다. 이 지점 둘레 반지름 안에서 고릅니다.
    /// </summary>
    public Vector3 GetRandomLandingPoint()
    {
        Vector2 offset = Random.insideUnitCircle * scatterRadius;
        return transform.position + new Vector3(offset.x, 0f, offset.y);
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.9f, 0.6f, 0.2f, 0.8f);

        // 상자가 떨어지는 범위를 바닥에 원으로 그립니다.
        Vector3 center = transform.position;
        Vector3 previous = center + Vector3.forward * scatterRadius;
        for (int segment = 1; segment <= GizmoCircleSegments; segment++)
        {
            float angle = segment * 2f * Mathf.PI / GizmoCircleSegments;
            Vector3 next = center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * scatterRadius;
            Gizmos.DrawLine(previous, next);
            previous = next;
        }

        // 씬에서 배송 자리를 찾기 쉽게 상자 크기 윤곽을 그립니다.
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.up * 0.25f, new Vector3(0.6f, 0.5f, 0.6f));
    }
}

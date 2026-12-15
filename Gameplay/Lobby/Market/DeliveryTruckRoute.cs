using UnityEngine;

/// <summary>
/// [로비 컴퓨터 배송] 배송 트럭이 달리는 로비 도로 구간입니다. 요청을 모은 뒤 트럭이 시작점에 나타나 끝점까지 곧게 달린 뒤 사라집니다.
/// LobbyManager가 찾아 LobbyMarketGateway에 연결하고, LobbyDeliveryService가 배송 지점을 이 구간에 투영해 트럭 속도를 정합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class DeliveryTruckRoute : MonoBehaviour
{
    [Tooltip("[로비 컴퓨터 배송] 요청을 모으는 시간이 끝나면 트럭이 나타나는 도로 끝 지점입니다. 트럭은 여기서 끝점 쪽을 바라보고 바로 출발합니다.")]
    [SerializeField] private Transform startPoint;

    [Tooltip("[로비 컴퓨터 배송] 트럭이 도착해 사라지는 반대쪽 도로 끝 지점입니다.")]
    [SerializeField] private Transform endPoint;

    public bool IsValid => startPoint != null && endPoint != null;
    public Vector3 StartPosition => startPoint.position;
    public Vector3 EndPosition => endPoint.position;

    private void OnDrawGizmos()
    {
        if (!IsValid)
        {
            return;
        }

        // 씬에서 트럭 경로와 진행 방향을 알아보기 쉽게 선과 끝점을 그립니다.
        Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.8f);
        Gizmos.DrawLine(StartPosition, EndPosition);
        Gizmos.DrawWireSphere(StartPosition, 0.5f);
        Gizmos.DrawSphere(EndPosition, 0.5f);
    }
}

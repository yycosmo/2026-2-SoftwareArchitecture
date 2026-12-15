using UnityEngine;

[DisallowMultipleComponent]
public sealed class AreaTransitionDestination : MonoBehaviour
{
    private static readonly Color ArrivalGizmoColor =
        new Color(0.2f, 1f, 0.45f, 1f);

    [Tooltip("이 도착 지점이 속한 플레이어 구역입니다.")]
    [SerializeField] private PlayerArea area = PlayerArea.Garden;
    [Tooltip("도착 지점의 앞쪽 방향으로 플레이어를 내려놓을 거리입니다.")]
    [SerializeField, Min(0f)] private float arrivalDistance = 1.5f;
    [Tooltip("도착한 플레이어 루트 Transform에 적용할 절대 월드 높이입니다.")]
    [SerializeField] private float arrivalWorldHeight;
    [Tooltip("도착 지점의 회전을 플레이어에게 적용할지 여부입니다.")]
    [SerializeField] private bool matchRotation;

    public PlayerArea Area => area;

    public Vector3 GetArrivalPosition()
    {
        Vector3 position =
            transform.position + transform.forward * arrivalDistance;
        position.y = arrivalWorldHeight;
        return position;
    }

    public Quaternion GetArrivalRotation(Quaternion fallbackRotation)
    {
        return matchRotation ? transform.rotation : fallbackRotation;
    }

    private void OnValidate()
    {
        arrivalDistance = Mathf.Max(0f, arrivalDistance);
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 arrivalPosition = GetArrivalPosition();
        Gizmos.color = ArrivalGizmoColor;
        Gizmos.DrawLine(transform.position, arrivalPosition);
        Gizmos.DrawWireSphere(arrivalPosition, 0.35f);
        Gizmos.DrawRay(arrivalPosition, transform.forward * 0.75f);
    }
}

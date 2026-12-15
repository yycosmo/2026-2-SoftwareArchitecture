using UnityEngine;

/// <summary>
/// 손에 든 아이템이 시선이 가리키는 곳을 향하도록 휴대 회전을 계산합니다.
/// 위치는 손 소켓 그대로이고, 1인칭 팔과 아이템은 뷰모델 카메라가 따로 그리므로 벽 관통 보정은 하지 않습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerLook))]
public sealed class PlayerCarryAim : MonoBehaviour
{
    [Tooltip("손에 든 아이템이 향할 시선 위 지점까지의 거리입니다. 손전등 빛의 중심이 이 거리에서 조준점과 만납니다.")]
    [SerializeField, Min(0.1f)] private float convergenceDistance = 6f;

    private PlayerLook look;

    private void Awake()
    {
        look = GetComponent<PlayerLook>();
    }

    /// <summary>
    /// 손 위치에서 시선이 가리키는 지점을 향하는 휴대 Pose를 계산합니다.
    /// </summary>
    /// <param name="handPosition">아이템을 쥔 손의 월드 위치입니다.</param>
    /// <param name="position">손 위치 그대로의 아이템 위치입니다.</param>
    /// <param name="rotation">시선이 가리키는 지점을 향하는 아이템 회전입니다.</param>
    public void Resolve(
        Vector3 handPosition,
        out Vector3 position,
        out Quaternion rotation)
    {
        Quaternion viewRotation = look.RenderViewRotation;
        Vector3 aimPoint =
            look.RenderViewOrigin + viewRotation * Vector3.forward * convergenceDistance;
        Vector3 aimOffset = aimPoint - handPosition;
        rotation = aimOffset.sqrMagnitude > Mathf.Epsilon
            ? Quaternion.LookRotation(aimOffset.normalized, Vector3.up)
            : viewRotation;
        position = handPosition;
    }
}

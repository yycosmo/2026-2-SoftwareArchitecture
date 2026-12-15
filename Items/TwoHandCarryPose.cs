using UnityEngine;

/// <summary>
/// 양손으로 드는 물체가 든 사람의 오른손 소켓을 기준으로 놓일 자리를 정합니다.
/// 손 모양은 양손 들기 애니메이션이 정하고, 물체는 한 손 아이템처럼 소켓을 그대로 따라갑니다.
/// </summary>
[DisallowMultipleComponent]
public class TwoHandCarryPose : MonoBehaviour
{
    [Tooltip("오른손 소켓에서 물체 기준점까지의 오프셋입니다. 소켓 로컬 좌표입니다.")]
    [SerializeField] private Vector3 carryOffset;

    [Tooltip("오른손 소켓 회전을 기준으로 물체를 돌리는 각도입니다.")]
    [SerializeField] private Vector3 carryEulerAngles;

    [Tooltip("양손 들기 포즈의 손 간격입니다. 0이면 가장 좁게, 1이면 가장 넓게 잡습니다.")]
    [SerializeField, Range(0f, 1f)] private float gripWidth = 0.5f;

    public float GripWidth => gripWidth;

    /// <summary>
    /// 오른손 소켓의 월드 포즈에서 이 물체가 놓일 휴대 Pose를 계산합니다.
    /// </summary>
    public void ResolveCarryPose(
        Vector3 socketPosition,
        Quaternion socketRotation,
        out Vector3 position,
        out Quaternion rotation)
    {
        position = socketPosition + socketRotation * carryOffset;
        rotation = socketRotation * Quaternion.Euler(carryEulerAngles);
    }
}

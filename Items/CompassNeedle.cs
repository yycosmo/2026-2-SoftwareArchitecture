using Fusion;
using UnityEngine;

/// <summary>
/// [나침반] 나침반 바늘이 가장 가까운 의뢰 아이템의 수평 방향을 가리키게 돌립니다.
/// 대상은 RequestItemLocator가 찾고, 높낮이는 무시하고 수평 방향만 씁니다.
/// 지금 있는 구역(정원 / 저택 내부)의 아이템을 먼저 가리키고, 다른 구역에만 남았으면 그 구역으로 가는 문을 가리킵니다.
/// 가리킬 대상이 없으면(로비, 의뢰 없음, 모두 수집됨) 바늘이 천천히 빙글빙글 돕니다.
/// 바늘 방향은 네트워크로 보내지 않고 각 기기가 LateUpdate에서 직접 계산하므로, 다른 플레이어가 든 나침반도 같은 곳을 가리킵니다.
/// 문자판이 기울어져 있어도(손에 비스듬히 든 상태) 문자판을 수평으로 눕혔다고 보고 N 표시 기준의 각도로 바늘을 돌립니다.
/// 축 값(faceNormal·northDirection·tipDirection)은 Tools/Items/Build Compass가 모델에서 계산해 채웁니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class CompassNeedle : MonoBehaviour
{
    // 프레임이 크게 끊겼을 때 스프링이 튀지 않도록 한 프레임에 반영할 최대 시간(초)입니다.
    private const float MaxStepSeconds = 0.05f;

    [Header("바늘 연결")]
    [Tooltip("[나침반] 돌릴 바늘 Transform입니다(모델의 CompassPointer). 피벗이 문자판 중심에 있어야 합니다. CompassNeedle이 매 프레임 이 Transform의 localRotation을 덮어씁니다.")]
    [SerializeField] private Transform needle;

    [Tooltip("[나침반] 바늘 로컬 좌표에서 문자판 앞면(N·E·S·W 글자가 보이는 쪽)을 향하는 축입니다. CompassNeedle이 바늘을 이 축 중심으로 돌립니다. Tools/Items/Build Compass가 모델에서 계산해 채웁니다.")]
    [SerializeField] private Vector3 faceNormal = Vector3.up;

    [Tooltip("[나침반] 바늘 로컬 좌표에서 문자판의 N 표시 방향입니다. CompassNeedle이 이 방향을 기준(0도)으로 대상 각도를 잽니다. Tools/Items/Build Compass가 모델의 고리 방향으로 채웁니다.")]
    [SerializeField] private Vector3 northDirection = Vector3.forward;

    [Tooltip("[나침반] 바늘 로컬 좌표에서 바늘의 빨간 끝 방향입니다. CompassNeedle이 이 끝을 의뢰 아이템 쪽으로 돌립니다. Tools/Items/Build Compass가 텍스처 색으로 찾아 채웁니다.")]
    [SerializeField] private Vector3 tipDirection = Vector3.forward;

    [Tooltip("[나침반] 바늘이 실제 방향과 어긋나 보일 때 CompassNeedle이 목표 각도에 더할 보정값(도)입니다. 문자판 앞에서 보아 시계 방향이 양수입니다. 빨간 끝 대신 반대쪽 끝이 가리키면 180으로 둡니다.")]
    [SerializeField, Range(-180f, 180f)] private float angleOffset;

    [Header("움직임")]
    [Tooltip("[나침반] CompassNeedle이 바늘을 목표 방향으로 당기는 스프링 세기입니다. 클수록 빨리 돌아갑니다.")]
    [SerializeField, Min(0.1f)] private float stiffness = 40f;

    [Tooltip("[나침반] CompassNeedle 스프링의 감쇠입니다. 작을수록 목표를 지나쳐 출렁이고, 클수록 출렁임 없이 멈춥니다.")]
    [SerializeField, Min(0f)] private float damping = 8f;

    [Tooltip("[나침반] 가리킬 의뢰 아이템이 없을 때 CompassNeedle이 바늘을 돌리는 속도(도/초)입니다.")]
    [SerializeField] private float idleSpinSpeed = 60f;

    [Tooltip("[나침반] 대상이 없어진 뒤 CompassNeedle이 바늘 회전 속도를 빙글빙글 속도로 바꾸는 빠르기입니다. 클수록 바로 그 속도로 돕니다.")]
    [SerializeField, Min(0.1f)] private float idleBlend = 2f;

    private NetworkObject networkObject;
    private Quaternion restLocalRotation;

    // 바늘 로컬 좌표의 축을 문자판 면 위로 정리한 값과, 쉬는 자세에서 빨간 끝이 N 표시에서 벌어진 각도입니다.
    private Vector3 normalAxis;
    private Vector3 northAxis;
    private float restTipAngle;

    // 문자판 N 표시 기준으로 지금 빨간 끝이 가리키는 각도(도)와 회전 속도(도/초)입니다.
    private float currentAngle;
    private float angularVelocity;

    // 대상이 바로 위·아래에 있어 수평 방향을 정할 수 없을 때 이어서 쓸 마지막 목표 각도입니다.
    private float lastTargetAngle;
    private bool isReady;

    private void Awake()
    {
        networkObject = GetComponentInParent<NetworkObject>();
        if (needle == null)
        {
            Debug.LogWarning($"{nameof(CompassNeedle)}: 바늘 Transform이 연결되지 않아 나침반 바늘이 움직이지 않습니다.", this);
            return;
        }

        restLocalRotation = needle.localRotation;
        normalAxis = faceNormal.sqrMagnitude > Mathf.Epsilon ? faceNormal.normalized : Vector3.up;
        northAxis = Vector3.ProjectOnPlane(northDirection, normalAxis).normalized;
        Vector3 tipAxis = Vector3.ProjectOnPlane(tipDirection, normalAxis);
        if (northAxis.sqrMagnitude < Mathf.Epsilon || tipAxis.sqrMagnitude < Mathf.Epsilon)
        {
            Debug.LogWarning($"{nameof(CompassNeedle)}: N 방향이나 바늘 끝 방향이 문자판 축과 겹쳐 바늘이 움직이지 않습니다. Tools/Items/Build Compass로 다시 계산하세요.", this);
            return;
        }

        restTipAngle = Vector3.SignedAngle(northAxis, tipAxis, normalAxis);
        currentAngle = restTipAngle;
        lastTargetAngle = currentAngle;
        isReady = true;
    }

    private void LateUpdate()
    {
        if (!isReady)
        {
            return;
        }

        float deltaTime = Mathf.Min(Time.deltaTime, MaxStepSeconds);
        if (deltaTime <= 0f)
        {
            return;
        }

        if (TryGetTargetAngle(out float targetAngle))
        {
            // 스프링-감쇠로 목표에 다가가 실제 나침반처럼 살짝 출렁이다 멈춥니다.
            float error = Mathf.DeltaAngle(currentAngle, targetAngle);
            angularVelocity += (error * stiffness - angularVelocity * damping) * deltaTime;
        }
        else
        {
            // 가리킬 대상이 없으면 회전 속도를 빙글빙글 속도로 서서히 맞춥니다.
            angularVelocity = Mathf.Lerp(angularVelocity, idleSpinSpeed, 1f - Mathf.Exp(-idleBlend * deltaTime));
        }

        currentAngle = Mathf.Repeat(currentAngle + angularVelocity * deltaTime, 360f);

        // 쉬는 자세에서 문자판 축을 중심으로 돌리므로, 바늘이 문자판 면을 벗어나지 않습니다.
        needle.localRotation = restLocalRotation * Quaternion.AngleAxis(currentAngle - restTipAngle, normalAxis);
    }

    /// <summary>
    /// 가장 가까운 의뢰 아이템의 수평 방향을 문자판 N 표시 기준 각도로 구합니다. 대상이 없으면 false입니다.
    /// </summary>
    private bool TryGetTargetAngle(out float targetAngle)
    {
        targetAngle = lastTargetAngle;
        NetworkRunner runner = networkObject != null && networkObject.IsValid ? networkObject.Runner : null;
        if (runner == null || !RequestItemLocator.TryFindNearest(runner, needle.position, out Vector3 targetPosition))
        {
            return false;
        }

        // 높낮이는 가리키지 않으므로 대상 방향을 수평면에 눕힙니다.
        Vector3 flatDirection = targetPosition - needle.position;
        flatDirection.y = 0f;

        // 문자판을 수평으로 눕혔을 때 N 표시가 향하는 수평 방향입니다. 손에 비스듬히 들면 시선 정면이 됩니다.
        Quaternion restWorldRotation = (needle.parent != null ? needle.parent.rotation : Quaternion.identity) * restLocalRotation;
        Vector3 worldNormal = restWorldRotation * normalAxis;
        Vector3 flatNorth = Quaternion.FromToRotation(worldNormal, Vector3.up) * (restWorldRotation * northAxis);
        flatNorth.y = 0f;

        // 대상이 바로 위·아래에 있거나 문자판이 뒤집혀 기준을 정할 수 없으면 마지막 목표 각도를 그대로 씁니다.
        if (flatDirection.sqrMagnitude > 0.0001f && flatNorth.sqrMagnitude > 0.0001f)
        {
            lastTargetAngle = Vector3.SignedAngle(flatNorth, flatDirection, Vector3.up) + angleOffset;
        }

        targetAngle = lastTargetAngle;
        return true;
    }
}

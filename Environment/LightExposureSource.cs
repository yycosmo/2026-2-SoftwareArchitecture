using UnityEngine;

/// <summary>
/// 같은 오브젝트의 Light가 지금 특정 지점을 비추고 있는지 답합니다.
/// 눈부심 연출(LightDazzleFlare)이 부모 광원에서 찾아 플레이어 눈이 빛을 받는지 판정합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class LightExposureSource : MonoBehaviour
{
    private Light lightSource;

    private void Awake()
    {
        lightSource = GetComponent<Light>();
    }

    /// <summary>
    /// 켜진 Light의 도달 거리와 원뿔각 안에 지점이 있고, 사이가 막히지 않았으면 true입니다.
    /// </summary>
    public bool IsPointLit(Vector3 point, LayerMask obstacleMask)
    {
        if (lightSource == null || !lightSource.enabled)
        {
            return false;
        }

        Vector3 origin = transform.position;
        Vector3 toPoint = point - origin;
        float distance = toPoint.magnitude;
        if (distance > lightSource.range)
        {
            return false;
        }

        if (distance <= Mathf.Epsilon)
        {
            return true;
        }

        Vector3 direction = toPoint / distance;
        if (lightSource.type == LightType.Spot &&
            Vector3.Angle(transform.forward, direction) > lightSource.spotAngle * 0.5f)
        {
            return false;
        }

        return !Physics.Raycast(
            origin,
            direction,
            distance,
            obstacleMask,
            QueryTriggerInteraction.Ignore);
    }
}

using Fusion;
using UnityEngine;

/// <summary>
/// 문턱(닫힌 문짝 자리)에 살아 있는 플레이어나 몬스터가 있는지 물리 질의로 판정합니다.
/// 문 컨트롤러가 소유하는 일반 C# 클래스로, 몬스터·플레이어 구체 타입을 참조하지 않습니다.
/// </summary>
internal sealed class DoorSwingOccupancyProbe
{
    private const int OverlapBufferSize = 16;

    private readonly BoxCollider leafCollider;
    private readonly Transform doorRoot;
    private readonly float slabHalfThickness;
    private readonly Collider[] overlapBuffer = new Collider[OverlapBufferSize];

    public DoorSwingOccupancyProbe(
        BoxCollider leafCollider,
        Transform doorRoot,
        float slabHalfThickness)
    {
        this.leafCollider = leafCollider;
        this.doorRoot = doorRoot;
        this.slabHalfThickness = Mathf.Max(0.05f, slabHalfThickness);
    }

    /// <summary>
    /// 닫힌 문짝이 놓일 자리를 문 평면 방향으로 두껍게 한 박스 안에 점유자가 있는지 확인합니다.
    /// 문짝의 현재 회전과 무관하게 항상 닫힌 자세를 기준으로 검사합니다.
    /// </summary>
    public bool IsClosedSlabOccupied(
        Vector3 closedLeafCenterWorld,
        Quaternion closedLeafRotationWorld,
        LayerMask occupantLayers)
    {
        if (leafCollider == null)
        {
            return false;
        }

        Vector3 scale = leafCollider.transform.lossyScale;
        Vector3 halfExtents = Vector3.Scale(leafCollider.size, scale) * 0.5f;
        halfExtents.z = Mathf.Max(halfExtents.z, slabHalfThickness);

        int count = Physics.OverlapBoxNonAlloc(
            closedLeafCenterWorld,
            halfExtents,
            overlapBuffer,
            closedLeafRotationWorld,
            occupantLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < count; index++)
        {
            if (IsLivingOccupant(overlapBuffer[index]))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsLivingOccupant(Collider hit)
    {
        if (hit == null ||
            (doorRoot != null && hit.transform.IsChildOf(doorRoot)))
        {
            return false;
        }

        if (hit is CharacterController)
        {
            NetworkObject playerObject =
                hit.GetComponentInParent<NetworkObject>();
            return PlayerTargetUtility.IsLiving(playerObject);
        }

        IMonsterCollisionSource monster =
            hit.GetComponentInParent<IMonsterCollisionSource>();
        return monster != null &&
               monster.IsAlive &&
               monster.CollisionCollider == hit;
    }
}

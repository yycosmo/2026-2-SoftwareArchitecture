using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어·몬스터 몸에 겹친 월드 아이템을 이동 방향 쪽으로 비켜 밀어냅니다.
/// 캐릭터와 아이템은 서로 충돌하지 않으므로(WorldItemPhysics) 이동은 아이템에 막히지 않고, 대신 이 컴포넌트가 아이템에 속도를 줍니다.
/// 밀린 아이템은 항상 미는 쪽보다 느리게 움직여 몸이 아이템을 지나쳐 가므로, 몸 반지름 정도만 밀리고 앞에 붙어 끌려가지 않습니다.
/// 아이템 물리는 State Authority만 시뮬레이션하므로 그곳에서만 판정합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class CharacterItemPushaway : NetworkBehaviour
{
    private const int MaximumOverlapCount = 16;

    [Tooltip("지나가며 아이템을 밀어내는 최대 속도입니다. 작을수록 아이템이 덜 밀려납니다. 무거운 아이템은 무게로 나눈 만큼만 밀립니다. 단위는 m/s입니다.")]
    [SerializeField, Min(0f)] private float maximumPushSpeed = 1.5f;

    [Tooltip("몸이 다가오는 속도에 대해 아이템이 밀리는 속도의 비율입니다. 1보다 작아야 몸이 아이템을 지나쳐 가서, 아이템이 몸 반지름 정도만 밀리고 앞에 붙어 끌려가지 않습니다.")]
    [SerializeField, Range(0f, 0.95f)] private float pushSpeedRatio = 0.5f;

    private readonly Collider[] overlapBuffer = new Collider[MaximumOverlapCount];
    private readonly HashSet<InventoryItem> pushedItems = new();
    private Collider body;
    private int worldItemMask;
    private Vector3 previousPosition;

    private void Awake()
    {
        // 플레이어는 CharacterController, 몬스터는 루트 캡슐이 몸입니다. 기사 루트의 BoxCollider 같은 다른 충돌체는 쓰지 않습니다.
        body = TryGetComponent(out CharacterController characterController)
            ? characterController
            : GetComponent<CapsuleCollider>();
        worldItemMask = LayerMask.GetMask("WorldItem");
    }

    public override void Spawned()
    {
        previousPosition = transform.position;
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        // 실제로 움직인 만큼만 밉니다. 벽에 막혀 제자리걸음이면 밀지 않습니다.
        Vector3 currentPosition = transform.position;
        Vector3 horizontalVelocity = (currentPosition - previousPosition) / Runner.DeltaTime;
        previousPosition = currentPosition;
        horizontalVelocity.y = 0f;

        // 죽어서 몸 충돌체가 꺼지면(래그돌) 밀지 않습니다.
        if (!body.enabled || horizontalVelocity.sqrMagnitude <= Mathf.Epsilon)
        {
            return;
        }

        // 몸 충돌체의 월드 범위로 캡슐을 만들어 몬스터 배율도 그대로 반영합니다.
        Bounds bodyBounds = body.bounds;
        float radius = Mathf.Min(bodyBounds.extents.x, bodyBounds.extents.z);
        float halfSegment = Mathf.Max(0f, bodyBounds.extents.y - radius);
        int overlapCount = Physics.OverlapCapsuleNonAlloc(
            bodyBounds.center + Vector3.up * halfSegment,
            bodyBounds.center + Vector3.down * halfSegment,
            radius,
            overlapBuffer,
            worldItemMask,
            QueryTriggerInteraction.Ignore);

        // 충돌체가 여러 개인 아이템도 한 틱에 한 번만 밀어냅니다.
        pushedItems.Clear();
        for (int index = 0; index < overlapCount; index++)
        {
            InventoryItem item = overlapBuffer[index].GetComponentInParent<InventoryItem>();
            if (item == null ||
                !item.IsWorldItemReadyAndFree ||
                item.IsPickupLocked ||
                !pushedItems.Add(item) ||
                !item.TryGetComponent(out WorldItemPhysics itemPhysics))
            {
                continue;
            }

            Vector3 pushDirection = item.WorldPosition - transform.position;
            pushDirection.y = 0f;
            if (pushDirection.sqrMagnitude <= Mathf.Epsilon)
            {
                continue;
            }

            pushDirection.Normalize();
            float approachSpeed = Vector3.Dot(horizontalVelocity, pushDirection);
            if (approachSpeed <= 0f)
            {
                continue;
            }

            itemPhysics.PushAway(
                pushDirection,
                Mathf.Min(approachSpeed * pushSpeedRatio, maximumPushSpeed));
        }
    }
}

using Fusion;
using UnityEngine;

/// <summary>
/// 집사가 플레이어가 떨군 물건을 찾아 손에 들고, 바닥에 내려놓는 일을 맡습니다.
/// 상태 전이와 이동은 ButlerMonsterAI가 처리하고, 이 컴포넌트는 주울 물건 찾기, 숙이기·손 뻗기 타이밍, 줍기·놓기, 손 자세를 담당합니다.
/// 찾기·줍기·놓기는 State Authority에서만 하며 네트워크 상태를 따로 두지 않습니다. 든 물건은 아이템의 Location/ContainerObject로 복제되고,
/// 손에 든 모습(IItemHolder)은 각 기기가 자기 화면의 손 본 위치에서 읽습니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ButlerMonsterAI))]
public sealed class ButlerItemCarrier : MonoBehaviour, IItemHolder
{
    private const int MaximumOverlapCount = 32;
    // 바닥에 놓인 물건의 원점이 바닥 면에 닿아 있어도 시야 광선이 바닥에 걸리지 않게 조금 위를 봅니다.
    private const float ItemSightHeight = 0.1f;
    // 놓을 자리는 손보다 이만큼 위에서 바닥과 겹치지 않는지 검사한 뒤, 그 아래 바닥 위로 내립니다.
    private const float HandReleaseProbeHeight = 0.3f;
    // 손 자리가 벽·가구에 막혔을 때 다시 찾는 집사 몸 중심의 높이입니다. 집사 몸이 차지한 곳이라 비어 있습니다.
    private const float BodyReleaseProbeHeight = 1f;
    private const float FloorSearchDistance = 3f;

    [Tooltip("손에 든 물건을 둘 위치입니다. 줍는 동작에서 바닥에 닿는 손 본 아래에 둡니다.")]
    [SerializeField] private Transform heldItemSocket;

    private readonly Collider[] overlapBuffer = new Collider[MaximumOverlapCount];
    private ButlerItemCarryConfig config = new();
    private NetworkObject holderObject;
    private MonsterVision vision;
    private MonsterMotor motor;
    private int worldItemMask;

    // State Authority에서만 쓰므로 복제하지 않습니다.
    private InventoryItem target;
    // 소리로 찾아간 물건은 길이 끊겨 있어도 갈 수 있는 곳이 손 닿을 만큼 가까우면 줍습니다.
    private bool canTargetBeUnreachable;
    private InventoryItem heldItem;
    private TickTimer searchTimer;
    private TickTimer contactTimer;
    private TickTimer lootTimer;

    public bool IsHoldingItem =>
        heldItem != null &&
        heldItem.IsNetworkReady &&
        heldItem.Location == ItemLocation.Carry &&
        heldItem.ContainerObject == holderObject;

    /// <summary>
    /// 주우러 가는 물건이 아직 바닥에 그대로 있어 주울 수 있으면 true입니다.
    /// </summary>
    public bool IsTargetPickable => CanPickUp(target);

    public Vector3 TargetPosition => target != null ? target.WorldPosition : transform.position;

    /// <summary>
    /// 주우러 가는 물건이 서서 손이 닿는 높이(탁자·선반 위 등)에 있어 숙이지 않고 손을 뻗어 집을지 여부입니다.
    /// 물건 기준점은 물건마다 아랫면·가운데로 달라서, 물건이 놓인 면인 몸체 충돌체 아랫면으로 판정합니다.
    /// </summary>
    public bool IsTargetElevated =>
        target != null &&
        GetBottomHeight(target) - transform.position.y >= config.ReachMinItemHeight;

    /// <summary>
    /// 집을 때 손바닥이 닿을 물건 위치입니다. 손이 물건 속으로 파고들지 않고 위에 얹혀 쥐도록 몸체 충돌체 윗면 가운데를 쓰며,
    /// 충돌체가 없으면 기준점입니다.
    /// </summary>
    public Vector3 TargetGrabPoint
    {
        get
        {
            if (target == null)
            {
                return transform.position;
            }

            if (!TryGetBodyBounds(target, out Bounds bounds))
            {
                return target.WorldPosition;
            }

            Vector3 center = bounds.center;
            return new Vector3(center.x, bounds.max.y, center.z);
        }
    }

    /// <summary>
    /// 물건을 집는 순간 손이 닿는 곳까지의 수평 거리입니다. 물건에서 이만큼 떨어져 멈춥니다.
    /// </summary>
    public float PickupStandDistance => TargetHandOffset.magnitude;

    // 물건 높이에 맞춰 숙였을 때 손바닥이 내려오는 곳, 또는 팔을 뻗어 손바닥이 물건에 닿는 곳입니다.
    private Vector2 TargetHandOffset
    {
        get
        {
            if (IsTargetElevated)
            {
                return GetReachHandOffset();
            }

            config.EvaluateLootPose(TargetGrabPoint.y - transform.position.y, out _, out Vector2 palmOffset);
            return palmOffset;
        }
    }

    // 오른어깨에서 팔 길이만큼 뻗어 물건 높이에 닿는 손바닥의 수평 위치(x 오른쪽, y 앞)입니다.
    // 물건이 어깨보다 낮거나 높을수록 팔이 기울어 더 가까이 서야 닿습니다.
    private Vector2 GetReachHandOffset()
    {
        Vector3 shoulder = config.ReachShoulderOffset;
        float heightFromShoulder = TargetGrabPoint.y - transform.position.y - shoulder.y;
        float armLength = config.ReachArmLength;
        float forwardReach = Mathf.Sqrt(
            Mathf.Max(0f, armLength * armLength - heightFromShoulder * heightFromShoulder));
        return new Vector2(shoulder.x, shoulder.z + forwardReach);
    }

    /// <summary>
    /// 물건을 집는 순간 오른손이 물건 쪽에 오도록 몸이 바라볼 지점입니다. 손이 정면보다 오른쪽에 닿는 만큼 왼쪽으로 틉니다.
    /// </summary>
    public Vector3 GetPickupFacingPoint()
    {
        Vector3 toItem = TargetPosition - transform.position;
        toItem.y = 0f;
        Vector2 handOffset = TargetHandOffset;
        float handAngle = Mathf.Atan2(handOffset.x, handOffset.y) * Mathf.Rad2Deg;
        return transform.position + Quaternion.Euler(0f, -handAngle, 0f) * toItem;
    }

    private void Awake()
    {
        holderObject = GetComponent<NetworkObject>();
        vision = GetComponent<MonsterVision>();
        motor = GetComponent<MonsterMotor>();
        worldItemMask = LayerMask.GetMask("WorldItem");
        ButlerMonsterDefinition definition = GetComponent<ButlerMonsterAI>().Definition;
        if (definition != null)
        {
            config = definition.ItemCarry;
        }
    }

    public void ResetForSpawn()
    {
        target = null;
        canTargetBeUnreachable = false;
        heldItem = null;
        searchTimer = TickTimer.None;
        contactTimer = TickTimer.None;
        lootTimer = TickTimer.None;
    }

    /// <summary>
    /// [호스트 승계] 들고 있던 물건은 복제된 아이템 상태(위치=손, 컨테이너=이 집사)로 남지만, 무엇을 들었는지는 이전 Host 메모리에만 있었습니다.
    /// 새 Host에서 그 물건을 다시 찾아 손에 든 것으로 기억합니다. 못 찾으면 빈손으로 둡니다.
    /// </summary>
    public void ReadoptHeldItemAfterHostMigration()
    {
        if (heldItem != null || holderObject == null)
        {
            return;
        }

        foreach (InventoryItem item in FindObjectsByType<InventoryItem>(FindObjectsSortMode.None))
        {
            if (item.IsNetworkReady &&
                item.Location == ItemLocation.Carry &&
                item.ContainerObject == holderObject)
            {
                heldItem = item;
                return;
            }
        }
    }

    /// <summary>
    /// 시야 안에서 걸어갈 수 있는, 플레이어가 떨군 가장 가까운 물건을 주울 대상으로 정합니다. 확인 주기마다 한 번만 검사합니다.
    /// </summary>
    public bool TryFindDroppedItem(NetworkRunner runner, out Vector3 destination)
    {
        destination = default;
        if (!searchTimer.ExpiredOrNotRunning(runner))
        {
            return false;
        }

        searchTimer = TickTimer.CreateFromSeconds(runner, config.SearchInterval);
        target = null;
        canTargetBeUnreachable = false;
        float nearestSqrDistance = float.PositiveInfinity;
        int overlapCount = Physics.OverlapSphereNonAlloc(
            transform.position,
            vision.VisionRange,
            overlapBuffer,
            worldItemMask,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < overlapCount; index++)
        {
            InventoryItem candidate = overlapBuffer[index].GetComponentInParent<InventoryItem>();
            if (!CanPickUp(candidate))
            {
                continue;
            }

            Vector3 itemPosition = candidate.WorldPosition;
            float sqrDistance = (itemPosition - transform.position).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance ||
                !vision.CanSeePoint(itemPosition + Vector3.up * ItemSightHeight) ||
                !motor.TryGetReachableDestination(
                    itemPosition,
                    config.NavMeshSampleDistance,
                    out Vector3 candidateDestination))
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            target = candidate;
            destination = candidateDestination;
        }

        return target != null;
    }

    /// <summary>
    /// 소리 난 곳에 와서 찾은 물건(바닥에서 울리는 오르골)처럼 정해진 물건을 주울 대상으로 정합니다. 시야는 보지 않고 주울 수 있는지만 봅니다.
    /// 물건까지 길이 없으면 갈 수 있는 곳 중 물건에 가장 가까운 지점이 UnreachablePickupDistance 안일 때만 그곳을 목적지로 삼습니다.
    /// </summary>
    public bool TrySetTarget(InventoryItem item, out Vector3 destination)
    {
        destination = default;
        if (!CanPickUp(item))
        {
            return false;
        }

        target = item;
        canTargetBeUnreachable = true;
        if (TryGetTargetDestination(out destination))
        {
            return true;
        }

        target = null;
        return false;
    }

    /// <summary>
    /// 주우러 가는 물건까지 걸어갈 NavMesh 목적지를 다시 구합니다. 물건이 밀려 움직였거나 길을 잃었을 때 씁니다.
    /// </summary>
    public bool TryGetTargetDestination(out Vector3 destination)
    {
        destination = default;
        if (target == null)
        {
            return false;
        }

        Vector3 itemPosition = target.WorldPosition;
        if (motor.TryGetReachableDestination(
                itemPosition,
                config.NavMeshSampleDistance,
                out destination))
        {
            return true;
        }

        // 길이 끊겼으면 갈 수 있는 데까지 가서 손 닿을 만큼 가까울 때만 줍습니다. 벽·천장·다른 층 너머로는 집지 않습니다.
        return canTargetBeUnreachable &&
               motor.TryGetClosestReachableDestination(itemPosition, out destination) &&
               Vector3.Distance(destination, itemPosition) <= config.UnreachablePickupDistance;
    }

    /// <summary>
    /// 숙이는 동작을 시작합니다. 손이 바닥에 닿는 시점과 다시 일어서는 시점을 잽니다.
    /// </summary>
    public void BeginLoot(NetworkRunner runner)
    {
        BeginHandMotion(runner, config.LootContactTime, config.LootDuration);
    }

    /// <summary>
    /// 손을 뻗는 동작을 시작합니다. 팔이 다 뻗어 물건을 쥐는 시점과 배회로 돌아갈 시점을 잽니다.
    /// </summary>
    public void BeginReach(NetworkRunner runner)
    {
        BeginHandMotion(runner, config.ReachContactTime, config.ReachDuration);
    }

    private void BeginHandMotion(NetworkRunner runner, float contactTime, float duration)
    {
        contactTimer = TickTimer.CreateFromSeconds(runner, contactTime);
        lootTimer = TickTimer.CreateFromSeconds(runner, Mathf.Max(contactTime, duration));
    }

    /// <summary>
    /// 손이 물건에 닿은 틱에 한 번만 true를 돌려줍니다.
    /// </summary>
    public bool TryConsumeLootContact(NetworkRunner runner)
    {
        if (!contactTimer.IsRunning || !contactTimer.Expired(runner))
        {
            return false;
        }

        contactTimer = TickTimer.None;
        return true;
    }

    public bool IsLootFinished(NetworkRunner runner)
    {
        return lootTimer.ExpiredOrNotRunning(runner);
    }

    /// <summary>
    /// 주우러 간 물건을 손에 듭니다. 그 사이 플레이어가 집어 갔으면 false입니다.
    /// </summary>
    public bool TryGrabTarget()
    {
        InventoryItem item = target;
        target = null;
        if (!CanPickUp(item) ||
            !item.TryMoveToContainer(ItemLocation.Carry, holderObject))
        {
            return false;
        }

        heldItem = item;
        return true;
    }

    /// <summary>
    /// 손에 든 물건을 손 아래 바닥에 놓습니다. 손 자리가 막혔으면 집사 발밑에 놓습니다.
    /// </summary>
    public void ReleaseHeldItem()
    {
        if (!IsHoldingItem)
        {
            heldItem = null;
            return;
        }

        InventoryItem item = heldItem;
        heldItem = null;
        Quaternion rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        Vector3 bodyProbe = transform.position + Vector3.up * BodyReleaseProbeHeight;
        Vector3 restPosition = bodyProbe;
        if (item.TryGetComponent(out WorldItemPhysics itemPhysics) &&
            !itemPhysics.TryGetDropRecoveryPosition(
                heldItemSocket.position + Vector3.up * HandReleaseProbeHeight,
                rotation,
                holderObject,
                0f,
                FloorSearchDistance,
                out restPosition))
        {
            // 실패하면 restPosition은 검사한 위치(몸 중심) 그대로 남습니다.
            itemPhysics.TryGetDropRecoveryPosition(
                bodyProbe,
                rotation,
                holderObject,
                0f,
                FloorSearchDistance,
                out restPosition);
        }

        item.TryPlaceInWorld(ItemLocation.Carry, holderObject, restPosition, rotation);
    }

    public bool TryGetHeldItemPose(out Vector3 position, out Quaternion rotation)
    {
        position = heldItemSocket.position;
        rotation = heldItemSocket.rotation;
        return true;
    }

    private static float GetBottomHeight(InventoryItem item)
    {
        return TryGetBodyBounds(item, out Bounds bounds) ? bounds.min.y : item.WorldPosition.y;
    }

    // 바닥에 놓인 물건의 켜져 있는 몸체 충돌체를 모두 감싸는 경계입니다.
    private static bool TryGetBodyBounds(InventoryItem item, out Bounds bounds)
    {
        bounds = default;
        if (!item.TryGetComponent(out WorldItemPhysics itemPhysics))
        {
            return false;
        }

        bool found = false;
        foreach (Collider bodyCollider in itemPhysics.BodyColliders)
        {
            if (bodyCollider == null || !bodyCollider.enabled)
            {
                continue;
            }

            if (found)
            {
                bounds.Encapsulate(bodyCollider.bounds);
            }
            else
            {
                bounds = bodyCollider.bounds;
                found = true;
            }
        }

        return found;
    }

    // 플레이어가 떨군 한 손 물건만 줍습니다. 가방은 플레이어만 멜 수 있고, 양손 물건은 한 손에 들지 않습니다.
    private static bool CanPickUp(InventoryItem item)
    {
        return item != null &&
               item.IsWorldItemReadyAndFree &&
               !item.IsPickupLocked &&
               item.IsDroppedByPlayer &&
               item is not BackpackItem &&
               !item.TryGetComponent(out TwoHandedItem _);
    }
}

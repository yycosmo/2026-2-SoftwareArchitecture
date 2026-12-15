using Fusion;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerStatus), typeof(PlayerInventory))]
public class PlayerCombat : NetworkBehaviour, IPlayerCombatActions
{
    private const int InitialHitBufferSize = 32;
    private static readonly Color HitboxGizmoColor = new(1f, 0.35f, 0.1f, 0.9f);

    [Header("공격 판정")]
    [Tooltip("휘두른 무기가 닿는 레이어입니다. 피해 대상과 사물을 모두 포함합니다.")]
    [SerializeField] private LayerMask attackLayerMask =
        (1 << 0) | (1 << 6) | (1 << 7) | (1 << 8) | (1 << 9) | (1 << 10) | (1 << 11);

    [Networked] public int AttackSequence { get; private set; }
    // 휘두름이 피해 대상 없이 사물에 막힌 횟수입니다. 다른 클라이언트가 그 플레이어의 튕김 연출을 재생하는 데 씁니다.
    [Networked] public int AttackBounceSequence { get; private set; }
    [Networked] public TickTimer AttackTimer { get; private set; }
    [Networked] private NetworkObject AttackItemObject { get; set; }

    /// <summary>
    /// 공격 클립의 애니메이션 이벤트가 열고 닫는 타격 창입니다. 열려 있는 동안만 무기 히트박스를 검사합니다.
    /// </summary>
    public bool IsHitWindowOpen { get; private set; }

    /// <summary>
    /// 호스트가 무기가 무언가에 닿았다고 판정한 틱에 닿은 지점과 함께 발생합니다.
    /// 두 번째 값은 피해 대상 없이 사물에 막힌 타격인지입니다. 이 경우는 휘두른 본인이 로컬 판정으로 먼저 연출합니다.
    /// </summary>
    public event System.Action<Vector3, bool> WeaponImpacted;

    private PlayerStatus status;
    private PlayerInventory inventory;
    private PlayerLook look;
    private Collider[] hitBuffer = new Collider[InitialHitBufferSize];
    private readonly List<(DamageTarget Target, Collider Collider)> hitTargets = new();

    public void Awake()
    {
        status = GetComponent<PlayerStatus>();
        inventory = GetComponent<PlayerInventory>();
        look = GetComponent<PlayerLook>();
    }

    public override void Spawned()
    {
        IsHitWindowOpen = false;
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (!HasStateAuthority || Object.IsResume)
        {
            return;
        }

        AttackSequence = 0;
        AttackBounceSequence = 0;
        AttackTimer = default;
        AttackItemObject = null;
    }

    public override void FixedUpdateNetwork()
    {
        if (status == null)
        {
            return;
        }

        if (status.IsDead)
        {
            EndAttack();
            return;
        }

        if (!status.IsAttacking)
        {
            ClearAttackState();
            return;
        }

        // 공격 타이머는 공격 중 이동 속도를 정하므로 입력 권한 클라이언트도 예측하고, 피해 판정은 호스트만 합니다.
        if (HasStateAuthority && IsHitWindowOpen)
        {
            ResolveHitbox();
        }

        if (AttackTimer.Expired(Runner))
        {
            EndAttack();
        }
    }

    /// <summary>
    /// 휘두르기를 시작합니다. 호스트와 입력 권한 클라이언트가 같은 입력 틱에 호출해 공격 상태를 함께 예측합니다.
    /// </summary>
    public void WeaponAttack(IInventoryItemState item, IAttackItem weapon)
    {
        if (status == null ||
            status.IsDead ||
            status.IsAttacking ||
            item == null ||
            weapon == null)
        {
            return;
        }

        if (!IsValidActiveWeapon(item, weapon))
        {
            Debug.LogWarning($"{name}: 소유하지 않은 무기로 공격할 수 없습니다.", this);
            return;
        }

        float attackInterval = weapon.AttackInterval;
        if (attackInterval <= Mathf.Epsilon)
        {
            Debug.LogWarning($"{item.ItemObject.name}: 공격 간격이 유효하지 않습니다.", item.ItemObject);
            return;
        }

        status.IsAttacking = true;
        AttackSequence++;
        AttackItemObject = item.ItemObject;
        AttackTimer = TickTimer.CreateFromSeconds(Runner, attackInterval);
    }

    /// <summary>
    /// 공격 클립이 휘두르는 구간에 들어가면 호출됩니다. 한 번의 휘두름에서는 처음 닿은 대상 하나만 맞습니다.
    /// </summary>
    public void OpenHitWindow()
    {
        IsHitWindowOpen = true;
    }

    public void CloseHitWindow()
    {
        IsHitWindowOpen = false;
    }

    /// <summary>
    /// 호스트가 매 틱 무기 히트박스에 처음 닿은 대상 하나에게 피해를 줍니다. 무기는 그 몸에 막혀 창을 닫으므로,
    /// 같은 틱에 여럿이 닿으면 휘두른 플레이어에게 가장 가까운 대상만 맞습니다.
    /// 피해 대상 없이 사물에 막히면 창을 닫고 튕김 연출을 알립니다. 공격 간격은 튕겨도 그대로 지킵니다.
    /// </summary>
    private void ResolveHitbox()
    {
        if (!TryGetActiveAttackWeapon(out IAttackItem weapon))
        {
            EndAttack();
            return;
        }

        bool isBlocked = OverlapHitbox(
            weapon,
            hitTargets,
            out Vector3 hitboxCenter,
            out Vector3 blockPoint);
        if (TryGetNearestHitTarget(hitboxCenter, out DamageTarget target, out Vector3 hitPoint))
        {
            ApplyWeaponHit(weapon, target, hitPoint);
            CloseHitWindow();
            return;
        }

        if (!isBlocked)
        {
            return;
        }

        CloseHitWindow();
        AttackBounceSequence++;
        WeaponImpacted?.Invoke(blockPoint, true);
    }

    private bool TryGetNearestHitTarget(
        Vector3 hitboxCenter,
        out DamageTarget nearestTarget,
        out Vector3 nearestHitPoint)
    {
        nearestTarget = default;
        nearestHitPoint = default;
        float nearestSqrDistance = float.PositiveInfinity;
        foreach ((DamageTarget target, Collider hitCollider) in hitTargets)
        {
            Vector3 hitPoint = hitCollider.ClosestPoint(hitboxCenter);
            float sqrDistance = (hitPoint - transform.position).sqrMagnitude;
            if (sqrDistance >= nearestSqrDistance)
            {
                continue;
            }

            nearestSqrDistance = sqrDistance;
            nearestTarget = target;
            nearestHitPoint = hitPoint;
        }

        return hitTargets.Count > 0;
    }

    private void ApplyWeaponHit(IAttackItem weapon, DamageTarget target, Vector3 hitPoint)
    {
        DamageRequest request = new(
            Mathf.Max(0, Mathf.RoundToInt(weapon.AttackPower)),
            Object,
            AttackItemObject,
            hitPoint,
            GetAttackDirection(),
            DamageType.Physical);

        // 타격 연출은 피해가 막혀도(깨어나기 전 기사의 갑옷 등) 무기가 닿았으면 재생합니다.
        WeaponImpacted?.Invoke(hitPoint, false);

        // 무적처럼 막힌 피해는 명중으로 세지 않습니다. 내구도 소모처럼 결과에 따른 아이템 처리는 무기에 맡기며,
        // 무기가 이 호출 안에서 파괴될 수 있으므로 마지막에 알립니다.
        if (target.Receiver.TryApplyDamage(request, out _) &&
            weapon is IAttackResultReceiver resultReceiver)
        {
            resultReceiver.OnAttackImpactResolved(1);
        }
    }

    /// <summary>
    /// 지금 화면의 무기 자세로 피해 대상 없이 사물에 막히는지 판정하고, 막힌 지점을 돌려줍니다.
    /// 사물 피격 연출은 휘두른 본인이 호스트 판정을 기다리지 않고 바로 보아야 하므로 본인 클라이언트가 호출합니다.
    /// 네트워크 상태는 바꾸지 않습니다.
    /// </summary>
    public bool DetectObjectImpact(out Vector3 impactPoint)
    {
        impactPoint = default;
        if (!IsHitWindowOpen ||
            inventory == null ||
            !inventory.TryGetActiveCarryItem(out NetworkObject itemObject) ||
            !itemObject.TryGetComponent(out IAttackItem weapon))
        {
            return false;
        }

        return OverlapHitbox(weapon, hitTargets, out _, out impactPoint) &&
               hitTargets.Count == 0;
    }

    private bool TryGetActiveAttackWeapon(out IAttackItem weapon)
    {
        weapon = null;
        return AttackItemObject != null &&
               AttackItemObject.TryGetComponent(out IInventoryItemState item) &&
               AttackItemObject.TryGetComponent(out weapon) &&
               IsValidActiveWeapon(item, weapon);
    }

    private bool IsValidActiveWeapon(
        IInventoryItemState item,
        IAttackItem weapon)
    {
        return item != null &&
               weapon != null &&
               inventory != null &&
               item.ItemObject != null &&
               item.Location == ItemLocation.Carry &&
               item.ContainerObject == Object &&
               inventory.IsActiveCarryItem(item.ItemObject);
    }

    /// <summary>
    /// 무기 히트박스 캡슐과 겹치는 것을 모읍니다. 캐릭터는 피해 대상으로 모으고,
    /// 벽·문 같은 사물에 닿으면 막힌 것으로 봅니다.
    /// blockPoint는 사물에 처음 막힌 지점이며, 그런 사물이 없으면 캡슐 중심입니다.
    /// </summary>
    private bool OverlapHitbox(
        IAttackItem weapon,
        List<(DamageTarget Target, Collider Collider)> targets,
        out Vector3 center,
        out Vector3 blockPoint)
    {
        targets.Clear();
        center = default;
        blockPoint = default;
        if (!weapon.TryGetHitCapsule(out Vector3 start, out Vector3 end, out float radius))
        {
            return false;
        }

        center = (start + end) * 0.5f;
        blockPoint = center;
        bool hasBlockPoint = false;
        int hitCount = QueryOverlap(start, end, radius);

        NetworkObject heldObject = null;
        if (inventory != null)
        {
            inventory.TryGetActiveCarryItem(out heldObject);
        }

        bool isBlocked = false;
        for (int index = 0; index < hitCount; index++)
        {
            Collider hitCollider = hitBuffer[index];
            if (hitCollider == null ||
                hitCollider.transform.IsChildOf(transform) ||
                (heldObject != null &&
                 hitCollider.transform.IsChildOf(heldObject.transform)))
            {
                continue;
            }

            if (DamageTargetResolver.TryResolve(hitCollider, out DamageTarget target))
            {
                if (target.RootObject != Object)
                {
                    targets.Add((target, hitCollider));
                }

                continue;
            }

            // 상호작용 영역 같은 트리거는 무기가 부딪히는 사물이 아닙니다.
            if (!hitCollider.isTrigger)
            {
                isBlocked = true;
                if (!hasBlockPoint)
                {
                    hasBlockPoint = true;
                    blockPoint = ResolveBlockPoint(hitCollider, start, end, radius);
                }
            }
        }

        return isBlocked;
    }

    /// <summary>
    /// 무기가 사물에 닿은 지점을 구합니다. 날을 따라 손잡이에서 끝으로 쏜 광선이 사물에 닿는 점을 쓰고,
    /// 날 옆면으로 스쳐 광선이 닿지 않으면 캡슐 중심에서 가장 가까운 점을 씁니다.
    /// 오목한 MeshCollider는 가장 가까운 점을 구할 수 없어 캡슐 중심을 씁니다.
    /// </summary>
    private static Vector3 ResolveBlockPoint(
        Collider blocker,
        Vector3 start,
        Vector3 end,
        float radius)
    {
        Vector3 axis = end - start;
        float length = axis.magnitude;
        if (length > Mathf.Epsilon &&
            blocker.Raycast(new Ray(start, axis / length), out RaycastHit hit, length + radius))
        {
            return hit.point;
        }

        Vector3 center = (start + end) * 0.5f;
        return blocker is MeshCollider { convex: false }
            ? center
            : blocker.ClosestPoint(center);
    }

    private int QueryOverlap(Vector3 start, Vector3 end, float radius)
    {
        while (true)
        {
            int hitCount = Physics.OverlapCapsuleNonAlloc(
                start,
                end,
                radius,
                hitBuffer,
                attackLayerMask,
                QueryTriggerInteraction.Collide);
            if (hitCount < hitBuffer.Length)
            {
                return hitCount;
            }

            System.Array.Resize(ref hitBuffer, hitBuffer.Length * 2);
        }
    }

    // 피해 방향은 시뮬레이션 틱의 시선을 씁니다. 스폰 전에는 몸의 수평 방향을 씁니다.
    private Vector3 GetAttackDirection()
    {
        if (look != null && look.Object != null && look.Object.IsValid)
        {
            return look.SimulationViewRotation * Vector3.forward;
        }

        Vector3 direction = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        return direction.sqrMagnitude > Mathf.Epsilon
            ? direction.normalized
            : Vector3.forward;
    }

    /// <summary>
    /// 몬스터에게 붙잡힐 때처럼 State Authority가 진행 중인 휘두르기를 즉시 끝냅니다.
    /// </summary>
    internal void ForceEndAttack()
    {
        if (HasStateAuthority && status != null && status.IsAttacking)
        {
            EndAttack();
        }
    }

    private void EndAttack()
    {
        if (status != null)
        {
            status.IsAttacking = false;
        }

        ClearAttackState();
        CloseHitWindow();
    }

    private void ClearAttackState()
    {
        AttackTimer = default;
        AttackItemObject = null;
    }

    private void OnDrawGizmosSelected()
    {
        if (Object == null ||
            !Object.IsValid ||
            inventory == null ||
            !inventory.TryGetActiveCarryItem(out NetworkObject itemObject) ||
            !itemObject.TryGetComponent(out IAttackItem weapon) ||
            !weapon.TryGetHitCapsule(out Vector3 start, out Vector3 end, out float radius))
        {
            return;
        }

        Color previousColor = Gizmos.color;
        Gizmos.color = HitboxGizmoColor;
        Gizmos.DrawWireSphere(start, radius);
        Gizmos.DrawWireSphere(end, radius);
        Gizmos.DrawLine(start, end);
        Gizmos.color = previousColor;
    }
}

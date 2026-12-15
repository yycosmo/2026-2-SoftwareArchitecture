using UnityEngine;

/// <summary>
/// 공격 가능한 무기 아이템의 베이스입니다.
/// 공격력과 공격속도는 WeaponItemDefinition을 참조해 사용합니다.
/// </summary>
[DisallowMultipleComponent]
public class WeaponItem : InventoryItem,
    IAttackItem,
    IPrimaryItemAction,
    IAttackResultReceiver
{
    [Header("타격 판정")]
    [Tooltip("휘두를 때 닿는 범위를 정의하는 캡슐입니다. 모양만 읽으므로 꺼 두어 월드 물리에 잡히지 않게 합니다.")]
    [SerializeField] private CapsuleCollider hitbox;

    private WeaponItemDefinition WeaponDefinition =>
        Definition as WeaponItemDefinition;

    /// <summary>
    /// 무기의 공격력을 반환합니다.
    /// </summary>
    public float AttackPower => WeaponDefinition != null
        ? WeaponDefinition.AttackPower
        : 0f;

    /// <summary>
    /// 무기의 공격속도를 반환합니다.
    /// </summary>
    public float AttackSpeed => WeaponDefinition != null
        ? WeaponDefinition.AttackSpeed
        : 0f;

    /// <summary>
    /// 공격 사이의 대기 시간을 반환합니다.
    /// </summary>
    public float AttackInterval => WeaponDefinition != null
        ? WeaponDefinition.AttackInterval
        : 0f;

    // 손에서는 무기 Pose 회전을 그대로 쓰므로, 내려놓을 때도 앞면을 돌리지 않고 시선 방향을 따릅니다.
    public override Quaternion CarryFacing => Quaternion.identity;

    /// <summary>
    /// 히트박스 캡슐의 현재 월드 모양을 CapsuleCollider와 같은 규칙(축 방향 스케일, 반지름은 나머지 축의 큰 값)으로 계산합니다.
    /// </summary>
    public bool TryGetHitCapsule(out Vector3 start, out Vector3 end, out float radius)
    {
        start = default;
        end = default;
        radius = 0f;
        if (hitbox == null)
        {
            return false;
        }

        Transform hitboxTransform = hitbox.transform;
        Vector3 scale = hitboxTransform.lossyScale;
        Vector3 localAxis;
        float axisScale;
        switch (hitbox.direction)
        {
            case 0:
                localAxis = Vector3.right;
                axisScale = Mathf.Abs(scale.x);
                radius = hitbox.radius * Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                break;
            case 1:
                localAxis = Vector3.up;
                axisScale = Mathf.Abs(scale.y);
                radius = hitbox.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                break;
            default:
                localAxis = Vector3.forward;
                axisScale = Mathf.Abs(scale.z);
                radius = hitbox.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
                break;
        }

        float halfSegment = Mathf.Max(0f, hitbox.height * axisScale * 0.5f - radius);
        Vector3 center = hitboxTransform.TransformPoint(hitbox.center);
        Vector3 worldAxis = hitboxTransform.TransformDirection(localAxis);
        start = center - worldAxis * halfSegment;
        end = center + worldAxis * halfSegment;
        return true;
    }

    /// <summary>
    /// 휘두르기는 플레이어의 전투 상태만 바꾸므로 State Authority를 요구하지 않습니다.
    /// 입력 권한 클라이언트도 같은 틱에 공격을 시작해 공격 중 이동 속도를 호스트와 같게 예측합니다.
    /// </summary>
    public bool CanExecute(ItemActionContext context)
    {
        return context.UserObject != null &&
               context.Inventory != null &&
               context.Combat != null &&
               context.ActiveItemObject == Object &&
               Location == ItemLocation.Carry &&
               ContainerObject == context.UserObject;
    }

    public void Execute(ItemActionContext context)
    {
        if (CanExecute(context))
        {
            context.Combat.WeaponAttack(this, this);
        }
    }

    /// <summary>
    /// 호스트에서 히트박스가 대상에 닿은 틱마다 피해를 준 대상 수만큼 내구도를 소모합니다.
    /// 고갈 시 처리(사용 불가 또는 파괴)는 ItemDurability가 정의 설정에 따라 수행합니다.
    /// </summary>
    public void OnAttackImpactResolved(int appliedHitCount)
    {
        if (!HasStateAuthority ||
            appliedHitCount <= 0 ||
            WeaponDefinition == null ||
            !TryGetComponent(out ItemDurability durability))
        {
            return;
        }

        durability.TryConsume(
            WeaponDefinition.DurabilityCostPerHit * appliedHitCount);
    }

    public override ItemCarryPose CarryPose => ItemCarryPose.Weapon;
}

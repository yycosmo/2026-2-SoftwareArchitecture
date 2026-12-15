using Fusion;
using UnityEngine;

public enum MonsterAttackPhase : byte
{
    Idle,
    Windup,
    Recovery
}

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkHealth), typeof(CapsuleCollider))]
public sealed class MonsterAttack : NetworkBehaviour
{
    private IHealthState monsterHealth;
    private ILifeEventSource monsterLifeEvents;
    private IMonsterDefinitionSource definitionSource;
    private CapsuleCollider bodyCollider;

    private float attackRange = 1.6f;
    private float hitRange = 1.6f;
    private int attackDamage = 25;
    private AttackKind attackKind = AttackKind.Strike;
    private float attackWindup = 0.4f;
    private float attackDuration = 1.5f;
    private float attackCooldown = 0.2f;
    private float attackSpeedMultiplier = 1f;
    private float nightAttackSpeedMultiplier = 1f;

    [Header("디버그")]
    [Tooltip("공격 시작, 적중과 빗나감 결과를 Console에 출력합니다.")]
    [SerializeField] private bool enableDebugLogs;

    [Networked] public int AttackSequence { get; private set; }
    [Networked] public MonsterAttackPhase Phase { get; private set; }
    [Networked] public NetworkObject AttackTarget { get; private set; }
    [Networked] public TickTimer WindupTimer { get; private set; }
    [Networked] public TickTimer AttackTimer { get; private set; }
    [Networked] public TickTimer CooldownTimer { get; private set; }

    public bool IsAttacking => Phase != MonsterAttackPhase.Idle;

    public float AttackRange => attackRange * HorizontalScale;
    /// <summary>선딜이 끝나는 순간 피해를 줄 수 있는 거리입니다. 공격 사거리 이상입니다.</summary>
    public float HitRange => hitRange * HorizontalScale;

    private float HorizontalScale
    {
        get
        {
            Vector3 worldScale = transform.lossyScale;
            return Mathf.Max(
                Mathf.Abs(worldScale.x),
                Mathf.Abs(worldScale.z));
        }
    }
    /// <summary>
    /// 지금의 공격 속도 배율입니다. 밤이 깊을수록 낮 값에서 밤 끝 값으로 올라가며, 선딜과 동작 길이를 이 값으로 나눕니다.
    /// </summary>
    public float SpeedMultiplier =>
        Mathf.Lerp(
            attackSpeedMultiplier,
            nightAttackSpeedMultiplier,
            definitionSource?.NightProgress ?? 0f);

    public float AttackDuration =>
        Mathf.Max(attackWindup, attackDuration) / SpeedMultiplier;

    private void Awake()
    {
        EnsureReferences();
        ApplyDefinition();
    }

    public override void Spawned()
    {
        EnsureReferences();
        ApplyDefinition();
        if (monsterLifeEvents != null)
        {
            monsterLifeEvents.Died -= HandleDied;
            monsterLifeEvents.Died += HandleDied;
        }

        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            AttackSequence = 0;
            CancelAttack(true);
        }
    }

    private void OnDisable()
    {
        if (monsterLifeEvents != null)
        {
            monsterLifeEvents.Died -= HandleDied;
        }
    }

    private void OnValidate()
    {
        EnsureReferences();
        ApplyDefinition();
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        if (monsterHealth == null || !monsterHealth.IsAlive)
        {
            CancelAttack(true);
            return;
        }
    }

    public bool IsTargetInRange(NetworkObject target)
    {
        return IsTargetWithin(target, AttackRange);
    }

    public bool IsTargetInHitRange(NetworkObject target)
    {
        return IsTargetWithin(target, HitRange);
    }

    private bool IsTargetWithin(NetworkObject target, float range)
    {
        if (target == null || !target.IsValid)
        {
            return false;
        }

        Vector3 offset = target.transform.position - transform.position;
        offset.y = 0f;
        return offset.sqrMagnitude <= range * range &&
               IsWithinAttackHeight(target);
    }

    // 거리는 수평으로 재고, 높이는 몬스터 무릎(몸 높이 1/4)~머리 사이에 대상 몸(발~머리)이 걸쳐야 닿습니다.
    // 가구·계단 위아래 대상은 닿고, 발밑 멀리 있거나 위·아래층에 있는 대상은 닿지 않습니다.
    private bool IsWithinAttackHeight(NetworkObject target)
    {
        if (!target.TryGetComponent(out CharacterController targetBody))
        {
            return false;
        }

        float monsterCenter = transform.TransformPoint(bodyCollider.center).y;
        float monsterHalfHeight =
            bodyCollider.height * 0.5f * Mathf.Abs(transform.lossyScale.y);
        float monsterKnee = monsterCenter - monsterHalfHeight * 0.5f;
        float monsterHead = monsterCenter + monsterHalfHeight;
        float targetCenter = target.transform.TransformPoint(targetBody.center).y;
        float targetHalfHeight =
            targetBody.height * 0.5f * Mathf.Abs(target.transform.lossyScale.y);
        return targetCenter - targetHalfHeight <= monsterHead &&
               targetCenter + targetHalfHeight >= monsterKnee;
    }

    public bool TryStartAttack(NetworkObject target)
    {
        if (!HasStateAuthority ||
            IsAttacking ||
            monsterHealth == null ||
            !monsterHealth.IsAlive ||
            !CooldownTimer.ExpiredOrNotRunning(Runner) ||
            !IsTargetInRange(target))
        {
            return false;
        }

        Phase = MonsterAttackPhase.Windup;
        AttackSequence++;
        AttackTarget = target;
        float effectiveAttackDuration = AttackDuration;
        WindupTimer = TickTimer.CreateFromSeconds(
            Runner,
            attackWindup / SpeedMultiplier);
        AttackTimer = TickTimer.CreateFromSeconds(
            Runner,
            effectiveAttackDuration);
        CooldownTimer = TickTimer.CreateFromSeconds(
            Runner,
            effectiveAttackDuration + attackCooldown);

        if (enableDebugLogs)
        {
            Debug.Log($"{name}: {target.name} 공격을 준비합니다.", this);
        }

        return true;
    }

    public bool TryResolveAttack(bool canHit)
    {
        if (!HasStateAuthority || !IsAttacking)
        {
            return false;
        }

        bool hit = false;
        if (Phase == MonsterAttackPhase.Windup)
        {
            if (!WindupTimer.Expired(Runner))
            {
                return false;
            }

            NetworkObject target = AttackTarget;
            if (canHit && IsTargetInHitRange(target))
            {
                if (DamageTargetResolver.TryResolve(
                        target,
                        out DamageTarget damageTarget) &&
                    damageTarget.RootObject != Object)
                {
                    Vector3 direction =
                        damageTarget.TargetTransform.position - transform.position;
                    DamageRequest request = new(
                        attackDamage,
                        Object,
                        Object,
                        damageTarget.TargetTransform.position,
                        direction.sqrMagnitude > Mathf.Epsilon
                            ? direction.normalized
                            : transform.forward,
                        DamageType.Physical,
                        attackKind);
                    hit = damageTarget.Receiver.TryApplyDamage(
                        request,
                        out _);
                }
            }

            Phase = MonsterAttackPhase.Recovery;
            WindupTimer = default;

            if (enableDebugLogs)
            {
                Debug.Log($"{name}: 공격 {(hit ? "적중" : "빗나감")}", this);
            }
        }

        if (AttackTimer.ExpiredOrNotRunning(Runner))
        {
            CancelAttack(false);
        }

        return hit;
    }

    /// <summary>
    /// 공격을 끝냅니다. clearCooldown이 false면 공격 시작 때 걸린 긴 타이머 대신 설정의 AttackCooldown만 남겨,
    /// 피격·표적 상실로 중단된 공격이 동작 길이만큼 재시도를 막지 않게 합니다.
    /// </summary>
    public void CancelAttack(bool clearCooldown)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        Phase = MonsterAttackPhase.Idle;
        AttackTarget = null;
        WindupTimer = default;
        AttackTimer = default;
        CooldownTimer = clearCooldown
            ? default
            : TickTimer.CreateFromSeconds(Runner, attackCooldown);
    }

    private void HandleDied()
    {
        if (HasStateAuthority)
        {
            CancelAttack(true);
        }
    }

    private void EnsureReferences()
    {
        if (monsterHealth == null)
        {
            monsterHealth = GetComponent<IHealthState>();
            monsterLifeEvents = GetComponent<ILifeEventSource>();
        }

        if (definitionSource == null)
        {
            definitionSource = GetComponent<IMonsterDefinitionSource>();
        }

        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<CapsuleCollider>();
        }
    }

    private void ApplyDefinition()
    {
        MonsterAttackConfig config = definitionSource?.Definition?.Attack;
        if (config == null)
        {
            return;
        }

        attackRange = Mathf.Max(0f, config.AttackRange);
        hitRange = Mathf.Max(attackRange, config.HitRange);
        attackDamage = Mathf.Max(0, config.AttackDamage);
        attackKind = config.AttackKind;
        attackWindup = Mathf.Max(0f, config.AttackWindup);
        attackDuration = Mathf.Max(0f, config.AttackDuration);
        attackCooldown = Mathf.Max(0f, config.AttackCooldown);
        attackSpeedMultiplier = Mathf.Max(0.01f, config.AttackSpeedMultiplier);
        nightAttackSpeedMultiplier = Mathf.Max(0.01f, config.NightAttackSpeedMultiplier);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, AttackRange);
    }
}

using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(
    typeof(PlayerStatus),
    typeof(NetworkHealth),
    typeof(CharacterController))]
public sealed class PlayerDamageResponse : NetworkBehaviour,
    IDamageGate,
    IDamageReaction
{
    [Networked] private TickTimer InvulnerabilityTimer { get; set; }
    [Networked] private NetworkObject CollisionIgnoredMonster { get; set; }
    [Networked] private TickTimer CollisionPassThroughTimer { get; set; }

    private PlayerStatus status;
    private NetworkHealth health;
    private CharacterController characterController;
    private Collider locallyIgnoredMonsterCollider;

    private void Awake()
    {
        EnsureReferences();
    }

    private void OnEnable()
    {
        EnsureReferences();
        SubscribeHealthEvents();
    }

    private void OnDisable()
    {
        UnsubscribeHealthEvents();
        RestoreLocalMonsterCollision();
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    public override void Spawned()
    {
        EnsureReferences();
        SubscribeHealthEvents();
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            InvulnerabilityTimer = default;
            CollisionIgnoredMonster = null;
            CollisionPassThroughTimer = default;
        }

        ApplyMonsterCollisionPassThrough();
    }

    public override void FixedUpdateNetwork()
    {
        if (HasStateAuthority)
        {
            if (status == null || status.IsBoarded ||
                health == null || !health.IsAlive)
            {
                ClearProtection();
            }
            else
            {
                UpdateMonsterCollisionPassThrough();
            }
        }

        ApplyMonsterCollisionPassThrough();
    }

    public override void Render()
    {
        ApplyMonsterCollisionPassThrough();
    }

    public bool CanReceiveDamage(
        in DamageRequest request,
        out DamageRejectReason rejectReason)
    {
        bool canReceiveDamage;
        if (status != null && status.IsHeld)
        {
            // 붙잡힌 동안(일어날 때까지)은 붙잡은 몬스터의 피해만, 무적 시간과 무관하게 받습니다.
            canReceiveDamage =
                request.Instigator != null &&
                request.Instigator == status.HeldBy;
        }
        else if (request.Type == DamageType.Fall)
        {
            // 낙하 피해는 몬스터 공격과 별개라 피격 후 무적과 관계없이 받습니다.
            canReceiveDamage = status != null && !status.IsBoarded;
        }
        else
        {
            // 공격자가 몬스터든 다른 플레이어든 같은 조건으로 피해를 받습니다.
            canReceiveDamage =
                status != null &&
                !status.IsBoarded &&
                InvulnerabilityTimer.ExpiredOrNotRunning(Runner);
        }

        rejectReason = canReceiveDamage
            ? DamageRejectReason.None
            : DamageRejectReason.Blocked;
        return canReceiveDamage;
    }

    public void OnDamageApplied(in DamageResult result)
    {
        if (!HasStateAuthority)
        {
            return;
        }

        if (result.WasFatal)
        {
            ClearProtection();
            return;
        }

        // 낙하 피해는 무적 시간을 새로 주지 않아, 떨어진 직후에도 몬스터 공격을 그대로 받습니다.
        if (result.Request.Type == DamageType.Fall)
        {
            return;
        }

        float duration = status != null
            ? status.DamageInvincibilityDuration
            : 0f;
        InvulnerabilityTimer = TickTimer.CreateFromSeconds(
            Runner,
            duration);
        TryStartMonsterCollisionPassThrough(
            result.Request.Instigator,
            duration);
    }

    private void HandleDied()
    {
        if (HasStateAuthority)
        {
            ClearProtection();
        }
    }

    private void TryStartMonsterCollisionPassThrough(
        NetworkObject attacker,
        float duration)
    {
        if (attacker == null ||
            !attacker.TryGetComponent(out IMonsterCollisionSource source) ||
            source.MonsterObject != attacker ||
            !source.IsAlive)
        {
            return;
        }

        // 통과 중인 다른 몬스터와 아직 겹쳐 있으면 그 통과를 유지합니다. 겹친 채 충돌을 되살리면
        // CharacterController가 겹침을 풀며 플레이어를 밀어냅니다. 새 공격자는 통과 대상이 아니라 몸 앞에서 멈춥니다.
        if (CollisionIgnoredMonster != null &&
            CollisionIgnoredMonster != attacker &&
            TryGetMonsterSource(CollisionIgnoredMonster, out IMonsterCollisionSource ignoredSource) &&
            AreCollidersOverlapping(characterController, ignoredSource.CollisionCollider))
        {
            return;
        }

        CollisionIgnoredMonster = attacker;
        CollisionPassThroughTimer = TickTimer.CreateFromSeconds(
            Runner,
            Mathf.Max(0f, duration));
        ApplyMonsterCollisionPassThrough();
    }

    private void UpdateMonsterCollisionPassThrough()
    {
        if (CollisionIgnoredMonster == null)
        {
            CollisionPassThroughTimer = default;
            return;
        }

        if (!TryGetMonsterSource(
                CollisionIgnoredMonster,
                out IMonsterCollisionSource source) ||
            !source.IsAlive)
        {
            ClearMonsterCollisionPassThrough();
            return;
        }

        if (!CollisionPassThroughTimer.ExpiredOrNotRunning(Runner) ||
            AreCollidersOverlapping(
                characterController,
                source.CollisionCollider))
        {
            return;
        }

        ClearMonsterCollisionPassThrough();
    }

    private void ClearProtection()
    {
        if (!HasStateAuthority)
        {
            return;
        }

        InvulnerabilityTimer = default;
        ClearMonsterCollisionPassThrough();
    }

    private void ClearMonsterCollisionPassThrough()
    {
        CollisionIgnoredMonster = null;
        CollisionPassThroughTimer = default;
        ApplyMonsterCollisionPassThrough();
    }

    private void ApplyMonsterCollisionPassThrough()
    {
        Collider targetMonsterCollider = null;
        // 붙잡힌 동안은 몸이 손을 따라 움직이므로 붙잡은 몬스터의 몸과 부딪히지 않게 합니다.
        if (health != null &&
            health.IsAlive &&
            status != null &&
            !status.IsBoarded &&
            characterController != null &&
            characterController.enabled &&
            TryGetMonsterSource(
                status.IsHeld ? status.HeldBy : CollisionIgnoredMonster,
                out IMonsterCollisionSource source))
        {
            targetMonsterCollider = source.CollisionCollider;
        }

        if (locallyIgnoredMonsterCollider == targetMonsterCollider)
        {
            return;
        }

        RestoreLocalMonsterCollision();
        if (targetMonsterCollider == null)
        {
            return;
        }

        Physics.IgnoreCollision(
            characterController,
            targetMonsterCollider,
            true);
        locallyIgnoredMonsterCollider = targetMonsterCollider;
    }

    private void RestoreLocalMonsterCollision()
    {
        if (characterController != null &&
            locallyIgnoredMonsterCollider != null)
        {
            Physics.IgnoreCollision(
                characterController,
                locallyIgnoredMonsterCollider,
                false);
        }

        locallyIgnoredMonsterCollider = null;
    }

    private void EnsureReferences()
    {
        if (status == null)
        {
            status = GetComponent<PlayerStatus>();
        }

        if (health == null)
        {
            health = GetComponent<NetworkHealth>();
        }

        if (characterController == null)
        {
            characterController = GetComponent<CharacterController>();
        }
    }

    private void SubscribeHealthEvents()
    {
        if (health == null)
        {
            return;
        }

        health.Died -= HandleDied;
        health.Died += HandleDied;
    }

    private void UnsubscribeHealthEvents()
    {
        if (health != null)
        {
            health.Died -= HandleDied;
        }
    }

    private static bool TryGetMonsterSource(
        NetworkObject monsterObject,
        out IMonsterCollisionSource source)
    {
        source = null;
        if (monsterObject == null ||
            !monsterObject.TryGetComponent(out source) ||
            source.MonsterObject != monsterObject)
        {
            return false;
        }

        Collider monsterCollider = source.CollisionCollider;
        return monsterCollider != null &&
               monsterCollider.enabled &&
               monsterCollider.gameObject.activeInHierarchy;
    }

    private static bool AreCollidersOverlapping(
        Collider firstCollider,
        Collider secondCollider)
    {
        return firstCollider != null &&
               secondCollider != null &&
               firstCollider.enabled &&
               secondCollider.enabled &&
               firstCollider.bounds.Intersects(secondCollider.bounds);
    }
}

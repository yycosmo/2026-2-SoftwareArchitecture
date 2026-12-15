using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkLifeState))]
public sealed class NetworkHealth : NetworkBehaviour,
    IDamageable,
    IHealthState,
    IDamageEventSource,
    ILifeEventSource
{
    [Networked] public int CurrentHealth { get; private set; }
    [Networked] public int MaxHealth { get; private set; }
    /// <summary>
    /// 마지막으로 죽게 한 공격의 수평 방향(정규화)입니다. 사망과 같은 틱에 복제되므로 클라이언트마다
    /// 따로 계산하는 사망 연출이 같은 방향으로 쓰러질 수 있습니다. 공격 없이 죽었으면 0입니다.
    /// </summary>
    [Networked] public Vector3 FatalHitDirection { get; private set; }

    private readonly List<IDamageGate> damageGates = new();
    private readonly List<IDamageReaction> damageReactions = new();
    private NetworkLifeState lifeState;
    private IHealthConfigSource configSource;

    public NetworkObject DamageableObject => Object;
    public bool IsDead => lifeState != null && lifeState.IsDead;
    public bool IsAlive => lifeState != null && lifeState.IsAlive;

    public event Action<DamageResult> Damaged;
    public event Action Died;

    private void Awake()
    {
        EnsureReferences();
        CacheExtensions();
    }

    public override void Spawned()
    {
        EnsureReferences();
        CacheExtensions();
        // [호스트 승계] 복원 스폰(NetworkObject.IsResume)이면 스냅샷에서 복사한 값을 초기값으로 덮어쓰지 않습니다.
        if (!HasStateAuthority || Object.IsResume)
        {
            return;
        }

        int configuredMaxHealth = configSource != null
            ? configSource.MaxHealth
            : 1;
        if (configSource == null)
        {
            Debug.LogError(
                $"{nameof(NetworkHealth)}: 최대 체력 설정 공급자가 없습니다.",
                this);
        }

        MaxHealth = Mathf.Max(1, configuredMaxHealth);
        CurrentHealth = MaxHealth;
    }

    private void OnValidate()
    {
        EnsureReferences();
        CacheExtensions();
    }

    public bool TryApplyDamage(
        in DamageRequest request,
        out DamageResult result)
    {
        if (!HasStateAuthority)
        {
            result = CreateRejectedResult(
                request,
                DamageRejectReason.NoStateAuthority);
            return false;
        }

        if (request.Amount <= 0)
        {
            result = CreateRejectedResult(
                request,
                DamageRejectReason.InvalidAmount);
            return false;
        }

        if (!IsAlive)
        {
            result = CreateRejectedResult(
                request,
                DamageRejectReason.Dead);
            return false;
        }

        foreach (IDamageGate gate in damageGates)
        {
            Component gateComponent = gate as Component;
            if (gateComponent == null)
            {
                continue;
            }

            if (gate.CanReceiveDamage(request, out DamageRejectReason reason))
            {
                continue;
            }

            result = CreateRejectedResult(
                request,
                reason == DamageRejectReason.None
                    ? DamageRejectReason.Blocked
                    : reason);
            return false;
        }

        int previousHealth = CurrentHealth;
        int nextHealth = Mathf.Max(0, previousHealth - request.Amount);
        bool wasFatal = nextHealth <= 0;
        if (wasFatal && (lifeState == null || !lifeState.TryDie()))
        {
            result = CreateRejectedResult(request, DamageRejectReason.Dead);
            return false;
        }

        if (wasFatal)
        {
            Vector3 fatalDirection = request.Direction;
            fatalDirection.y = 0f;
            FatalHitDirection = fatalDirection.sqrMagnitude > Mathf.Epsilon
                ? fatalDirection.normalized
                : Vector3.zero;
        }

        CurrentHealth = nextHealth;
        result = new DamageResult(
            request,
            Object,
            previousHealth - nextHealth,
            nextHealth,
            wasFatal,
            DamageRejectReason.None);

        if (!wasFatal)
        {
            Damaged?.Invoke(result);
        }

        foreach (IDamageReaction reaction in damageReactions)
        {
            Component reactionComponent = reaction as Component;
            if (reactionComponent != null)
            {
                reaction.OnDamageApplied(result);
            }
        }

        if (wasFatal)
        {
            Died?.Invoke();
        }

        return true;
    }

    public bool TryKill()
    {
        if (!HasStateAuthority || !IsAlive || lifeState == null ||
            !lifeState.TryDie())
        {
            return false;
        }

        CurrentHealth = 0;
        FatalHitDirection = Vector3.zero;
        Died?.Invoke();
        return true;
    }

    /// <summary>
    /// State Authority에서 생성 직후 처음부터 사망 상태로 둡니다. 죽은 사건이 아니라 초기 상태이므로
    /// Died 이벤트(사망 연출)는 발생시키지 않습니다.
    /// </summary>
    public bool TryStartDead()
    {
        if (!HasStateAuthority || !IsAlive || lifeState == null ||
            !lifeState.TryDie())
        {
            return false;
        }

        CurrentHealth = 0;
        FatalHitDirection = Vector3.zero;
        return true;
    }

    internal bool TryRestoreFullHealth()
    {
        if (!HasStateAuthority || !IsAlive)
        {
            return false;
        }

        CurrentHealth = Mathf.Max(1, MaxHealth);
        return true;
    }

    private DamageResult CreateRejectedResult(
        in DamageRequest request,
        DamageRejectReason reason)
    {
        return new DamageResult(
            request,
            Object,
            0,
            CurrentHealth,
            false,
            reason);
    }

    private void EnsureReferences()
    {
        if (lifeState == null)
        {
            lifeState = GetComponent<NetworkLifeState>();
        }

        if (configSource == null)
        {
            configSource = GetComponent<IHealthConfigSource>();
        }
    }

    private void CacheExtensions()
    {
        damageGates.Clear();
        damageReactions.Clear();

        MonoBehaviour[] behaviours = GetComponents<MonoBehaviour>();
        foreach (MonoBehaviour behaviour in behaviours)
        {
            if (behaviour is IDamageGate gate)
            {
                damageGates.Add(gate);
            }

            if (behaviour is IDamageReaction reaction)
            {
                damageReactions.Add(reaction);
            }
        }
    }
}

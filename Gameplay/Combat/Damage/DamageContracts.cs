using System;
using Fusion;
using UnityEngine;

public enum DamageType : byte
{
    Physical,
    Environment,
    // 높은 곳에서 떨어져 착지할 때 받는 피해입니다. 피격 후 무적과 관계없이 받고 무적을 새로 주지 않습니다.
    Fall
}

/// <summary>
/// 피해를 주는 공격의 방식입니다. 맞은 쪽은 이 값으로 피격 연출을 고릅니다.
/// </summary>
public enum AttackKind : byte
{
    Strike,
    Grab
}

public enum DamageRejectReason : byte
{
    None,
    InvalidAmount,
    NoStateAuthority,
    Dead,
    Blocked
}

public readonly struct DamageRequest
{
    public DamageRequest(
        int amount,
        NetworkObject instigator,
        NetworkObject source,
        Vector3 hitPoint,
        Vector3 direction,
        DamageType type = DamageType.Physical,
        AttackKind attackKind = AttackKind.Strike,
        Vector3 launchVelocity = default,
        Vector3 launchAngularVelocity = default)
    {
        Amount = amount;
        Instigator = instigator;
        Source = source;
        HitPoint = hitPoint;
        Direction = direction;
        Type = type;
        AttackKind = attackKind;
        LaunchVelocity = launchVelocity;
        LaunchAngularVelocity = launchAngularVelocity;
    }

    public int Amount { get; }
    public NetworkObject Instigator { get; }
    public NetworkObject Source { get; }
    public Vector3 HitPoint { get; }
    public Vector3 Direction { get; }
    public DamageType Type { get; }
    public AttackKind AttackKind { get; }

    /// <summary>
    /// 치명타일 때 래그돌에 줄 초기 속도(m/s)입니다. 0이면 받는 쪽의 기본 사망 넉백을 씁니다.
    /// </summary>
    public Vector3 LaunchVelocity { get; }

    /// <summary>
    /// 치명타일 때 래그돌이 몸 전체로 돌 각속도(rad/s)입니다. LaunchVelocity와 함께 씁니다.
    /// </summary>
    public Vector3 LaunchAngularVelocity { get; }
}

public readonly struct DamageResult
{
    public DamageResult(
        DamageRequest request,
        NetworkObject target,
        int appliedAmount,
        int remainingHealth,
        bool wasFatal,
        DamageRejectReason rejectReason)
    {
        Request = request;
        Target = target;
        AppliedAmount = appliedAmount;
        RemainingHealth = remainingHealth;
        WasFatal = wasFatal;
        RejectReason = rejectReason;
    }

    public DamageRequest Request { get; }
    public NetworkObject Target { get; }
    public int AppliedAmount { get; }
    public int RemainingHealth { get; }
    public bool WasFatal { get; }
    public DamageRejectReason RejectReason { get; }
    public bool Applied => RejectReason == DamageRejectReason.None && AppliedAmount > 0;
}

public interface IDamageable
{
    NetworkObject DamageableObject { get; }

    bool TryApplyDamage(
        in DamageRequest request,
        out DamageResult result);
}

public interface IHealthState
{
    int CurrentHealth { get; }
    int MaxHealth { get; }
    bool IsAlive { get; }
    bool IsDead { get; }
}

public interface IHealthConfigSource
{
    int MaxHealth { get; }
}

public interface IDamageEventSource
{
    event Action<DamageResult> Damaged;
}

public interface ILifeEventSource
{
    event Action Died;
}

public interface IDamageGate
{
    bool CanReceiveDamage(
        in DamageRequest request,
        out DamageRejectReason rejectReason);
}

public interface IDamageReaction
{
    void OnDamageApplied(in DamageResult result);
}

public interface IReviveable
{
    bool TryRevive();
}

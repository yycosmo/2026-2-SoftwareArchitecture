using Fusion;
using UnityEngine;

public readonly struct DamageTarget
{
    public DamageTarget(
        NetworkObject rootObject,
        Transform targetTransform,
        IDamageable receiver)
    {
        RootObject = rootObject;
        TargetTransform = targetTransform;
        Receiver = receiver;
    }

    public NetworkObject RootObject { get; }
    public Transform TargetTransform { get; }
    public IDamageable Receiver { get; }
    public bool IsValid =>
        RootObject != null &&
        RootObject.IsValid &&
        TargetTransform != null &&
        Receiver != null;
}

public static class DamageTargetResolver
{
    public static bool TryResolve(
        Component hitComponent,
        out DamageTarget target)
    {
        target = default;
        if (hitComponent == null)
        {
            return false;
        }

        IDamageable receiver =
            hitComponent.GetComponentInParent<IDamageable>();
        return TryCreateTarget(receiver, out target);
    }

    public static bool TryResolve(
        NetworkObject targetObject,
        out DamageTarget target)
    {
        target = default;
        if (targetObject == null || !targetObject.IsValid)
        {
            return false;
        }

        IDamageable receiver = targetObject.GetComponent<IDamageable>();
        return TryCreateTarget(receiver, out target);
    }

    private static bool TryCreateTarget(
        IDamageable receiver,
        out DamageTarget target)
    {
        target = default;
        Component receiverComponent = receiver as Component;
        if (receiverComponent == null)
        {
            return false;
        }

        NetworkObject rootObject = receiver.DamageableObject;
        if (rootObject == null || !rootObject.IsValid)
        {
            return false;
        }

        target = new DamageTarget(
            rootObject,
            rootObject.transform,
            receiver);
        return true;
    }
}

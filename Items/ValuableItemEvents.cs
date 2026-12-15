using Fusion;
using System;
using UnityEngine;

public static class ValuableItemEvents
{
    public static event Action<IValuableItem, NetworkObject, Vector3> Collected;

    public static void PublishCollected(
        IValuableItem item,
        NetworkObject collector,
        Vector3 position) =>
        Collected?.Invoke(item, collector, position);
}

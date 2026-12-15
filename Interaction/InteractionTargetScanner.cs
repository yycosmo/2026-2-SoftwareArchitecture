using UnityEngine;

/// <summary>
/// 눈 위치에서 손이 닿는 거리 안의 Collider를 할당 없이 수집합니다.
/// </summary>
internal sealed class InteractionTargetScanner
{
    private const int InitialBufferSize = 32;
    public const int MaximumCapacity = 128;

    private Collider[] colliders = new Collider[InitialBufferSize];

    public bool IsSaturated { get; private set; }

    public int Collect(
        Vector3 origin,
        float radius,
        LayerMask layerMask)
    {
        while (true)
        {
            int colliderCount = Physics.OverlapSphereNonAlloc(
                origin,
                Mathf.Max(0f, radius),
                colliders,
                layerMask,
                QueryTriggerInteraction.Collide);

            if (colliderCount < colliders.Length)
            {
                IsSaturated = false;
                return colliderCount;
            }

            if (colliders.Length >= MaximumCapacity)
            {
                IsSaturated = true;
                return colliderCount;
            }

            int nextSize = Mathf.Min(
                colliders.Length * 2,
                MaximumCapacity);
            colliders = new Collider[nextSize];
        }
    }

    public Collider GetCollider(int index)
    {
        return index >= 0 && index < colliders.Length
            ? colliders[index]
            : null;
    }
}

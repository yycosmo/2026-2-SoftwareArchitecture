using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkHealth), typeof(NetworkLifeState))]
public sealed class ReviveableHealth : MonoBehaviour, IReviveable
{
    private NetworkHealth health;
    private NetworkLifeState lifeState;

    private void Awake()
    {
        EnsureReferences();
    }

    private void OnValidate()
    {
        EnsureReferences();
    }

    public bool TryRevive()
    {
        if (health == null || lifeState == null ||
            !lifeState.TryRevive())
        {
            return false;
        }

        return health.TryRestoreFullHealth();
    }

    private void EnsureReferences()
    {
        if (health == null)
        {
            health = GetComponent<NetworkHealth>();
        }

        if (lifeState == null)
        {
            lifeState = GetComponent<NetworkLifeState>();
        }
    }
}

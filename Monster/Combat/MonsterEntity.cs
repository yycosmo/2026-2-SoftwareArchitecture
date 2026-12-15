using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NetworkHealth))]
public sealed class MonsterEntity : MonoBehaviour, IMonsterCollisionSource
{
    private NetworkObject monsterObject;
    private Collider collisionCollider;
    private IHealthState health;

    public NetworkObject MonsterObject => monsterObject;
    public Collider CollisionCollider => collisionCollider;
    public bool IsAlive => health != null && health.IsAlive;

    private void Awake()
    {
        monsterObject = GetComponent<NetworkObject>();
        collisionCollider = GetComponent<Collider>();
        health = GetComponent<IHealthState>();
    }
}

using Fusion;
using UnityEngine;

/// <summary>
/// 스폰된 뒤 움직이지 않는 오브젝트의 위치와 회전을 스폰 시점에 한 번 복제합니다.
/// Runner.Spawn에 넘긴 위치는 복제되지 않고 NetworkTransform은 매 프레임 transform을 다시 쓰므로,
/// 정적 오브젝트에는 이 컴포넌트를 씁니다. 다른 컴포넌트의 Spawned보다 먼저 적용되도록 NetworkObject 바로 아래에 둡니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class StaticSpawnPose : NetworkBehaviour
{
    [Networked] private Vector3 Position { get; set; }
    [Networked] private Quaternion Rotation { get; set; }

    /// <summary>
    /// [호스트 승계] 스폰 때 기록한 위치입니다. 새 Host가 스냅샷에서 이 오브젝트를 같은 자리에 다시 스폰할 때 읽습니다.
    /// </summary>
    public Vector3 SpawnPosition => Position;

    /// <summary>
    /// [호스트 승계] 스폰 때 기록한 회전입니다.
    /// </summary>
    public Quaternion SpawnRotation => Rotation;

    public override void Spawned()
    {
        // [호스트 승계] 복원 스폰이면 스냅샷에서 복사한 자세가 맞으므로 다시 기록하지 않고 그 자세를 따릅니다.
        if (HasStateAuthority && !Object.IsResume)
        {
            Position = transform.position;
            Rotation = transform.rotation;
            return;
        }

        transform.SetPositionAndRotation(Position, Rotation);
    }
}

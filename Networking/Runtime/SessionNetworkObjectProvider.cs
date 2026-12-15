using Fusion;

/// <summary>
/// 세션 Runner가 쓰는 NetworkObject 공급자입니다. 동작은 Fusion 기본 공급자와 같고, 호스트 승계 때만 다릅니다.
/// [호스트 승계] 기본 공급자는 Runner가 꺼질 때 씬에 배치된 NetworkObject(인게임 시계·매치 상태·탈출 차량·문·조명·생성기 등)의
/// GameObject까지 파괴합니다. 승계로 Runner를 바꿀 때는 Unity 씬이 그대로 열려 있으므로, 새 Runner의 씬 매니저가 같은 씬을 넘겨받으며
/// 이 오브젝트들을 다시 등록할 수 있도록 파괴하지 않고 남겨 둡니다. 다시 등록된 뒤 HostMigrationResumer가 스냅샷 상태를 덮어씁니다.
/// SessionCoordinator가 Runner를 만들 때 붙이고, 승계로 끄기 직전에 KeepSceneObjectsOnShutdown을 켭니다.
/// </summary>
public sealed class SessionNetworkObjectProvider : NetworkObjectProviderDefault
{
    /// <summary>
    /// true면 이 Runner가 꺼질 때 씬 오브젝트를 파괴하지 않습니다. 호스트 승계로 Runner를 바꿀 때만 켭니다.
    /// </summary>
    public bool KeepSceneObjectsOnShutdown { get; set; }

    protected override void DestroySceneObject(
        NetworkRunner runner,
        NetworkSceneObjectId sceneObjectId,
        NetworkObject instance)
    {
        if (KeepSceneObjectsOnShutdown && instance != null)
        {
            return;
        }

        base.DestroySceneObject(runner, sceneObjectId, instance);
    }
}

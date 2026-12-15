using System;
using System.Collections.Generic;
using System.Text;
using Fusion;
using UnityEngine;

/// <summary>
/// [호스트 승계] 새 Host가 된 피어에서 Fusion이 StartGameArgs.HostMigrationResume으로 부르는 복원 단계입니다.
/// 이전 Host가 Photon Cloud에 올려 둔 스냅샷에는 NetworkObject와 [Networked] 상태만 들어 있으므로,
/// 1) 씬에 배치된 오브젝트에는 스냅샷 상태를 덮어쓰고,
/// 2) 실행 중 스폰된 오브젝트는 같은 프리팹으로 다시 스폰하면서 스폰 직전에 상태를 통째로 복사합니다.
///    중첩 NetworkObject(방 안의 조명 등)는 부모를 스폰할 때 같이 생기므로, 부모를 스폰하면서 자식 상태도 복사합니다.
/// 3) 마지막으로 PlayerRebindService가 아바타 주인을 다시 정합니다. 입력 권한(PlayerRef)은 스냅샷에서 이어지지 않기 때문입니다.
/// 스폰된 오브젝트의 Spawned()는 NetworkObject.IsResume으로 복원 스폰인지 알 수 있어, 초기화로 복원값을 덮어쓰지 않게 합니다.
/// </summary>
public static class HostMigrationResumer
{
    /// <summary>
    /// 승계한 Runner에서 아직 스냅샷 복원이 끝나지 않았는지 확인합니다.
    /// 씬 오브젝트는 Runner에 붙을 때 Spawned()가 먼저 불리고, 그 뒤 Resume에서 스냅샷 상태가 덮입니다.
    /// 그 사이에 Host 전용 초기화(새 시드 고르기, 생성 시작 등)를 하면 복원값과 어긋나므로, 이 값이 true인 동안은 미룹니다.
    /// 승계가 아닌 Runner이거나 복원이 끝났으면 false입니다(승계 뒤 새로 불러온 씬의 오브젝트는 평소처럼 초기화).
    /// </summary>
    public static bool IsAwaitingSnapshotRestore(NetworkRunner runner)
    {
        return runner != null &&
               runner.IsResume &&
               runner.TryGetComponent(out PlayerRebindService rebindService) &&
               !rebindService.IsSceneRestoreCompleted;
    }

    /// <summary>
    /// 씬 오브젝트에 스냅샷 상태를 덮어씁니다. 씬 오브젝트가 Runner에 다시 등록된 뒤에만 짝이 나오므로,
    /// Resume 때 하나도 없으면 첫 씬 로드 완료 때(SessionCoordinator) 한 번 더 부릅니다.
    /// </summary>
    public static int RestoreSceneObjects(NetworkRunner runner, StringBuilder details)
    {
        int restoredCount = 0;
        foreach ((NetworkObject sceneObject, NetworkObjectHeaderPtr resumeHeader) in
                 runner.GetResumeSnapshotNetworkSceneObjects())
        {
            try
            {
                sceneObject.CopyStateFrom(resumeHeader);
                restoredCount++;
                details?.AppendLine(
                    $"  씬 {sceneObject.name}: {sceneObject.Id} IsResume={sceneObject.IsResume}");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, sceneObject);
            }
        }

        return restoredCount;
    }

    public static void Resume(NetworkRunner runner)
    {
        float startedAt = Time.realtimeSinceStartup;
        int spawnedCount = 0;
        int skippedNestedCount = 0;
        int failedCount = 0;
        StringBuilder details = new();

        // 1) 씬 오브젝트: 씬을 넘겨받으며 다시 등록된 오브젝트에 스냅샷 상태만 덮어씁니다.
        int sceneObjectCount = RestoreSceneObjects(runner, details);
        PlayerRebindService rebindService = runner.GetComponent<PlayerRebindService>();
        if (sceneObjectCount > 0)
        {
            rebindService?.MarkSceneRestoreCompleted();
        }

        // 2) 실행 중 스폰된 오브젝트: 같은 프리팹으로 다시 스폰하고, 스폰 직전에 이전 상태를 복사합니다.
        // Fusion이 건네는 이전 오브젝트는 복원용 임시 사본(씬에 비활성으로 생성됨)이라, 다 쓰고 나면 지웁니다.
        List<NetworkObject> temporaryObjects = new();
        foreach (NetworkObject resumeObject in runner.GetResumeSnapshotNetworkObjects())
        {
            if (resumeObject == null)
            {
                continue;
            }

            temporaryObjects.Add(resumeObject);

            if (resumeObject.IsNested)
            {
                // 부모를 스폰할 때 함께 생기고 상태도 같이 복사합니다.
                skippedNestedCount++;
                continue;
            }

            try
            {
                ReadPose(resumeObject, out Vector3 position, out Quaternion rotation);
                NetworkId previousId = resumeObject.Id;
                NetworkObject spawned = runner.Spawn(
                    resumeObject,
                    position,
                    rotation,
                    PlayerRef.None,
                    (spawnRunner, spawnedObject) => CopyState(resumeObject, spawnedObject),
                    GetSpawnFlags(resumeObject));
                if (spawned == null)
                {
                    failedCount++;
                    details.AppendLine($"  실패 {resumeObject.name} ({previousId})");
                    continue;
                }

                spawnedCount++;
                details.AppendLine(
                    $"  {spawned.name}: {previousId} → {spawned.Id}{(previousId == spawned.Id ? "" : " (ID 바뀜)")} 위치 {position}");
            }
            catch (Exception exception)
            {
                failedCount++;
                Debug.LogException(exception);
            }
        }

        // 3) 아바타 주인 다시 정하기: 새 Host 자신의 아바타는 바로 돌려주고, 나머지는 재접속 유예를 시작합니다.
        rebindService?.CompleteResume(runner.LocalPlayer);

        // 4) 복원용 임시 사본 정리: Runner에 붙지 않은(IsValid가 아닌) 씬 인스턴스만 지웁니다. 프리팹 에셋이나 실제 오브젝트는 건드리지 않습니다.
        int destroyedTemporaryCount = 0;
        foreach (NetworkObject temporaryObject in temporaryObjects)
        {
            if (temporaryObject != null &&
                !temporaryObject.IsValid &&
                temporaryObject.gameObject.scene.IsValid())
            {
                UnityEngine.Object.Destroy(temporaryObject.gameObject);
                destroyedTemporaryCount++;
            }
        }

        details.AppendLine($"  임시 사본 정리 {destroyedTemporaryCount}개");

        Debug.Log(
            $"[호스트 승계] 스냅샷 복원 완료: 씬 오브젝트 {sceneObjectCount}개, 다시 스폰 {spawnedCount}개, 중첩 건너뜀 {skippedNestedCount}개, 실패 {failedCount}개, Tick {runner.Tick}, {Time.realtimeSinceStartup - startedAt:0.000}초\n{details}");
    }

    /// <summary>
    /// 스폰 직전(onBeforeSpawned)에 이전 오브젝트의 상태를 통째로 복사합니다. 중첩 오브젝트도 같은 순서로 복사합니다.
    /// </summary>
    private static void CopyState(NetworkObject source, NetworkObject target)
    {
        // NetworkObject.CopyStateFrom은 중첩 오브젝트까지 재귀로 복사합니다.
        // 상태 크기가 0인 중첩 오브젝트가 있으면 Fusion 내부 검사에 걸려 중간에 멈추므로, 그때는 behaviour 단위로 나눠 복사합니다.
        try
        {
            target.CopyStateFrom(source);
            return;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                $"[호스트 승계] {target.name} 통째 복사에 실패해 behaviour 단위로 복사합니다. ({exception.Message})");
        }

        CopyBehaviourStates(source, target);
        NetworkObject[] sourceNested = source.NestedObjects;
        NetworkObject[] targetNested = target.NestedObjects;
        if (sourceNested == null || targetNested == null)
        {
            return;
        }

        int count = Mathf.Min(sourceNested.Length, targetNested.Length);
        for (int index = 0; index < count; index++)
        {
            if (sourceNested[index] != null && targetNested[index] != null)
            {
                CopyBehaviourStates(sourceNested[index], targetNested[index]);
            }
        }
    }

    private static void CopyBehaviourStates(NetworkObject source, NetworkObject target)
    {
        NetworkBehaviour[] sourceBehaviours = source.NetworkedBehaviours;
        NetworkBehaviour[] targetBehaviours = target.NetworkedBehaviours;
        if (sourceBehaviours == null || targetBehaviours == null)
        {
            return;
        }

        int count = Mathf.Min(sourceBehaviours.Length, targetBehaviours.Length);
        for (int index = 0; index < count; index++)
        {
            NetworkBehaviour sourceBehaviour = sourceBehaviours[index];
            NetworkBehaviour targetBehaviour = targetBehaviours[index];
            if (sourceBehaviour == null || targetBehaviour == null)
            {
                continue;
            }

            try
            {
                targetBehaviour.CopyStateFrom(sourceBehaviour);
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    $"[호스트 승계] {target.name}의 {targetBehaviour.GetType().Name} 상태를 복사하지 못했습니다. ({exception.Message})");
            }
        }
    }

    /// <summary>
    /// 이전 위치를 읽습니다. 움직이는 오브젝트는 NetworkTRSP(NetworkTransform·NetworkCharacterController·NetworkRigidbody)에서,
    /// 움직이지 않는 오브젝트는 StaticSpawnPose에서 읽습니다. 둘 다 없으면 원점입니다.
    /// </summary>
    private static void ReadPose(NetworkObject resumeObject, out Vector3 position, out Quaternion rotation)
    {
        if (resumeObject.TryGetBehaviour(out NetworkTRSP trsp))
        {
            position = trsp.Data.Position;
            rotation = trsp.Data.Rotation;
            return;
        }

        if (resumeObject.TryGetBehaviour(out StaticSpawnPose staticPose))
        {
            position = staticPose.SpawnPosition;
            rotation = staticPose.SpawnRotation;
            return;
        }

        position = Vector3.zero;
        rotation = Quaternion.identity;
    }

    /// <summary>
    /// 세션 전역 로비 상태처럼 씬을 넘어 유지되던 오브젝트는 같은 플래그로 다시 스폰합니다.
    /// </summary>
    private static NetworkSpawnFlags GetSpawnFlags(NetworkObject resumeObject)
    {
        return resumeObject.TryGetBehaviour(out LobbySessionState _)
            ? NetworkSpawnFlags.DontDestroyOnLoad
            : default;
    }
}

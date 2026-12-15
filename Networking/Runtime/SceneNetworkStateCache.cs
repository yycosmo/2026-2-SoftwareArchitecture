using System;
using System.Collections.Generic;
using System.Reflection;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// [호스트 승계] 씬에 배치된 NetworkObject(인게임 시계·매치 상태·탈출 차량·문·조명·생성기 등)의 네트워크 상태를
/// 승계 직전에 복사해 두었다가, 새 Runner에 다시 등록된 직후 되돌려 씁니다.
/// 이유: Fusion 승계 스냅샷은 씬 오브젝트를 "씬 로드 회차"가 포함된 ID로 찾는데, 새 Runner에서는 회차가 달라 짝이 맞지 않습니다
/// (GetResumeSnapshotNetworkSceneObjects가 비어 있음). 대신 각 피어는 승계 직전 최신 상태를 이미 받아 두었으므로
/// (마지막 스냅샷보다 오히려 최신), 그 값을 그대로 쓰면 됩니다. 씬 오브젝트는 SessionNetworkObjectProvider가 파괴하지 않아
/// 같은 인스턴스가 남으므로 인스턴스를 키로 짝짓습니다.
/// 쓰기에는 Fusion 내부 상태 포인터(NetworkBehaviour.Ptr)를 리플렉션으로 씁니다(읽기는 공개 StateBuffer).
/// </summary>
public sealed class SceneNetworkStateCache
{
    private static readonly FieldInfo BehaviourPointerField = typeof(NetworkBehaviour).GetField(
        "Ptr",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    // 씬 오브젝트마다, NetworkedBehaviours 순서대로 상태 워드를 담습니다. 상태가 없던 behaviour는 null입니다.
    private readonly Dictionary<NetworkObject, int[][]> states = new();

    public int Count => states.Count;

    /// <summary>
    /// 지금 Runner에 등록된 씬 오브젝트들의 상태를 복사합니다. 실행 중 스폰된 오브젝트는 Fusion 스냅샷 복원이 맡으므로 제외합니다.
    /// </summary>
    public static SceneNetworkStateCache Capture(NetworkRunner runner)
    {
        SceneNetworkStateCache cache = new();
        if (runner == null || !runner.IsRunning)
        {
            return cache;
        }

        foreach (NetworkObject networkObject in UnityEngine.Object.FindObjectsByType<NetworkObject>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (networkObject == null ||
                !networkObject.IsValid ||
                networkObject.Runner != runner ||
                !networkObject.NetworkTypeId.IsSceneObject)
            {
                continue;
            }

            NetworkBehaviour[] behaviours = networkObject.NetworkedBehaviours;
            if (behaviours == null)
            {
                continue;
            }

            int[][] words = new int[behaviours.Length][];
            for (int index = 0; index < behaviours.Length; index++)
            {
                NetworkBehaviour behaviour = behaviours[index];
                if (behaviour == null || !behaviour.StateBufferIsValid)
                {
                    continue;
                }

                NetworkBehaviourBuffer buffer = behaviour.StateBuffer;
                int[] copy = new int[buffer.Length];
                for (int word = 0; word < copy.Length; word++)
                {
                    copy[word] = buffer[word];
                }

                words[index] = copy;
            }

            cache.states[networkObject] = words;
        }

        return cache;
    }

    /// <summary>
    /// 새 Runner에 다시 등록된 씬 오브젝트에 복사해 둔 상태를 되돌려 씁니다. Host(State Authority)에서만 부르며,
    /// 바뀐 값은 평소 상태 변경처럼 Client에 복제됩니다. 되돌린 오브젝트 수를 반환합니다.
    /// </summary>
    public unsafe int Restore(NetworkRunner runner, out int skippedCount)
    {
        skippedCount = 0;
        int restoredCount = 0;
        if (runner == null || BehaviourPointerField == null)
        {
            Debug.LogWarning($"{nameof(SceneNetworkStateCache)}: 상태 포인터를 찾지 못해 씬 오브젝트 상태를 되돌리지 못했습니다.");
            return 0;
        }

        foreach (KeyValuePair<NetworkObject, int[][]> entry in states)
        {
            NetworkObject networkObject = entry.Key;
            if (networkObject == null ||
                !networkObject.IsValid ||
                networkObject.Runner != runner ||
                !networkObject.HasStateAuthority)
            {
                skippedCount++;
                continue;
            }

            NetworkBehaviour[] behaviours = networkObject.NetworkedBehaviours;
            int[][] words = entry.Value;
            int count = Mathf.Min(behaviours.Length, words.Length);
            for (int index = 0; index < count; index++)
            {
                NetworkBehaviour behaviour = behaviours[index];
                int[] saved = words[index];
                if (behaviour == null ||
                    saved == null ||
                    !behaviour.StateBufferIsValid ||
                    behaviour.StateBuffer.Length != saved.Length)
                {
                    continue;
                }

                try
                {
                    int* pointer = (int*)Pointer.Unbox(BehaviourPointerField.GetValue(behaviour));
                    for (int word = 0; word < saved.Length; word++)
                    {
                        pointer[word] = saved[word];
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, behaviour);
                }
            }

            restoredCount++;
        }

        states.Clear();
        return restoredCount;
    }
}

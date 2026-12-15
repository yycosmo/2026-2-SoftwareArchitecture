using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 현재 씬에 스폰된 문(IDoorway)을 몬스터 이동이 조회할 수 있도록 모아 둡니다.
/// 문이 Spawned/Despawned에서 직접 등록·해제합니다.
/// </summary>
public static class DoorwayRegistry
{
    private static readonly List<IDoorway> doorways = new();

    public static IReadOnlyList<IDoorway> Doorways => doorways;

    public static void Register(IDoorway doorway)
    {
        if (doorway == null || doorways.Contains(doorway))
        {
            return;
        }

        doorways.Add(doorway);
    }

    public static void Unregister(IDoorway doorway)
    {
        if (doorway == null)
        {
            return;
        }

        doorways.Remove(doorway);
    }

    /// <summary>
    /// 파괴된 Unity 오브젝트가 남아 있는지 확인합니다. 순회 중 null 가드용입니다.
    /// </summary>
    public static bool IsAlive(IDoorway doorway)
    {
        return doorway is not Object unityObject || unityObject != null;
    }
}

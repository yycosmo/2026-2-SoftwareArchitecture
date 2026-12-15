using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 방 프리팹의 구조물(바닥·천장·벽)을 생성 규격대로 만듭니다.
/// 칸 수와 문 자리는 프리팹의 <see cref="MansionRoom"/>이 들고 있고, 이 도구는 그 값을 읽어 Structure만 다시 만듭니다.
/// Props와 Points는 건드리지 않으므로 손으로 꾸민 가구와 위치 표시는 그대로 남습니다.
/// 단위는 미터(m)입니다.
/// </summary>
public static class MansionRoomBuilder
{
    public const string RoomFolder = "Assets/Prefabs/Environment/Mansion";

    private const string TemplatePath = RoomFolder + "/Room_Junction.prefab";
    private const string BuildingFolder = "Assets/ThirdParty/JC_StylizedMansion/Prefabs/Building";
    private const string DefaultFloorName = "SM_Building_Floor_02";
    private const string CeilingName = "SM_Building_Ceiling_01";
    private const string ClosedWallName = "SM_Building_Wall_Interior_01";
    private const string OpenWallName = "SM_Building_Wall_Interior_16";
    private const string ArchWallName = "SM_Building_Wall_Interior_17";
    private const string FloorNamePrefix = "SM_Building_Floor_";

    /// <summary>벽 겉면을 칸 경계에서 안쪽으로 들이는 거리입니다. 이웃한 방 사이가 0.3m 간격의 이중벽이 됩니다.</summary>
    private const float WallInset = 0.15f;

    /// <summary>천장을 바닥에서 띄우는 높이입니다.</summary>
    private const float CeilingHeight = 5f;

    [MenuItem("Tools/Mansion/1. 선택한 방 프리팹 구조 다시 만들기")]
    private static void RebuildSelectedAsset()
    {
        foreach (Object selected in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(selected);
            if (!path.EndsWith(".prefab"))
            {
                continue;
            }

            RebuildAsset(path);
        }
    }

    [MenuItem("Tools/Mansion/1. 선택한 방 프리팹 구조 다시 만들기", true)]
    private static bool ValidateRebuildSelectedAsset()
    {
        foreach (Object selected in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(selected);
            if (path.EndsWith(".prefab") &&
                AssetDatabase.LoadAssetAtPath<GameObject>(path) is GameObject root &&
                root.GetComponent<MansionRoom>() != null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 프리팹 자산의 구조물을 다시 만듭니다. 프리팹을 새로 만들지 않고 제자리에서 고치므로 씬과 생성기의 참조가 끊기지 않습니다.
    /// </summary>
    public static void RebuildAsset(string prefabPath)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        MansionRoom room = root.GetComponent<MansionRoom>();
        if (room == null)
        {
            PrefabUtility.UnloadPrefabContents(root);
            Debug.LogError($"{nameof(MansionRoomBuilder)}: {prefabPath}에 {nameof(MansionRoom)}이 없습니다.");
            return;
        }

        RebuildStructure(root, room, null);
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        Debug.Log($"{nameof(MansionRoomBuilder)}: {prefabPath}의 구조물을 다시 만들었습니다.");
    }

    /// <summary>
    /// 방 프리팹을 새로 만듭니다. 루트 구성은 기존 방 프리팹을 복사해 가져오고, 칸 수와 문 자리를 적어 넣은 뒤 구조물을 만듭니다.
    /// Props와 Points는 비워 두므로 가구는 따로 넣습니다.
    /// </summary>
    public static GameObject Create(
        string roomName,
        Vector2Int size,
        MansionRoom.Slot[] slots,
        string floorName = DefaultFloorName)
    {
        string path = $"{RoomFolder}/{roomName}.prefab";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null)
        {
            AssetDatabase.DeleteAsset(path);
        }

        if (!AssetDatabase.CopyAsset(TemplatePath, path))
        {
            Debug.LogError($"{nameof(MansionRoomBuilder)}: {TemplatePath}를 {path}로 복사하지 못했습니다.");
            return null;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(path);
        MansionRoom room = root.GetComponent<MansionRoom>();

        // 복사한 템플릿에 남아 있는 값을 지웁니다.
        SerializedObject serialized = new(room);
        serialized.FindProperty("size").vector2IntValue = size;
        serialized.FindProperty("monsterPrefab").objectReferenceValue = null;
        serialized.FindProperty("monsterPoint").objectReferenceValue = null;
        serialized.FindProperty("weight").floatValue = 1f;
        serialized.FindProperty("maxCount").intValue = 0;
        WriteSlotSpecs(serialized, slots);
        serialized.ApplyModifiedPropertiesWithoutUndo();

        ClearChildren(root.transform.Find("Props"));
        ClearChildren(root.transform.Find("Points"));
        RebuildStructure(root, room, floorName);

        PrefabUtility.SaveAsPrefabAsset(root, path);
        PrefabUtility.UnloadPrefabContents(root);
        Debug.Log($"{nameof(MansionRoomBuilder)}: {path}를 {size.x}×{size.y}칸, 문 자리 {slots.Length}곳으로 만들었습니다.");
        return AssetDatabase.LoadAssetAtPath<GameObject>(path);
    }

    /// <summary>
    /// 살아 있는 방의 구조물을 다시 만듭니다. 프리팹 모드에서 열어 둔 방에 바로 쓸 수 있습니다.
    /// floorName이 null이면 지금 깔려 있는 바닥 조각을 그대로 씁니다.
    /// </summary>
    public static void Rebuild(MansionRoom room, string floorName = null)
    {
        RebuildStructure(room.gameObject, room, floorName);
        EditorUtility.SetDirty(room);
    }

    private static void RebuildStructure(GameObject root, MansionRoom room, string floorName)
    {
        Transform structure = root.transform.Find("Structure");
        if (structure == null)
        {
            structure = new GameObject("Structure").transform;
            structure.SetParent(root.transform, false);
        }

        // 바닥 조각은 방마다 다를 수 있어, 따로 지정하지 않으면 지금 깔린 것을 그대로 씁니다.
        string floor = floorName ?? DetectFloorName(structure) ?? DefaultFloorName;
        ClearChildren(structure);

        GameObject floorSource = LoadBuildingPiece(floor);
        GameObject ceilingSource = LoadBuildingPiece(CeilingName);
        GameObject closedSource = LoadBuildingPiece(ClosedWallName);
        GameObject openSource = LoadBuildingPiece(OpenWallName);
        GameObject archSource = LoadBuildingPiece(ArchWallName);
        if (floorSource == null || ceilingSource == null || closedSource == null ||
            openSource == null || archSource == null)
        {
            return;
        }

        Vector2Int size = room.Size;
        for (int x = 0; x < size.x; x++)
        {
            for (int y = 0; y < size.y; y++)
            {
                Vector3 tilePivot = new(
                    (x + 1) * MansionLayout.CellSize,
                    0f,
                    y * MansionLayout.CellSize);
                Place(floorSource, structure, floorSource.name, tilePivot, Quaternion.identity);
                Place(
                    ceilingSource,
                    structure,
                    ceilingSource.name,
                    tilePivot + Vector3.up * CeilingHeight,
                    Quaternion.identity);
            }
        }

        // 문 자리가 아닌 외곽 변에는 막힌 벽 한 장만 둡니다. 방 안쪽 칸 경계에는 벽을 두지 않습니다.
        HashSet<(Vector2Int Cell, MansionSide Side)> slotEdges = new();
        IReadOnlyList<MansionRoom.Slot> slots = room.Slots;
        for (int i = 0; i < slots.Count; i++)
        {
            slotEdges.Add((slots[i].cell, slots[i].side));
        }

        for (int x = 0; x < size.x; x++)
        {
            for (int y = 0; y < size.y; y++)
            {
                Vector2Int cell = new(x, y);
                for (int s = 0; s < 4; s++)
                {
                    MansionSide side = (MansionSide)s;
                    Vector3Int direction = MansionLayout.Direction(side);
                    Vector2Int neighbour = cell + new Vector2Int(direction.x, direction.z);
                    bool isInside =
                        neighbour.x >= 0 && neighbour.x < size.x &&
                        neighbour.y >= 0 && neighbour.y < size.y;
                    if (isInside || slotEdges.Contains((cell, side)))
                    {
                        continue;
                    }

                    GetWallPose(cell, side, out Vector3 position, out Quaternion rotation);
                    Place(closedSource, structure, closedSource.name, position, rotation);
                }
            }
        }

        // 문 자리마다 벽 세 장을 두고, 참조를 슬롯 순서대로 적어 넣습니다. 슬롯 순서가 연결 비트의 순서입니다.
        GameObject[] closedWalls = new GameObject[slots.Count];
        GameObject[] openWalls = new GameObject[slots.Count];
        GameObject[] archWalls = new GameObject[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            MansionRoom.Slot slot = slots[i];
            GetWallPose(slot.cell, slot.side, out Vector3 position, out Quaternion rotation);
            string prefix = $"Slot_{SideLetter(slot.side)}_{slot.cell.x}_{slot.cell.y}";
            closedWalls[i] = Place(closedSource, structure, prefix + "_Closed", position, rotation);
            openWalls[i] = Place(openSource, structure, prefix + "_Open", position, rotation);
            archWalls[i] = Place(archSource, structure, prefix + "_Arch", position, rotation);
        }

        SerializedObject serialized = new(room);
        SerializedProperty slotsProperty = serialized.FindProperty("slots");
        for (int i = 0; i < slotsProperty.arraySize; i++)
        {
            SerializedProperty element = slotsProperty.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("closedWall").objectReferenceValue = closedWalls[i];
            element.FindPropertyRelative("openWall").objectReferenceValue = openWalls[i];
            element.FindPropertyRelative("archWall").objectReferenceValue = archWalls[i];
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// 문 자리의 벽 한 장이 놓일 위치와 회전입니다. 벽은 피벗이 놓인 면이 방 안쪽을 향하는 겉면입니다.
    /// </summary>
    private static void GetWallPose(Vector2Int cell, MansionSide side, out Vector3 position, out Quaternion rotation)
    {
        float minX = cell.x * MansionLayout.CellSize;
        float maxX = (cell.x + 1) * MansionLayout.CellSize;
        float minZ = cell.y * MansionLayout.CellSize;
        float maxZ = (cell.y + 1) * MansionLayout.CellSize;
        switch (side)
        {
            case MansionSide.North:
                position = new Vector3(minX, 0f, maxZ - WallInset);
                rotation = Quaternion.Euler(0f, 180f, 0f);
                return;
            case MansionSide.East:
                position = new Vector3(maxX - WallInset, 0f, maxZ);
                rotation = Quaternion.Euler(0f, 270f, 0f);
                return;
            case MansionSide.South:
                position = new Vector3(maxX, 0f, minZ + WallInset);
                rotation = Quaternion.identity;
                return;
            default:
                position = new Vector3(minX + WallInset, 0f, minZ);
                rotation = Quaternion.Euler(0f, 90f, 0f);
                return;
        }
    }

    private static void WriteSlotSpecs(SerializedObject serialized, MansionRoom.Slot[] slots)
    {
        SerializedProperty slotsProperty = serialized.FindProperty("slots");
        slotsProperty.arraySize = slots.Length;
        for (int i = 0; i < slots.Length; i++)
        {
            SerializedProperty element = slotsProperty.GetArrayElementAtIndex(i);
            element.FindPropertyRelative("cell").vector2IntValue = slots[i].cell;
            element.FindPropertyRelative("side").enumValueIndex = (int)slots[i].side;
            element.FindPropertyRelative("allowArch").boolValue = slots[i].allowArch;
        }
    }

    private static string DetectFloorName(Transform structure)
    {
        for (int i = 0; i < structure.childCount; i++)
        {
            Object source = PrefabUtility.GetCorrespondingObjectFromSource(structure.GetChild(i).gameObject);
            if (source != null && source.name.StartsWith(FloorNamePrefix))
            {
                return source.name;
            }
        }

        return null;
    }

    private static GameObject LoadBuildingPiece(string pieceName)
    {
        string path = $"{BuildingFolder}/{pieceName}.prefab";
        GameObject piece = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (piece == null)
        {
            Debug.LogError($"{nameof(MansionRoomBuilder)}: 조각 {path}를 찾지 못했습니다.");
        }

        return piece;
    }

    private static GameObject Place(
        GameObject source,
        Transform parent,
        string instanceName,
        Vector3 position,
        Quaternion rotation)
    {
        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(source, parent);
        instance.name = instanceName;
        instance.transform.localPosition = position;
        instance.transform.localRotation = rotation;
        return instance;
    }

    private static void ClearChildren(Transform parent)
    {
        if (parent == null)
        {
            return;
        }

        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Object.DestroyImmediate(parent.GetChild(i).gameObject);
        }
    }

    private static string SideLetter(MansionSide side)
    {
        switch (side)
        {
            case MansionSide.North: return "N";
            case MansionSide.East: return "E";
            case MansionSide.South: return "S";
            default: return "W";
        }
    }
}

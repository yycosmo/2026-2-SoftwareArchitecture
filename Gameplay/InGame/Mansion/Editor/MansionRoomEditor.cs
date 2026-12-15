using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 방 프리팹을 꾸밀 때 생성 규격을 어긴 곳을 인스펙터에 경고로 띄우고, 구조물을 다시 만드는 버튼을 둡니다.
/// </summary>
[CustomEditor(typeof(MansionRoom))]
public sealed class MansionRoomEditor : Editor
{
    private const int MinSlotCount = 3;

    /// <summary>연결 상태를 담는 비트마스크가 int라 문 자리는 32곳까지만 쓸 수 있습니다.</summary>
    private const int MaxSlotCount = 32;

    private readonly List<string> warnings = new();

    private void OnEnable()
    {
        Validate();
    }

    public override void OnInspectorGUI()
    {
        EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        if (EditorGUI.EndChangeCheck())
        {
            Validate();
        }

        EditorGUILayout.Space();

        MansionRoom room = (MansionRoom)target;
        if (GUILayout.Button("구조 다시 만들기", GUILayout.Height(24f)))
        {
            if (PrefabUtility.IsPartOfPrefabAsset(room))
            {
                MansionRoomBuilder.RebuildAsset(AssetDatabase.GetAssetPath(room));
            }
            else
            {
                MansionRoomBuilder.Rebuild(room);
            }

            Validate();
        }

        EditorGUILayout.Space();

        if (GUILayout.Button("규격 다시 검사"))
        {
            Validate();
        }

        if (warnings.Count == 0)
        {
            EditorGUILayout.HelpBox("규격을 어긴 곳이 없습니다.", MessageType.Info);
            return;
        }

        foreach (string warning in warnings)
        {
            EditorGUILayout.HelpBox(warning, MessageType.Warning);
        }
    }

    private void Validate()
    {
        warnings.Clear();
        MansionRoom room = (MansionRoom)target;
        Vector2Int size = room.Size;
        IReadOnlyList<MansionRoom.Slot> slots = room.Slots;

        if (size.x < 1 || size.y < 1)
        {
            warnings.Add($"칸 수가 {size.x}×{size.y}입니다. 가로·세로 모두 1칸 이상이어야 합니다.");
        }

        if (slots.Count < MinSlotCount)
        {
            warnings.Add($"문 자리가 {slots.Count}곳입니다. 방마다 {MinSlotCount}곳 이상 두어야 배치에서 막다른 길이 덜 생깁니다.");
        }

        if (slots.Count > MaxSlotCount)
        {
            warnings.Add($"문 자리가 {slots.Count}곳입니다. 연결 상태가 int 비트마스크라 {MaxSlotCount}곳까지만 동작합니다.");
        }

        HashSet<(Vector2Int Cell, MansionSide Side)> seen = new();
        for (int i = 0; i < slots.Count; i++)
        {
            MansionRoom.Slot slot = slots[i];
            string label = $"문 자리 {i}번({slot.side}, 칸 {slot.cell.x}·{slot.cell.y})";

            bool isInsideRoom =
                slot.cell.x >= 0 && slot.cell.x < size.x &&
                slot.cell.y >= 0 && slot.cell.y < size.y;
            if (!isInsideRoom)
            {
                warnings.Add($"{label}이 방이 차지하는 칸 밖에 있습니다.");
                continue;
            }

            if (!seen.Add((slot.cell, slot.side)))
            {
                warnings.Add($"{label}이 다른 문 자리와 같은 칸·같은 변에 겹칩니다.");
            }

            Vector3Int direction = MansionLayout.Direction(slot.side);
            Vector2Int neighbour = slot.cell + new Vector2Int(direction.x, direction.z);
            bool facesInside =
                neighbour.x >= 0 && neighbour.x < size.x &&
                neighbour.y >= 0 && neighbour.y < size.y;
            if (facesInside)
            {
                warnings.Add($"{label}이 방 안쪽 칸 경계를 향합니다. 문 자리는 방의 외곽 변에만 둘 수 있습니다.");
            }

            if (slot.closedWall == null || slot.openWall == null || slot.archWall == null)
            {
                warnings.Add($"{label}의 벽 참조가 비어 있습니다. \"구조 다시 만들기\"로 채우십시오.");
            }
        }

        if (room.MonsterPrefab != null && room.MonsterPoint == null)
        {
            warnings.Add("전용 몬스터를 지정했는데 스폰 위치가 비어 있습니다.");
        }

        ValidateClearance(room, slots);
    }

    /// <summary>
    /// 문 자리 앞의 가구 금지 영역에 Props의 콜라이더가 들어왔는지 봅니다.
    /// 콜라이더의 월드 AABB를 방 기준으로 옮겨 재므로, 비스듬히 놓인 가구는 실제보다 넓게 잡힐 수 있습니다.
    /// </summary>
    private void ValidateClearance(MansionRoom room, IReadOnlyList<MansionRoom.Slot> slots)
    {
        Transform props = room.transform.Find("Props");
        if (props == null)
        {
            return;
        }

        Collider[] colliders = props.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < slots.Count; i++)
        {
            Bounds clearance = MansionRoom.GetSlotClearance(slots[i]);
            foreach (Collider collider in colliders)
            {
                Bounds worldBounds = collider.bounds;
                Bounds localBounds = new(
                    room.transform.InverseTransformPoint(worldBounds.center),
                    worldBounds.size);
                if (!clearance.Intersects(localBounds))
                {
                    continue;
                }

                MansionRoom.Slot slot = slots[i];
                warnings.Add(
                    $"문 자리 {i}번({slot.side}, 칸 {slot.cell.x}·{slot.cell.y}) 앞을 {collider.transform.name}이 막습니다.");
                break;
            }
        }
    }
}

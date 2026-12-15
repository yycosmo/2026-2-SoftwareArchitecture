using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [의뢰] 의뢰 카탈로그(LobbyRequestCatalog) 인스펙터입니다.
/// 목록 검사는 빈 칸·중복·가중치 0을 경고합니다.
/// </summary>
[CustomEditor(typeof(LobbyRequestCatalog))]
public sealed class LobbyRequestCatalogEditor : Editor
{
    private readonly List<string> warnings = new();

    private void OnEnable()
    {
        Validate((LobbyRequestCatalog)target);
    }

    public override void OnInspectorGUI()
    {
        EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        bool changed = EditorGUI.EndChangeCheck();

        LobbyRequestCatalog catalog = (LobbyRequestCatalog)target;
        EditorGUILayout.Space();
        if (GUILayout.Button("목록 검사"))
        {
            changed = true;
        }

        if (changed)
        {
            Validate(catalog);
        }

        if (warnings.Count == 0)
        {
            EditorGUILayout.HelpBox("문제가 없습니다.", MessageType.Info);
            return;
        }

        foreach (string warning in warnings)
        {
            EditorGUILayout.HelpBox(warning, MessageType.Warning);
        }
    }

    private void Validate(LobbyRequestCatalog catalog)
    {
        warnings.Clear();
        if (catalog == null)
        {
            return;
        }

        if (catalog.EntryCount == 0)
        {
            warnings.Add("대상 아이템 목록이 비어 있어 의뢰를 생성하지 않습니다.");
            return;
        }

        HashSet<ValuableItemDefinition> seen = new();
        int usableCount = 0;
        for (int index = 0; index < catalog.EntryCount; index++)
        {
            if (!catalog.TryGetItem(index, out ValuableItemDefinition item))
            {
                warnings.Add($"{index}번 항목에 아이템이 없습니다. 이 항목은 뽑히지 않습니다.");
                continue;
            }

            if (!seen.Add(item))
            {
                warnings.Add($"{index}번 '{item.name}'이 목록에 중복되어 있습니다. 같은 아이템은 한 번에 하나의 의뢰만 생성됩니다.");
                continue;
            }

            if (catalog.GetWeight(index) <= 0f)
            {
                warnings.Add($"{index}번 '{item.name}'의 가중치가 0이라 뽑히지 않습니다.");
            }
            else
            {
                usableCount++;
            }
        }

        // 동시에 올라와 있는 의뢰는 서로 다른 아이템이어야 하므로, 의뢰 칸을 다 채우려면 칸 수만큼의 아이템이 필요합니다.
        int neededCount = LobbyRequestBoard.RequestCapacity;
        if (usableCount < neededCount)
        {
            warnings.Add($"뽑을 수 있는 아이템({usableCount}종)이 의뢰 칸 수({neededCount})보다 적어 의뢰를 다 채우지 못할 수 있습니다.");
        }
    }
}

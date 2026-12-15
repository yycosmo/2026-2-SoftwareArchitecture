#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Terrain에 브러시로 칠한 나무를 각 나무 프리팹의 인스턴스로 바꾸고, Terrain의 나무는 비웁니다.
/// NavMeshSurface는 Terrain 나무를 베이크에 넣지 않으므로, 나무를 일반 오브젝트로 두어야 몬스터가 피해 갑니다.
/// Terrain 컴포넌트의 메뉴(⋮)에서 실행하며, Ctrl+Z로 한 번에 되돌릴 수 있습니다.
/// </summary>
public static class TerrainTreeToObjectsTool
{
    const string MenuPath = "CONTEXT/Terrain/Convert Trees To Objects";

    // 변환한 나무를 넣을 그룹 이름입니다. Terrain과 같은 부모 아래에서 찾고, 없으면 만듭니다.
    const string ParentName = "Nature";

    [MenuItem(MenuPath)]
    static void ConvertFromMenu(MenuCommand command)
    {
        ConvertTrees((Terrain)command.context);
    }

    /// <summary>
    /// 지정한 Terrain의 나무를 모두 프리팹 인스턴스로 바꿉니다. 메뉴와 CLI 호출이 함께 사용합니다.
    /// </summary>
    public static void ConvertTrees(Terrain terrain)
    {
        TerrainData data = terrain.terrainData;
        TreeInstance[] trees = data.treeInstances;
        if (trees.Length == 0)
        {
            Debug.Log($"{nameof(TerrainTreeToObjectsTool)}: {terrain.name}에 변환할 나무가 없습니다.");
            return;
        }

        Undo.SetCurrentGroupName("Convert Terrain Trees To Objects");
        int undoGroup = Undo.GetCurrentGroup();
        Transform parent = FindOrCreateParent(terrain);

        Vector3 origin = terrain.transform.position;
        foreach (TreeInstance tree in trees)
        {
            GameObject prefab = data.treePrototypes[tree.prototypeIndex].prefab;
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            Vector3 position = origin + Vector3.Scale(tree.position, data.size);
            // Terrain은 루트에 LODGroup이 있는 나무에만 회전을 적용해 그립니다. 보이던 모습 그대로 옮기려고 같은 규칙을 따릅니다.
            float yaw = prefab.GetComponent<LODGroup>() != null ? tree.rotation * Mathf.Rad2Deg : 0f;
            instance.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            instance.transform.localScale = Vector3.Scale(
                prefab.transform.localScale,
                new Vector3(tree.widthScale, tree.heightScale, tree.widthScale));
            GameObjectUtility.EnsureUniqueNameForSibling(instance);
            Undo.RegisterCreatedObjectUndo(instance, "Convert Terrain Tree");
        }

        Undo.RegisterCompleteObjectUndo(data, "Clear Terrain Trees");
        data.SetTreeInstances(new TreeInstance[0], false);
        Undo.CollapseUndoOperations(undoGroup);

        Debug.Log($"{nameof(TerrainTreeToObjectsTool)}: 나무 {trees.Length}그루를 {parent.name} 아래 오브젝트로 바꿨습니다.");
    }

    static Transform FindOrCreateParent(Terrain terrain)
    {
        Transform terrainParent = terrain.transform.parent;
        Transform existing = terrainParent != null ? terrainParent.Find(ParentName) : null;
        if (existing != null)
            return existing;

        var group = new GameObject(ParentName);
        Undo.RegisterCreatedObjectUndo(group, "Create Tree Group");
        group.transform.SetParent(terrainParent, false);
        return group.transform;
    }
}
#endif

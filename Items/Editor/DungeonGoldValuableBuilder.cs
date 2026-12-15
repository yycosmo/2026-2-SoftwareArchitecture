using System.Collections.Generic;
using System.IO;
using Fusion;
using UnityEditor;
using UnityEngine;

/// <summary>
/// LowPolyDungeons 팩의 Gold 프리팹(체스트·코인·열쇠 제외)을 Book_01과 같은 구조의
/// 한 손 수집품(ValuableItem) 프리팹과 ValuableItemDefinition으로 만들고,
/// ItemPersistenceCatalog에 등록합니다.
/// 구조: 루트(ValuableItem·NetworkObject·NetworkRigidbody3D·Rigidbody·WorldItemPhysics·
/// InventoryItemVisual·InventoryItemDropper) → VisualRoot(BoxCollider) → 원본 에셋 프리팹 중첩.
/// 이미 만든 아이템은 건너뛰므로 여러 번 실행해도 안전합니다.
/// </summary>
public static class DungeonGoldValuableBuilder
{
    const string MenuPath = "Tools/Items/Build Dungeon Gold Valuables";

    const string SourceFolder = "Assets/ThirdParty/LowPolyDungeons/Prefabs/Gold";
    const string PrefabFolder = "Assets/Prefabs/Items/Valuables/DungeonGold";
    const string DefinitionFolder = "Assets/Data/Items/DungeonGold";
    const string CatalogPath = "Assets/Data/Gameplay/ItemPersistenceCatalog.asset";

    // 저택 소품 대부분이 쓰는 기본 수집품 낙하음 연출입니다.
    const string FeedbackPrefabPath = "Assets/Prefabs/Items/ItemSound/Valuable/CrystalFeedback.prefab";

    // 아이템 레이어(Book_01 등 기존 수집품과 동일)입니다.
    const int ItemLayer = 9;

    // 쥐는 물건을 주먹 위에 올려 둘 때 쓰는 높이입니다.
    // 기존 저택 소품의 carryOffset.y가 "0.104 - 콜라이더 바닥 높이"로 맞춰져 있어 같은 값을 씁니다.
    const float CarryLiftHeight = 0.104f;

    // 손잡이가 없어 손바닥에 올려 드는 물건입니다. 바닥이 손바닥 소켓 표면에 닿게 둡니다.
    static readonly HashSet<string> PalmCarryNames = new() { "Crown_01", "Diamond_02", "Ring_01" };

    // 원본 프리팹 이름 → 값어치. 체스트·코인은 대상에서 제외합니다.
    // 값어치는 기본값이며 정의 에셋에서 조정할 수 있습니다.
    static readonly Dictionary<string, int> ValueBySourceName = new()
    {
        { "Crown_01", 10 },
        { "Diamond_02", 8 },
        { "Ring_01", 5 },
        { "Telescope_01", 3 },
        { "Wineglass_01", 3 },
        // Key는 수집품이 아니라 기능성 열쇠(Key.prefab)의 모델로 쓰므로 제외합니다(DungeonKeyVisualApplier 참고).
    };

    [MenuItem(MenuPath)]
    public static void BuildAll()
    {
        FeedbackPlayer feedbackPrefab = AssetDatabase
            .LoadAssetAtPath<GameObject>(FeedbackPrefabPath)?
            .GetComponent<FeedbackPlayer>();
        ItemPersistenceCatalog catalog =
            AssetDatabase.LoadAssetAtPath<ItemPersistenceCatalog>(CatalogPath);

        if (feedbackPrefab == null || catalog == null)
        {
            Debug.LogError("[DungeonGoldBuilder] 낙하음 연출 프리팹 또는 ItemPersistenceCatalog를 찾지 못했습니다.");
            return;
        }

        EnsureFolder(PrefabFolder);
        EnsureFolder(DefinitionFolder);

        List<ValuableItemDefinition> createdDefinitions = new();
        int skippedCount = 0;

        foreach (KeyValuePair<string, int> entry in ValueBySourceName)
        {
            string sourcePath = $"{SourceFolder}/{entry.Key}.prefab";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
            if (source == null)
            {
                Debug.LogWarning($"[DungeonGoldBuilder] 원본 프리팹이 없습니다: {sourcePath}");
                continue;
            }

            string itemName = entry.Key;
            string prefabPath = $"{PrefabFolder}/{itemName}.prefab";
            string definitionPath = $"{DefinitionFolder}/{itemName}.asset";

            // 이미 만든 아이템은 사용자가 손본 값을 지키기 위해 다시 만들지 않습니다.
            if (File.Exists(prefabPath) || File.Exists(definitionPath))
            {
                skippedCount++;
                continue;
            }

            ValuableItemDefinition definition = BuildItem(
                source,
                itemName,
                entry.Value,
                prefabPath,
                definitionPath,
                feedbackPrefab);
            if (definition != null)
            {
                createdDefinitions.Add(definition);
            }
        }

        RegisterToCatalog(catalog, createdDefinitions);
        AssetDatabase.SaveAssets();

        Debug.Log($"[DungeonGoldBuilder] 생성 {createdDefinitions.Count}종, 이미 있어 건너뜀 {skippedCount}종. " +
                  "아이콘은 Tools/Items/Bake Inventory Icons로 구워 주세요.");
    }

    /// <summary>
    /// 한 종류의 수집품 프리팹과 정의 에셋을 만들고 서로 연결합니다.
    /// </summary>
    static ValuableItemDefinition BuildItem(
        GameObject source,
        string itemName,
        int value,
        string prefabPath,
        string definitionPath,
        FeedbackPlayer feedbackPrefab)
    {
        // 정의를 먼저 만들어 두어야 프리팹의 ValuableItem이 역참조할 수 있습니다.
        ValuableItemDefinition definition = ScriptableObject.CreateInstance<ValuableItemDefinition>();
        AssetDatabase.CreateAsset(definition, definitionPath);

        GameObject root = new(itemName) { layer = ItemLayer };
        try
        {
            GameObject visualRoot = new("VisualRoot") { layer = ItemLayer };
            visualRoot.transform.SetParent(root.transform, false);

            // 원본 에셋 프리팹을 그대로 중첩해 에셋이 바뀌면 따라가게 합니다(저택 소품과 같은 방식).
            GameObject visual = (GameObject)PrefabUtility.InstantiatePrefab(source, visualRoot.transform);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            SetLayerRecursively(visual, ItemLayer);

            // 비볼록 MeshCollider는 Rigidbody 아이템에 쓸 수 없어 끄고, 충돌은 VisualRoot의 BoxCollider가 맡습니다.
            foreach (MeshCollider meshCollider in visual.GetComponentsInChildren<MeshCollider>(true))
            {
                meshCollider.enabled = false;
            }

            Bounds bounds = CalculateLocalBounds(root.transform, visual);
            BoxCollider boxCollider = visualRoot.AddComponent<BoxCollider>();
            boxCollider.center = bounds.center;
            boxCollider.size = bounds.size;

            // RequireComponent로 NetworkObject·InventoryItemVisual·InventoryItemDropper가 함께 붙습니다.
            ValuableItem valuableItem = root.AddComponent<ValuableItem>();
            // RequireComponent로 Rigidbody·NetworkRigidbody3D가 함께 붙습니다.
            root.AddComponent<WorldItemPhysics>();

            Rigidbody body = root.GetComponent<Rigidbody>();
            body.mass = 1f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            SerializedObject itemObject = new(valuableItem);
            itemObject.FindProperty("definition").objectReferenceValue = definition;
            itemObject.FindProperty("feedbackPrefab").objectReferenceValue = feedbackPrefab;
            bool carryOnPalm = PalmCarryNames.Contains(itemName);
            itemObject.FindProperty("carryOnPalm").boolValue = carryOnPalm;
            itemObject.FindProperty("carryOffset").vector3Value = new Vector3(
                -bounds.center.x,
                (carryOnPalm ? 0f : CarryLiftHeight) - bounds.min.y,
                -bounds.center.z);
            itemObject.ApplyModifiedPropertiesWithoutUndo();

            GameObject prefabAsset = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool success);
            if (!success || prefabAsset == null)
            {
                Debug.LogError($"[DungeonGoldBuilder] 프리팹 저장 실패: {prefabPath}");
                AssetDatabase.DeleteAsset(definitionPath);
                return null;
            }

            SerializedObject definitionObject = new(definition);
            // 다른 팩 아이템과 id가 겹치지 않도록 "dungeon_" 접두사를 붙입니다(이미 붙은 이름은 그대로).
            string snakeName = ToSnakeCase(itemName);
            definitionObject.FindProperty("id").stringValue = snakeName.StartsWith("dungeon_")
                ? snakeName
                : $"dungeon_{snakeName}";
            definitionObject.FindProperty("displayName").stringValue = itemName;
            definitionObject.FindProperty("prefab").objectReferenceValue = prefabAsset.GetComponent<NetworkObject>();
            definitionObject.FindProperty("weight").floatValue = 1f;
            definitionObject.FindProperty("value").intValue = value;
            definitionObject.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(definition);

            return definition;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// 아이템 루트 기준으로 모든 렌더러를 감싸는 경계를 구합니다. BoxCollider 크기와 carryOffset 계산에 씁니다.
    /// </summary>
    static Bounds CalculateLocalBounds(Transform root, GameObject visual)
    {
        Bounds bounds = new(Vector3.zero, Vector3.zero);
        bool hasBounds = false;

        foreach (MeshFilter filter in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
            {
                continue;
            }

            Bounds meshBounds = filter.sharedMesh.bounds;
            Vector3 min = meshBounds.min;
            Vector3 max = meshBounds.max;

            // 메시 경계의 8개 꼭짓점을 루트 좌표로 옮겨 합칩니다.
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = new(
                    (i & 1) == 0 ? min.x : max.x,
                    (i & 2) == 0 ? min.y : max.y,
                    (i & 4) == 0 ? min.z : max.z);
                Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));

                if (!hasBounds)
                {
                    bounds = new Bounds(local, Vector3.zero);
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(local);
                }
            }
        }

        return bounds;
    }

    /// <summary>
    /// 이번에 만든 정의를 씬 전환 복원용 카탈로그 끝에 추가합니다. 이미 있으면 건너뜁니다.
    /// </summary>
    static void RegisterToCatalog(ItemPersistenceCatalog catalog, List<ValuableItemDefinition> definitions)
    {
        if (definitions.Count == 0)
        {
            return;
        }

        SerializedObject catalogObject = new(catalog);
        SerializedProperty list = catalogObject.FindProperty("definitions");

        foreach (ValuableItemDefinition definition in definitions)
        {
            bool exists = false;
            for (int i = 0; i < list.arraySize; i++)
            {
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == definition)
                {
                    exists = true;
                    break;
                }
            }

            if (exists)
            {
                continue;
            }

            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = definition;
        }

        catalogObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(catalog);
    }

    static void SetLayerRecursively(GameObject target, int layer)
    {
        foreach (Transform child in target.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = layer;
        }
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
        {
            return;
        }

        string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    // "Wineglass_01" → "wineglass_01"처럼 기존 id 규칙(prop_book_01)에 맞춥니다.
    static string ToSnakeCase(string name)
    {
        System.Text.StringBuilder builder = new();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c) && i > 0 && name[i - 1] != '_')
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }
}

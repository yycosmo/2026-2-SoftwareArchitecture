using System.Collections.Generic;
using System.IO;
using Fusion;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [나침반] 나침반 아이템 정의(ItemDefinition)와 네트워크 프리팹을 만들고,
/// 씬 전환 이월 카탈로그(ItemPersistenceCatalog)와 로비 상점(LobbySessionCatalog)에 등록하는 에디터 메뉴입니다.
/// 프리팹 구조: 루트(CompassItem·CompassNeedle·NetworkObject·NetworkRigidbody3D·Rigidbody·WorldItemPhysics·InventoryItemVisual·InventoryItemDropper, WorldItem 레이어)
/// → VisualRoot(BoxCollider, 손에 들면 문자판이 플레이어 쪽으로 기울도록 X축으로 기울임) → CartoonCampingPack Compass 프리팹 중첩.
/// 바늘이 돌 축(문자판 앞면), N 표시 방향(고리 쪽), 바늘 빨간 끝 방향은 모델 메시와 텍스처 색에서 계산해 CompassNeedle에 넣습니다.
/// 이미 있는 정의·프리팹은 사용자가 손본 값을 지키기 위해 다시 만들지 않고, 카탈로그·상점 등록만 빠진 것을 채웁니다.
/// </summary>
public static class CompassItemBuilder
{
    private const string MenuPath = "Tools/Items/Build Compass";
    private const string LogPrefix = "[CompassBuilder]";

    /// <summary>
    /// [나침반] 로비 구매 사이트 상품 카드 설명입니다. LobbyMarketAssetBuilder가 빈 설명을 채울 때도 씁니다.
    /// 한국어는 SettingsLanguageSeeds에 같은 영어 키로 들어 있습니다.
    /// </summary>
    public const string ProductDescription = "Points to the nearest requested item.";

    private const string DefinitionPath = "Assets/Data/Items/Compass.asset";
    private const string PrefabPath = "Assets/Prefabs/Items/Compass.prefab";
    private const string ItemCatalogPath = "Assets/Data/Gameplay/ItemPersistenceCatalog.asset";
    private const string LobbyCatalogPath = "Assets/Data/Gameplay/LobbySessionCatalog.asset";

    // 줍기·낙하 소리에 쓰는 기본 아이템 연출입니다.
    private const string FeedbackPrefabPath = "Assets/Prefabs/Items/ItemSound/ItemFeedback.prefab";

    // 나침반 모형입니다. CartoonCampingPack에서 이 모델에 필요한 파일(fbx·프리팹·머티리얼·텍스처)만 꺼내 둔 것입니다.
    // 바늘은 본체의 자식 'CompassPointer'로 분리돼 있고, 모든 부품이 텍스처 하나(아틀라스)를 같이 씁니다.
    private const string ModelPrefabPath = "Assets/ThirdParty/CartoonCampingPack/Objects/Prefabs/Compass.prefab";
    private const string ModelMaterialPath = "Assets/ThirdParty/CartoonCampingPack/Materials/CampingPackMaterial.mat";
    private const string ModelTexturePath = "Assets/ThirdParty/CartoonCampingPack/Textures/CartoonCampingPack_Base_color_1024x1024.png";
    private const string NeedleName = "CompassPointer";

    private const string ItemId = "compass";
    private const string DisplayName = "Compass";
    private const float ItemWeight = 0.2f;
    private const float BodyMass = 0.3f;
    private const int ProductPrice = 30;

    // 기존 아이템과 같은 WorldItem 레이어입니다.
    private const int ItemLayer = 9;

    // 모형의 가장 긴 변(고리 포함 세로 길이)을 이 길이(m)로 맞춥니다. 원본은 약 29cm라 손에 드는 크기로 줄입니다.
    private const float ModelLength = 0.13f;

    [MenuItem(MenuPath)]
    public static void Build()
    {
        ItemDefinition definition = LoadOrCreateDefinition(out bool definitionCreated);
        if (definition == null)
        {
            return;
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        bool prefabCreated = false;
        if (prefab == null)
        {
            prefab = BuildPrefab(definition);
            if (prefab == null)
            {
                return;
            }

            prefabCreated = true;
        }

        if (definitionCreated || prefabCreated)
        {
            FillDefinition(definition, prefab.GetComponent<NetworkObject>());
        }

        bool itemCatalogChanged = RegisterToItemCatalog(definition);
        bool lobbyCatalogChanged = RegisterToLobbyCatalog(definition);
        AssetDatabase.SaveAssets();

        Debug.Log(
            $"{LogPrefix} 정의 {(definitionCreated ? "생성" : "유지")}, 프리팹 {(prefabCreated ? "생성" : "유지")}, " +
            $"이월 카탈로그 {(itemCatalogChanged ? "등록" : "이미 등록됨")}, 로비 상점 {(lobbyCatalogChanged ? "등록" : "이미 등록됨")}. " +
            "다음으로 Tools/Items/Bake Inventory Icons로 아이콘을 굽고, Tools/Settings Language/1번으로 '나침반' 번역을 채우세요.",
            definition);
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateBuild()
    {
        // 플레이 중에는 에셋 생성·카탈로그 변경이 섞이지 않도록 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    private static ItemDefinition LoadOrCreateDefinition(out bool created)
    {
        ItemDefinition definition = AssetDatabase.LoadAssetAtPath<ItemDefinition>(DefinitionPath);
        created = definition == null;
        if (!created)
        {
            return definition;
        }

        if (File.Exists(DefinitionPath))
        {
            Debug.LogError($"{LogPrefix} {DefinitionPath}에 아이템 정의가 아닌 에셋이 있어 만들지 않았습니다.");
            return null;
        }

        // 나침반은 고유 설정이 없어 공통 아이템 정의를 씁니다. 정의를 먼저 만들어 두어야 프리팹의 CompassItem이 역참조할 수 있습니다.
        definition = ScriptableObject.CreateInstance<ItemDefinition>();
        AssetDatabase.CreateAsset(definition, DefinitionPath);
        return definition;
    }

    /// <summary>
    /// 나침반 네트워크 프리팹을 만들어 저장합니다. 바늘 축은 모델에서 계산해 CompassNeedle에 넣습니다.
    /// </summary>
    private static GameObject BuildPrefab(ItemDefinition definition)
    {
        GameObject modelSource = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPrefabPath);
        if (modelSource == null)
        {
            Debug.LogError($"{LogPrefix} 나침반 모형 {ModelPrefabPath}을 찾지 못해 프리팹을 만들지 않았습니다.");
            return null;
        }

        Material modelMaterial = AssetDatabase.LoadAssetAtPath<Material>(ModelMaterialPath);
        FeedbackPlayer feedbackPrefab = AssetDatabase
            .LoadAssetAtPath<GameObject>(FeedbackPrefabPath)?
            .GetComponent<FeedbackPlayer>();

        GameObject root = new(DisplayName) { layer = ItemLayer };
        try
        {
            GameObject visualRoot = new("VisualRoot") { layer = ItemLayer };
            visualRoot.transform.SetParent(root.transform, false);

            // 원본 모형 프리팹을 그대로 중첩해 에셋이 바뀌면 따라가게 합니다(섬광탄 빌더와 같은 방식).
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelSource, visualRoot.transform);
            model.transform.localPosition = Vector3.zero;
            SetLayerRecursively(model, ItemLayer);

            // 원본 프리팹은 본체에만 팩 머티리얼을 덮어써 두었으므로, 바늘까지 같은 아틀라스 머티리얼을 쓰게 맞춥니다.
            if (modelMaterial != null)
            {
                foreach (Renderer modelRenderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    Material[] materials = modelRenderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        materials[i] = modelMaterial;
                    }

                    modelRenderer.sharedMaterials = materials;
                }
            }

            // 비볼록 MeshCollider는 Rigidbody 아이템에 쓸 수 없어 끄고, 충돌은 VisualRoot의 BoxCollider가 맡습니다.
            foreach (MeshCollider meshCollider in model.GetComponentsInChildren<MeshCollider>(true))
            {
                meshCollider.enabled = false;
            }

            Transform needle = FindChild(model.transform, NeedleName);
            if (needle == null || needle.parent == null)
            {
                Debug.LogError($"{LogPrefix} 모형에서 바늘 '{NeedleName}'을 찾지 못해 프리팹을 만들지 않았습니다.");
                return null;
            }

            if (!TryMeasureDial(needle, out Vector3 dialNormal, out Vector3 dialNorth, out Vector3 needleTip))
            {
                return null;
            }

            // 모형 원본 크기와 관계없이 손에 드는 크기로 맞춥니다.
            Bounds bounds = CalculateLocalBounds(visualRoot.transform, model);
            float longest = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            if (longest > Mathf.Epsilon)
            {
                model.transform.localScale *= ModelLength / longest;
            }

            // VisualRoot 안에서 문자판을 수평(앞면 위, N 표시 앞)으로 눕힙니다.
            // 이렇게 하면 BoxCollider를 VisualRoot 축에 맞춰 얇게 만들 수 있습니다.
            Transform dial = needle.parent;
            Vector3 visualNormal = visualRoot.transform.InverseTransformDirection(dial.TransformDirection(dialNormal));
            Vector3 visualNorth = visualRoot.transform.InverseTransformDirection(dial.TransformDirection(dialNorth));
            Quaternion layFlat = Quaternion.Inverse(Quaternion.LookRotation(visualNorth, visualNormal));
            model.transform.localRotation = layFlat * model.transform.localRotation;

            // 문자판 중심이 VisualRoot 원점에 오게 옮깁니다. 손바닥 소켓 기준 위치는 carryOffset이 맞춥니다.
            Vector3 dialCenter = visualRoot.transform.InverseTransformPoint(needle.position);
            model.transform.localPosition -= dialCenter;

            bounds = CalculateLocalBounds(visualRoot.transform, model);
            BoxCollider box = visualRoot.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = bounds.size;

            // RequireComponent로 NetworkObject·InventoryItemVisual·InventoryItemDropper·CompassNeedle이 함께 붙습니다.
            CompassItem item = root.AddComponent<CompassItem>();
            // RequireComponent로 Rigidbody·NetworkRigidbody3D가 함께 붙습니다.
            root.AddComponent<WorldItemPhysics>();

            Rigidbody body = root.GetComponent<Rigidbody>();
            body.mass = BodyMass;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            SerializedObject itemObject = new(item);
            itemObject.FindProperty("definition").objectReferenceValue = definition;
            itemObject.FindProperty("feedbackPrefab").objectReferenceValue = feedbackPrefab;
            // 손바닥에 문자판이 위를 보게 올려 들고, 바닥이 손바닥 표면에 닿게 둡니다.
            itemObject.FindProperty("carryOnPalm").boolValue = true;
            itemObject.FindProperty("carryOffset").vector3Value = new Vector3(
                -bounds.center.x,
                -bounds.min.y,
                -bounds.center.z);
            itemObject.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject needleObject = new(root.GetComponent<CompassNeedle>());
            needleObject.FindProperty("needle").objectReferenceValue = needle;
            needleObject.FindProperty("faceNormal").vector3Value = needle.InverseTransformDirection(dial.TransformDirection(dialNormal)).normalized;
            needleObject.FindProperty("northDirection").vector3Value = needle.InverseTransformDirection(dial.TransformDirection(dialNorth)).normalized;
            needleObject.FindProperty("tipDirection").vector3Value = needleTip;
            needleObject.ApplyModifiedPropertiesWithoutUndo();

            GameObject prefabAsset = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool success);
            if (!success || prefabAsset == null)
            {
                Debug.LogError($"{LogPrefix} 프리팹 저장 실패: {PrefabPath}");
                return null;
            }

            return prefabAsset;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// 모델에서 바늘 축을 계산합니다. 결과 방향은 dialNormal·dialNorth가 바늘 부모(본체) 좌표, needleTip이 바늘 로컬 좌표입니다.
    /// - 문자판 앞면: 본체 메시가 가장 얇은 축 중 바늘이 올라앉은 쪽
    /// - N 표시: 문자판 중심(바늘 피벗)에서 가장 멀리 튀어나온 고리 방향
    /// - 바늘 빨간 끝: 바늘 꼭짓점 중 텍스처 색이 빨간 것들의 평균 방향
    /// </summary>
    private static bool TryMeasureDial(Transform needle, out Vector3 dialNormal, out Vector3 dialNorth, out Vector3 needleTip)
    {
        dialNormal = Vector3.up;
        dialNorth = Vector3.forward;
        needleTip = Vector3.forward;
        Transform dial = needle.parent;

        List<Vector3> bodyPoints = new();
        foreach (MeshFilter filter in dial.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || filter.transform.IsChildOf(needle))
            {
                continue;
            }

            foreach (Vector3 vertex in filter.sharedMesh.vertices)
            {
                bodyPoints.Add(dial.InverseTransformPoint(filter.transform.TransformPoint(vertex)));
            }
        }

        MeshFilter needleFilter = needle.GetComponent<MeshFilter>();
        if (bodyPoints.Count == 0 || needleFilter == null || needleFilter.sharedMesh == null)
        {
            Debug.LogError($"{LogPrefix} 나침반 본체나 바늘 메시를 찾지 못해 바늘 축을 계산하지 못했습니다.");
            return false;
        }

        // 문자판은 납작한 원판이라 본체 경계가 가장 얇은 축이 문자판 축입니다. 바늘이 올라앉은 쪽이 앞면입니다.
        Bounds bodyBounds = new(bodyPoints[0], Vector3.zero);
        foreach (Vector3 point in bodyPoints)
        {
            bodyBounds.Encapsulate(point);
        }

        Vector3 size = bodyBounds.size;
        Vector3 axis = size.x <= size.y && size.x <= size.z ? Vector3.right
            : size.y <= size.z ? Vector3.up
            : Vector3.forward;
        Vector3 dialCenter = needle.localPosition;
        dialNormal = Vector3.Dot(dialCenter - bodyBounds.center, axis) >= 0f ? axis : -axis;

        // 고리는 문자판에서 가장 멀리 튀어나온 부분이고 N 표시가 그쪽에 있습니다.
        float farthest = 0f;
        foreach (Vector3 point in bodyPoints)
        {
            Vector3 flat = Vector3.ProjectOnPlane(point - dialCenter, dialNormal);
            if (flat.sqrMagnitude > farthest)
            {
                farthest = flat.sqrMagnitude;
                dialNorth = flat.normalized;
            }
        }

        if (farthest <= Mathf.Epsilon)
        {
            Debug.LogError($"{LogPrefix} 나침반 고리 방향을 찾지 못해 바늘 축을 계산하지 못했습니다.");
            return false;
        }

        Vector3 needleNormal = needle.InverseTransformDirection(dial.TransformDirection(dialNormal));
        if (!TryFindRedTip(needleFilter.sharedMesh, needleNormal, out needleTip))
        {
            Debug.LogWarning($"{LogPrefix} 바늘의 빨간 끝을 텍스처 색으로 찾지 못해 가장 먼 끝을 씁니다. 반대쪽을 가리키면 CompassNeedle의 보정 각도를 180으로 두세요.");
            float longest = 0f;
            foreach (Vector3 vertex in needleFilter.sharedMesh.vertices)
            {
                Vector3 flat = Vector3.ProjectOnPlane(vertex, needleNormal);
                if (flat.sqrMagnitude > longest)
                {
                    longest = flat.sqrMagnitude;
                    needleTip = flat.normalized;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 바늘 메시 꼭짓점의 UV로 텍스처 색을 읽어, 빨간 꼭짓점들의 평균 방향(바늘 로컬, 문자판 면 위)을 구합니다.
    /// 임포트된 텍스처는 읽기 불가일 수 있어 PNG 파일을 직접 읽은 임시 텍스처로 색을 봅니다.
    /// </summary>
    private static bool TryFindRedTip(Mesh needleMesh, Vector3 needleNormal, out Vector3 tip)
    {
        tip = Vector3.forward;
        if (!File.Exists(ModelTexturePath))
        {
            return false;
        }

        Texture2D texture = new(2, 2);
        try
        {
            if (!texture.LoadImage(File.ReadAllBytes(ModelTexturePath)))
            {
                return false;
            }

            Vector3[] vertices = needleMesh.vertices;
            Vector2[] uvs = needleMesh.uv;
            if (uvs.Length != vertices.Length)
            {
                return false;
            }

            Vector3 sum = Vector3.zero;
            int count = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                Color color = texture.GetPixelBilinear(uvs[i].x, uvs[i].y);
                if (color.r > 0.55f && color.g < 0.4f && color.b < 0.4f)
                {
                    sum += vertices[i];
                    count++;
                }
            }

            Vector3 flat = Vector3.ProjectOnPlane(sum, needleNormal);
            if (count == 0 || flat.sqrMagnitude <= Mathf.Epsilon)
            {
                return false;
            }

            tip = flat.normalized;
            return true;
        }
        finally
        {
            Object.DestroyImmediate(texture);
        }
    }

    /// <summary>
    /// 아이템 기준 좌표로 모형의 모든 메시를 감싸는 경계를 구합니다. 크기 맞춤과 충돌체 계산에 씁니다.
    /// </summary>
    private static Bounds CalculateLocalBounds(Transform root, GameObject model)
    {
        Bounds bounds = new(Vector3.zero, Vector3.zero);
        bool hasBounds = false;
        foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null)
            {
                continue;
            }

            Bounds meshBounds = filter.sharedMesh.bounds;
            Vector3 min = meshBounds.min;
            Vector3 max = meshBounds.max;

            // 메시 경계의 8개 꼭짓점을 기준 좌표로 옮겨 합칩니다.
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

    private static Transform FindChild(Transform parent, string childName)
    {
        foreach (Transform child in parent.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == childName)
            {
                return child;
            }
        }

        return null;
    }

    private static void SetLayerRecursively(GameObject target, int layer)
    {
        foreach (Transform child in target.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = layer;
        }
    }

    private static void FillDefinition(ItemDefinition definition, NetworkObject prefab)
    {
        SerializedObject definitionObject = new(definition);
        definitionObject.FindProperty("id").stringValue = ItemId;
        definitionObject.FindProperty("displayName").stringValue = DisplayName;
        definitionObject.FindProperty("prefab").objectReferenceValue = prefab;
        definitionObject.FindProperty("weight").floatValue = ItemWeight;
        definitionObject.FindProperty("maxDurability").floatValue = 0f;
        // 사용 조작이 없으므로 조작 안내는 비워 둡니다. 내려놓기 안내는 모든 아이템에 자동으로 붙습니다.
        definitionObject.FindProperty("controlHints").arraySize = 0;
        definitionObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
    }

    private static bool RegisterToItemCatalog(ItemDefinition definition)
    {
        ItemPersistenceCatalog catalog = AssetDatabase.LoadAssetAtPath<ItemPersistenceCatalog>(ItemCatalogPath);
        if (catalog == null)
        {
            Debug.LogError($"{LogPrefix} {ItemCatalogPath}를 찾지 못해 이월 카탈로그에 등록하지 못했습니다.");
            return false;
        }

        SerializedObject catalogObject = new(catalog);
        SerializedProperty list = catalogObject.FindProperty("definitions");
        for (int i = 0; i < list.arraySize; i++)
        {
            if (list.GetArrayElementAtIndex(i).objectReferenceValue == definition)
            {
                return false;
            }
        }

        list.arraySize++;
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = definition;
        catalogObject.ApplyModifiedPropertiesWithoutUndo();
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
        return true;
    }

    private static bool RegisterToLobbyCatalog(ItemDefinition definition)
    {
        LobbySessionCatalog catalog = AssetDatabase.LoadAssetAtPath<LobbySessionCatalog>(LobbyCatalogPath);
        if (catalog == null)
        {
            Debug.LogError($"{LogPrefix} {LobbyCatalogPath}를 찾지 못해 로비 상점에 등록하지 못했습니다.");
            return false;
        }

        SerializedObject catalogObject = new(catalog);
        SerializedProperty products = catalogObject.FindProperty("products");
        for (int i = 0; i < products.arraySize; i++)
        {
            if (products.GetArrayElementAtIndex(i).FindPropertyRelative("productId").intValue == (int)LobbyProductId.Compass)
            {
                return false;
            }
        }

        products.arraySize++;
        SerializedProperty entry = products.GetArrayElementAtIndex(products.arraySize - 1);
        entry.FindPropertyRelative("productId").intValue = (int)LobbyProductId.Compass;
        entry.FindPropertyRelative("price").intValue = ProductPrice;
        entry.FindPropertyRelative("definition").objectReferenceValue = definition;
        entry.FindPropertyRelative("description").stringValue = ProductDescription;
        catalogObject.ApplyModifiedPropertiesWithoutUndo();
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
        return true;
    }
}

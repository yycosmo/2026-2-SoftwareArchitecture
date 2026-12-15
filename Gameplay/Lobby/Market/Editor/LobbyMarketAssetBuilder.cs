using Fusion;
using Fusion.Addons.Physics;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 구매 사이트 배송과 포장에 필요한 에셋을 만들고 연결합니다.
/// - 배송 상자 프리팹(DeliveryBox), 판매 상자 프리팹(SalePackageItem, 기존 수집품 프리팹을 복제해 물리·연출 설정 유지)
/// - 판매 상자 정의(SalePackageItemDefinition)와 아이템 영속 카탈로그 등록
/// - 마켓 설정(LobbyMarketSettings)과 LobbySession 프리팹의 LobbyMarketState·LobbyMarketGateway
/// 이미 있는 에셋은 다시 만들지 않고 빠진 연결만 채웁니다.
/// </summary>
public static class LobbyMarketAssetBuilder
{
    private const string PrefabFolder = "Assets/Prefabs/Items/Market";
    private const string DeliveryBoxPath = PrefabFolder + "/DeliveryBox.prefab";
    private const string DeliveryBoxPhysicsMaterialPath = PrefabFolder + "/DeliveryBox.physicMaterial";
    private const string SalePackagePath = PrefabFolder + "/SalePackage.prefab";
    private const string SalePackageDefinitionPath = "Assets/Data/Items/SalePackage.asset";
    private const string MarketSettingsPath = "Assets/Data/Gameplay/LobbyMarketSettings.asset";
    private const string PersistenceCatalogPath = "Assets/Data/Gameplay/ItemPersistenceCatalog.asset";
    private const string LobbySessionCatalogPath = "Assets/Data/Gameplay/LobbySessionCatalog.asset";
    private const string LobbySessionPrefabPath = "Assets/Prefabs/Networking/LobbySession.prefab";
    private const string PackageSourcePrefabPath = "Assets/Prefabs/Items/Valuables/MansionProps/Book/Book_01.prefab";

    private static readonly Vector3 PackageSize = new(0.42f, 0.28f, 0.32f);
    private static readonly Vector3 DeliveryBoxSize = new(0.6f, 0.45f, 0.6f);

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "2. 배송 상자·판매 상자·마켓 설정 만들고 LobbySession에 연결")]
    public static void BuildFromMenu()
    {
        LobbyComputerEditorUtility.EnsureFolder(PrefabFolder);
        Material cardboard = LobbyComputerEditorUtility.GetOrCreateLitMaterial("Cardboard", new Color(0.72f, 0.52f, 0.3f, 1f));
        Material tape = LobbyComputerEditorUtility.GetOrCreateLitMaterial("PackingTape", new Color(0.5f, 0.34f, 0.18f, 1f));

        NetworkObject deliveryBox = EnsureDeliveryBoxPrefab(cardboard, tape);
        SalePackageItemDefinition packageDefinition = EnsureSalePackage(cardboard, tape);
        LobbyMarketSettings settings = EnsureMarketSettings(deliveryBox, packageDefinition);
        RegisterInPersistenceCatalog(packageDefinition);
        FillProductDescriptions();
        AttachToLobbySession(settings);

        AssetDatabase.SaveAssets();
        string validationError = "마켓 설정을 만들지 못했습니다.";
        if (settings != null && settings.TryValidate(out validationError))
        {
            Debug.Log("[LobbyComputer] 배송 상자·판매 상자·마켓 설정을 준비하고 LobbySession에 연결했습니다.", settings);
        }
        else
        {
            Debug.LogWarning($"[LobbyComputer] 마켓 설정 검증 경고: {validationError}", settings);
        }

        Debug.Log("[LobbyComputer] 판매 상자 인벤토리 아이콘은 Tools/Items/Bake Inventory Icons로 구울 수 있습니다.");
    }

    // ---- 배송 상자 ----

    private static NetworkObject EnsureDeliveryBoxPrefab(Material cardboard, Material tape)
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(DeliveryBoxPath);
        if (existing != null)
        {
            return existing.GetComponent<NetworkObject>();
        }

        GameObject root = new("DeliveryBox");
        try
        {
            int interactableLayer = LayerMask.NameToLayer("Interactable");
            // 상호작용 판정과 물리 충돌을 같은 BoxCollider 하나로 처리합니다. Default 레이어 콜라이더가 있으면 시선 판정을 가립니다.
            BoxCollider boxCollider = root.AddComponent<BoxCollider>();
            boxCollider.center = new Vector3(0f, DeliveryBoxSize.y * 0.5f, 0f);
            boxCollider.size = DeliveryBoxSize;
            boxCollider.sharedMaterial = EnsureDeliveryBoxPhysicsMaterial();
            root.AddComponent<NetworkObject>();

            // 트럭이 던진 상자는 State Authority가 물리로 날리고 NetworkRigidbody3D가 위치를 복제합니다. 회전 감쇠로 덜 구르게 합니다.
            Rigidbody body = root.AddComponent<Rigidbody>();
            body.mass = 2f;
            body.angularDamping = 2f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            root.AddComponent<NetworkRigidbody3D>();
            root.AddComponent<DeliveryBox>();
            DeliveryBoxInteractable interactable = root.AddComponent<DeliveryBoxInteractable>();
            LobbyComputerEditorUtility.SetRef(interactable, "interactionCollider", boxCollider);

            GameObject visual = LobbyComputerEditorUtility.CreateBox("Visual", root.transform, boxCollider.center, DeliveryBoxSize, cardboard, false);
            LobbyComputerEditorUtility.CreateBox("Tape", visual.transform, Vector3.zero, new Vector3(1.02f, 1.02f, 0.2f), tape, false);
            LobbyComputerEditorUtility.SetLayerRecursively(root, interactableLayer);

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, DeliveryBoxPath);
            return saved != null ? saved.GetComponent<NetworkObject>() : null;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // 배송 지점에 떨어진 상자가 미끄러지거나 튀지 않고 쌓이도록 마찰을 최대로, 탄성을 0으로 합칩니다.
    private static PhysicsMaterial EnsureDeliveryBoxPhysicsMaterial()
    {
        PhysicsMaterial material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(DeliveryBoxPhysicsMaterialPath);
        if (material != null)
        {
            return material;
        }

        material = new PhysicsMaterial("DeliveryBox")
        {
            dynamicFriction = 1f,
            staticFriction = 1f,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Maximum,
            bounceCombine = PhysicsMaterialCombine.Minimum
        };
        AssetDatabase.CreateAsset(material, DeliveryBoxPhysicsMaterialPath);
        return material;
    }

    // ---- 판매 상자 ----

    private static SalePackageItemDefinition EnsureSalePackage(Material cardboard, Material tape)
    {
        SalePackageItemDefinition definition = AssetDatabase.LoadAssetAtPath<SalePackageItemDefinition>(SalePackageDefinitionPath);
        if (definition == null)
        {
            definition = ScriptableObject.CreateInstance<SalePackageItemDefinition>();
            AssetDatabase.CreateAsset(definition, SalePackageDefinitionPath);
            LobbyComputerEditorUtility.SetString(definition, "id", "sale_package");
            LobbyComputerEditorUtility.SetString(definition, "displayName", "Sale Package");
            LobbyComputerEditorUtility.SetFloat(definition, "weight", 2f);
        }

        if (AssetDatabase.LoadAssetAtPath<GameObject>(SalePackagePath) == null)
        {
            if (!CreateSalePackagePrefab(cardboard, tape))
            {
                return definition;
            }
        }

        GameObject packagePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SalePackagePath);
        NetworkObject packageObject = packagePrefab != null ? packagePrefab.GetComponent<NetworkObject>() : null;
        if (definition.Prefab == null && packageObject != null)
        {
            LobbyComputerEditorUtility.SetRef(definition, "prefab", packageObject);
        }

        // 프리팹의 InventoryItem이 정의를 역참조해야 정의 검증을 통과합니다.
        GameObject contents = PrefabUtility.LoadPrefabContents(SalePackagePath);
        try
        {
            if (contents.TryGetComponent(out SalePackageItem package) && package.Definition != definition)
            {
                LobbyComputerEditorUtility.SetRef(package, "definition", definition);
                PrefabUtility.SaveAsPrefabAsset(contents, SalePackagePath);
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        EditorUtility.SetDirty(definition);
        return definition;
    }

    // 기존 수집품 프리팹을 복제해 Rigidbody·NetworkRigidbody·WorldItemPhysics 설정을 그대로 쓰고,
    // ValuableItem 스크립트만 SalePackageItem으로 바꾼 뒤 겉모습을 종이 상자로 바꿉니다.
    private static bool CreateSalePackagePrefab(Material cardboard, Material tape)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PackageSourcePrefabPath) == null)
        {
            Debug.LogError($"[LobbyComputer] 판매 상자 원본으로 쓸 '{PackageSourcePrefabPath}'를 찾지 못했습니다.");
            return false;
        }

        if (!AssetDatabase.CopyAsset(PackageSourcePrefabPath, SalePackagePath))
        {
            Debug.LogError("[LobbyComputer] 판매 상자 프리팹을 복제하지 못했습니다.");
            return false;
        }

        MonoScript packageScript = LobbyComputerEditorUtility.FindMonoScript(typeof(SalePackageItem));
        if (packageScript == null)
        {
            Debug.LogError("[LobbyComputer] SalePackageItem 스크립트를 찾지 못했습니다.");
            return false;
        }

        // 1단계: 스크립트만 바꿔 저장합니다. 같은 로드 안에서는 바뀐 타입으로 다시 읽히지 않으므로 한 번 저장합니다.
        GameObject contents = PrefabUtility.LoadPrefabContents(SalePackagePath);
        try
        {
            contents.name = "SalePackage";
            if (contents.TryGetComponent(out ValuableItem valuable))
            {
                SerializedObject serializedValuable = new(valuable);
                serializedValuable.FindProperty("m_Script").objectReferenceValue = packageScript;
                serializedValuable.ApplyModifiedPropertiesWithoutUndo();
            }

            PrefabUtility.SaveAsPrefabAsset(contents, SalePackagePath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        // 2단계: 겉모습과 충돌체를 종이 상자로 바꿉니다.
        contents = PrefabUtility.LoadPrefabContents(SalePackagePath);
        try
        {
            if (!contents.TryGetComponent<SalePackageItem>(out _))
            {
                Debug.LogError("[LobbyComputer] 판매 상자 프리팹의 스크립트를 SalePackageItem으로 바꾸지 못했습니다.");
                return false;
            }

            Transform visualRoot = contents.transform.Find("VisualRoot");
            if (visualRoot == null)
            {
                Debug.LogError("[LobbyComputer] 판매 상자 원본 프리팹에 VisualRoot가 없습니다.");
                return false;
            }

            foreach (MeshCollider meshCollider in contents.GetComponentsInChildren<MeshCollider>(true))
            {
                Object.DestroyImmediate(meshCollider);
            }

            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            visualRoot.localPosition = Vector3.zero;
            visualRoot.localRotation = Quaternion.identity;
            visualRoot.localScale = PackageSize;
            if (visualRoot.TryGetComponent(out MeshFilter meshFilter))
            {
                meshFilter.sharedMesh = cube;
            }

            if (visualRoot.TryGetComponent(out MeshRenderer meshRenderer))
            {
                meshRenderer.sharedMaterials = new[] { cardboard };
            }

            // VisualRoot 배율을 따라가는 단위 크기 BoxCollider가 상자 모양 그대로의 몸체 충돌체가 됩니다.
            BoxCollider body = visualRoot.gameObject.AddComponent<BoxCollider>();
            body.size = Vector3.one;
            GameObject tapeStripe = LobbyComputerEditorUtility.CreateBox("Tape", visualRoot, Vector3.zero, new Vector3(1.02f, 1.02f, 0.22f), tape, false);
            tapeStripe.layer = visualRoot.gameObject.layer;

            PrefabUtility.SaveAsPrefabAsset(contents, SalePackagePath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // ---- 설정·카탈로그·LobbySession ----

    private static LobbyMarketSettings EnsureMarketSettings(
        NetworkObject deliveryBox,
        SalePackageItemDefinition packageDefinition)
    {
        LobbyMarketSettings settings = AssetDatabase.LoadAssetAtPath<LobbyMarketSettings>(MarketSettingsPath);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<LobbyMarketSettings>();
            AssetDatabase.CreateAsset(settings, MarketSettingsPath);
        }

        if (settings.DeliveryBoxPrefab == null)
        {
            LobbyComputerEditorUtility.SetRef(settings, "deliveryBoxPrefab", deliveryBox);
        }

        if (settings.SalePackageDefinition == null)
        {
            LobbyComputerEditorUtility.SetRef(settings, "salePackageDefinition", packageDefinition);
        }

        EditorUtility.SetDirty(settings);
        return settings;
    }

    private static void RegisterInPersistenceCatalog(SalePackageItemDefinition packageDefinition)
    {
        ItemPersistenceCatalog catalog = AssetDatabase.LoadAssetAtPath<ItemPersistenceCatalog>(PersistenceCatalogPath);
        if (catalog == null || packageDefinition == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{PersistenceCatalogPath}'를 찾지 못해 판매 상자를 씬 전환 목록에 넣지 못했습니다.");
            return;
        }

        LobbyComputerEditorUtility.Set(catalog, "definitions", property =>
        {
            for (int index = 0; index < property.arraySize; index++)
            {
                if (property.GetArrayElementAtIndex(index).objectReferenceValue == packageDefinition)
                {
                    return;
                }
            }

            property.arraySize++;
            property.GetArrayElementAtIndex(property.arraySize - 1).objectReferenceValue = packageDefinition;
        });
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
    }

    // 구매 사이트 상품 카드가 비어 보이지 않도록 설명이 빈 기본 상품에만 문구를 넣습니다.
    private static void FillProductDescriptions()
    {
        LobbySessionCatalog catalog = AssetDatabase.LoadAssetAtPath<LobbySessionCatalog>(LobbySessionCatalogPath);
        if (catalog == null)
        {
            return;
        }

        LobbyComputerEditorUtility.Set(catalog, "products", property =>
        {
            for (int index = 0; index < property.arraySize; index++)
            {
                SerializedProperty entry = property.GetArrayElementAtIndex(index);
                SerializedProperty description = entry.FindPropertyRelative("description");
                if (description == null || !string.IsNullOrWhiteSpace(description.stringValue))
                {
                    continue;
                }

                LobbyProductId productId = (LobbyProductId)entry.FindPropertyRelative("productId").intValue;
                description.stringValue = productId switch
                {
                    LobbyProductId.Flashlight => "A must-have in the dark.",
                    LobbyProductId.BaseballBat => "A reliable swing. Bring one to the mansion.",
                    LobbyProductId.Flashbang => FlashbangItemBuilder.ProductDescription,
                    LobbyProductId.Compass => CompassItemBuilder.ProductDescription,
                    _ => string.Empty
                };
            }
        });
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
    }

    private static void AttachToLobbySession(LobbyMarketSettings settings)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(LobbySessionPrefabPath) == null)
        {
            Debug.LogError($"[LobbyComputer] '{LobbySessionPrefabPath}'를 찾지 못해 마켓 컴포넌트를 붙이지 못했습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(LobbySessionPrefabPath);
        try
        {
            if (!contents.TryGetComponent<LobbyMarketState>(out _))
            {
                contents.AddComponent<LobbyMarketState>();
            }

            if (!contents.TryGetComponent(out LobbyMarketGateway gateway))
            {
                gateway = contents.AddComponent<LobbyMarketGateway>();
            }

            if (gateway.Settings == null)
            {
                LobbyComputerEditorUtility.SetRef(gateway, "settings", settings);
            }

            PrefabUtility.SaveAsPrefabAsset(contents, LobbySessionPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}

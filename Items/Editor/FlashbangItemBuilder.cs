using System.IO;
using Fusion;
using MoreMountains.Feedbacks;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// [섬광탄] 섬광탄 아이템 정의(FlashbangItemDefinition)와 네트워크 프리팹을 만들고,
/// 씬 전환 이월 카탈로그(ItemPersistenceCatalog)와 로비 상점(LobbySessionCatalog)에 등록하는 에디터 메뉴입니다.
/// 프리팹 구조: 루트(FlashbangItem·NetworkObject·NetworkRigidbody3D·Rigidbody·WorldItemPhysics·InventoryItemVisual·InventoryItemDropper, WorldItem 레이어)
/// → VisualRoot(CapsuleCollider) → LowPolyWeapons2 Grenade_01 프리팹 중첩, 루트 → Flash Flare(Viewmodel 레이어, 손전등 눈부심 플레어 복사 + FlashbangFlashView),
/// 루트 → Burst Light(실제 섬광), 루트 → Throw Trail(TransparentFX 레이어, 던졌을 때 따라오는 흰 궤적). 소리는 ItemFeedback을 복사한 FlashbangFeedback(던지기·튕김·폭발)을 feedbackPrefab으로 연결합니다.
/// 이미 있는 정의·프리팹은 사용자가 손본 값을 지키기 위해 다시 만들지 않고, 카탈로그·상점 등록만 빠진 것을 채웁니다.
/// </summary>
public static class FlashbangItemBuilder
{
    private const string MenuPath = "Tools/Items/Build Flashbang";
    private const string LogPrefix = "[FlashbangBuilder]";

    /// <summary>
    /// [섬광탄] 로비 구매 사이트 상품 카드 설명입니다. LobbyMarketAssetBuilder가 빈 설명을 채울 때도 씁니다.
    /// 한국어는 SettingsLanguageSeeds에 같은 영어 키로 들어 있습니다.
    /// </summary>
    public const string ProductDescription = "Blinds monsters for a few seconds.";

    private const string DefinitionPath = "Assets/Data/Items/Flashbang.asset";
    private const string PrefabPath = "Assets/Prefabs/Items/Flashbang.prefab";
    private const string ItemCatalogPath = "Assets/Data/Gameplay/ItemPersistenceCatalog.asset";
    private const string LobbyCatalogPath = "Assets/Data/Gameplay/LobbySessionCatalog.asset";

    // 손전등에서 조작 안내 입력 액션(좌클릭 UseItem)과 하얀 화면 플레어 설정을 가져옵니다.
    private const string FlashlightDefinitionPath = "Assets/Data/Items/Flashlight.asset";
    private const string FlashlightPrefabPath = "Assets/Prefabs/Items/Flashlight.prefab";

    // 줍기·낙하 소리에 쓰는 기본 아이템 연출입니다. 섬광탄 전용 연출(FlashbangFeedback)은 이것을 복사해 만듭니다.
    private const string FeedbackPrefabPath = "Assets/Prefabs/Items/ItemSound/ItemFeedback.prefab";
    private const string FlashbangFeedbackPath = "Assets/Prefabs/Items/ItemSound/etc/FlashbangFeedback.prefab";

    // 섬광탄 소리입니다. UniversalAudioSFX/KABOOMSFX 원본을 그대로 복사해 둔 파일입니다.
    private const string ThrowClipPath = "Assets/Sound/Items/Flashbang/SFX_GrenadeThrowv3.wav";
    private const string LandClipPath = "Assets/Sound/Items/Flashbang/SFX_DropGrenadev4.wav";
    private const string ExplodeClipPath = "Assets/Sound/Items/Flashbang/SFX_RawExplosionv6.wav";

    private const string ItemId = "flashbang";
    private const string DisplayName = "Flashbang";
    private const float ItemWeight = 0.3f;
    private const float BodyMass = 0.5f;
    private const int ProductPrice = 20;

    // 기존 아이템과 같은 WorldItem 레이어, 손전등 눈부심 플레어와 같은 Viewmodel 레이어,
    // 무기 휘두름 잔상과 같은 TransparentFX 레이어(InventoryItemVisual의 모형 표시 전환 대상에서 빠짐)입니다.
    private const int ItemLayer = 9;
    private const int ViewmodelLayer = 13;
    private const int EffectLayer = 1;

    // 무기 휘두름 잔상과 같은 흰 반투명 재질을 던진 궤적에도 씁니다.
    private const string TrailMaterialPath = "Assets/Materials/VFX/SwingTrail.mat";

    // 섬광탄 모형입니다. LowPolyWeapons2 패키지에서 이 모델에 필요한 파일만 꺼내 둔 원통형 수류탄(레버·핀 달림)입니다.
    private const string ModelPrefabPath = "Assets/ThirdParty/LowPolyWeapons2/Prefabs/Accessories/Grenade_01.prefab";

    // 모형을 이 높이(m)로 맞춥니다. 손에 쥐는 섬광탄 크기(약 13cm)입니다.
    private const float ModelHeight = 0.13f;

    // 좌클릭 투척 속력(정의 기본 10m/s)이 기본 상한(8m/s)에 잘리지 않도록 이 프리팹의 투척 상한을 올립니다.
    private const float MaximumReleaseSpeed = 12f;

    [MenuItem(MenuPath)]
    public static void Build()
    {
        FlashbangItemDefinition definition = LoadOrCreateDefinition(out bool definitionCreated);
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

        // 먼저 만들어 둔 프리팹에도 나중에 추가된 섬광 빛·궤적이 들어가도록, 새로 만들었든 아니든 빠진 것만 채웁니다.
        bool burstLightAdded = EnsureEffectChild<FlashbangBurstLight>("burstLight", "섬광 빛", CreateBurstLight);
        bool throwTrailAdded = EnsureEffectChild<TrailRenderer>("throwTrail", "궤적", CreateThrowTrail);
        bool feedbackLinked = EnsureFlashbangFeedback();
        bool itemCatalogChanged = RegisterToItemCatalog(definition);
        bool lobbyCatalogChanged = RegisterToLobbyCatalog(definition);
        AssetDatabase.SaveAssets();

        Debug.Log(
            $"{LogPrefix} 정의 {(definitionCreated ? "생성" : "유지")}, 프리팹 {(prefabCreated ? "생성" : "유지")}, " +
            $"섬광 빛 {(burstLightAdded ? "추가" : "이미 있음")}, 궤적 {(throwTrailAdded ? "추가" : "이미 있음")}, 소리 연출 {(feedbackLinked ? "연결" : "이미 연결됨")}, " +
            $"이월 카탈로그 {(itemCatalogChanged ? "등록" : "이미 등록됨")}, 로비 상점 {(lobbyCatalogChanged ? "등록" : "이미 등록됨")}. " +
            "다음으로 Tools/Items/Bake Inventory Icons로 아이콘을 굽고, Tools/Settings Language/1번으로 '섬광탄·던지기' 번역을 채우세요.",
            definition);
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateBuild()
    {
        // 플레이 중에는 에셋 생성·카탈로그 변경이 섞이지 않도록 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    private static FlashbangItemDefinition LoadOrCreateDefinition(out bool created)
    {
        FlashbangItemDefinition definition = AssetDatabase.LoadAssetAtPath<FlashbangItemDefinition>(DefinitionPath);
        created = definition == null;
        if (!created)
        {
            return definition;
        }

        if (File.Exists(DefinitionPath))
        {
            Debug.LogError($"{LogPrefix} {DefinitionPath}에 섬광탄 정의가 아닌 에셋이 있어 만들지 않았습니다.");
            return null;
        }

        // 정의를 먼저 만들어 두어야 프리팹의 FlashbangItem이 역참조할 수 있습니다.
        definition = ScriptableObject.CreateInstance<FlashbangItemDefinition>();
        AssetDatabase.CreateAsset(definition, DefinitionPath);
        return definition;
    }

    /// <summary>
    /// 섬광탄 네트워크 프리팹을 만들어 저장합니다. 손전등 프리팹의 눈부심 플레어를 그대로 복사해 같은 하얀 화면을 씁니다.
    /// </summary>
    private static GameObject BuildPrefab(FlashbangItemDefinition definition)
    {
        LensFlareComponentSRP sourceFlare = FindFlashlightFlare();
        if (sourceFlare == null)
        {
            Debug.LogError($"{LogPrefix} {FlashlightPrefabPath}에서 손전등 눈부심 플레어(LensFlareComponentSRP)를 찾지 못해 프리팹을 만들지 않았습니다.");
            return null;
        }

        GameObject modelSource = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPrefabPath);
        if (modelSource == null)
        {
            Debug.LogError($"{LogPrefix} 섬광탄 모형 {ModelPrefabPath}을 찾지 못해 프리팹을 만들지 않았습니다.");
            return null;
        }

        FeedbackPlayer feedbackPrefab = AssetDatabase
            .LoadAssetAtPath<GameObject>(FeedbackPrefabPath)?
            .GetComponent<FeedbackPlayer>();

        GameObject root = new(DisplayName) { layer = ItemLayer };
        try
        {
            GameObject visualRoot = new("VisualRoot") { layer = ItemLayer };
            visualRoot.transform.SetParent(root.transform, false);

            // 원본 모형 프리팹을 그대로 중첩해 에셋이 바뀌면 따라가게 합니다(DungeonGoldValuableBuilder와 같은 방식).
            GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelSource, visualRoot.transform);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            SetLayerRecursively(model, ItemLayer);

            // 비볼록 MeshCollider는 Rigidbody 아이템에 쓸 수 없어 끄고, 충돌은 VisualRoot의 CapsuleCollider가 맡습니다.
            foreach (MeshCollider meshCollider in model.GetComponentsInChildren<MeshCollider>(true))
            {
                meshCollider.enabled = false;
            }

            // 모형 원본 크기와 관계없이 손에 쥐는 크기로 맞춥니다.
            Bounds bounds = CalculateLocalBounds(root.transform, model);
            if (bounds.size.y > Mathf.Epsilon)
            {
                model.transform.localScale *= ModelHeight / bounds.size.y;
                bounds = CalculateLocalBounds(root.transform, model);
            }

            // 원통형이라 세로 캡슐로 감쌉니다. 바닥에 떨어지면 원통처럼 굴러갑니다.
            CapsuleCollider capsule = visualRoot.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.center = bounds.center;
            capsule.radius = Mathf.Max(bounds.extents.x, bounds.extents.z);
            capsule.height = Mathf.Max(bounds.size.y, capsule.radius * 2f);

            // RequireComponent로 NetworkObject·InventoryItemVisual·InventoryItemDropper가 함께 붙습니다.
            FlashbangItem item = root.AddComponent<FlashbangItem>();
            // RequireComponent로 Rigidbody·NetworkRigidbody3D가 함께 붙습니다.
            root.AddComponent<WorldItemPhysics>();

            Rigidbody body = root.GetComponent<Rigidbody>();
            body.mass = BodyMass;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            FlashbangFlashView flashView = CreateFlashFlare(root.transform, sourceFlare);
            if (flashView == null)
            {
                return null;
            }

            SerializedObject itemObject = new(item);
            itemObject.FindProperty("definition").objectReferenceValue = definition;
            itemObject.FindProperty("feedbackPrefab").objectReferenceValue = feedbackPrefab;
            // 섬광탄은 손에 쥐고 던지는 물건이라 모형 한가운데가 손(주먹) 소켓에 오게 합니다.
            itemObject.FindProperty("carryOffset").vector3Value = -bounds.center;
            itemObject.FindProperty("flashView").objectReferenceValue = flashView;
            itemObject.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject dropperObject = new(root.GetComponent<InventoryItemDropper>());
            dropperObject.FindProperty("maximumReleaseSpeed").floatValue = MaximumReleaseSpeed;
            dropperObject.ApplyModifiedPropertiesWithoutUndo();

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
    /// 아이템 루트 기준으로 모형의 모든 메시를 감싸는 경계를 구합니다. 크기 맞춤, 충돌체, carryOffset 계산에 씁니다.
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

    private static void SetLayerRecursively(GameObject target, int layer)
    {
        foreach (Transform child in target.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = layer;
        }
    }

    /// <summary>
    /// 섬광탄 프리팹 원본을 열어 연출용 자식 컴포넌트 T(섬광 빛 'Burst Light', 궤적 'Throw Trail')가 없으면 create로 만들고,
    /// FlashbangItem의 fieldName 참조를 연결해 저장합니다. 바꿨으면 true입니다.
    /// </summary>
    private static bool EnsureEffectChild<T>(string fieldName, string label, System.Func<Transform, T> create)
        where T : Component
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            FlashbangItem item = contents.GetComponent<FlashbangItem>();
            if (item == null)
            {
                Debug.LogError($"{LogPrefix} {PrefabPath} 루트에 FlashbangItem이 없어 {label}을 연결하지 않았습니다.");
                return false;
            }

            bool changed = false;
            T effect = contents.GetComponentInChildren<T>(true);
            if (effect == null)
            {
                effect = create(contents.transform);
                if (effect == null)
                {
                    return false;
                }

                changed = true;
            }

            SerializedObject itemObject = new(item);
            SerializedProperty effectProperty = itemObject.FindProperty(fieldName);
            if (effectProperty.objectReferenceValue != effect)
            {
                effectProperty.objectReferenceValue = effect;
                itemObject.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }

            if (changed)
            {
                PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath, out bool saved);
                if (!saved)
                {
                    Debug.LogError($"{LogPrefix} {label}을 넣은 프리팹을 저장하지 못했습니다: {PrefabPath}");
                    return false;
                }
            }

            return changed;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>
    /// 섬광탄 전용 소리 연출 FlashbangFeedback이 없으면 ItemFeedback을 복사해 만들고, 섬광탄 프리팹의 feedbackPrefab에 연결합니다.
    /// 만든 연출: Grab(ItemFeedback 그대로) · Drop = 튕김(ItemLand) · Throw = 던지기(FlashbangThrow) · Explode = 폭발(FlashbangExplode).
    /// 이미 있는 FlashbangFeedback은 사용자가 손본 소리를 지키기 위해 다시 채우지 않습니다. 연결을 바꿨으면 true입니다.
    /// </summary>
    private static bool EnsureFlashbangFeedback()
    {
        GameObject feedbackAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FlashbangFeedbackPath);
        if (feedbackAsset == null)
        {
            feedbackAsset = CreateFlashbangFeedback();
            if (feedbackAsset == null)
            {
                return false;
            }
        }

        FeedbackPlayer feedbackPlayer = feedbackAsset.GetComponent<FeedbackPlayer>();
        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            FlashbangItem item = contents.GetComponent<FlashbangItem>();
            if (item == null)
            {
                Debug.LogError($"{LogPrefix} {PrefabPath} 루트에 FlashbangItem이 없어 소리 연출을 연결하지 않았습니다.");
                return false;
            }

            SerializedObject itemObject = new(item);
            SerializedProperty feedbackProperty = itemObject.FindProperty("feedbackPrefab");
            if (feedbackProperty.objectReferenceValue == feedbackPlayer)
            {
                return false;
            }

            feedbackProperty.objectReferenceValue = feedbackPlayer;
            itemObject.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath, out bool saved);
            if (!saved)
            {
                Debug.LogError($"{LogPrefix} 소리 연출을 연결한 프리팹을 저장하지 못했습니다: {PrefabPath}");
                return false;
            }

            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>
    /// ItemFeedback을 복사해 FlashbangFeedback을 만듭니다. Drop에 튕김 소리를 넣고, Drop을 복제해 Throw·Explode를 만든 뒤
    /// FeedbackPlayer의 Cue 연결을 Grab·ItemLand·FlashbangThrow·FlashbangExplode로 맞춥니다.
    /// </summary>
    private static GameObject CreateFlashbangFeedback()
    {
        AudioClip throwClip = AssetDatabase.LoadAssetAtPath<AudioClip>(ThrowClipPath);
        AudioClip landClip = AssetDatabase.LoadAssetAtPath<AudioClip>(LandClipPath);
        AudioClip explodeClip = AssetDatabase.LoadAssetAtPath<AudioClip>(ExplodeClipPath);
        if (throwClip == null || landClip == null || explodeClip == null)
        {
            Debug.LogError($"{LogPrefix} Assets/Sound/Items/Flashbang의 섬광탄 소리(던지기·튕김·폭발)를 찾지 못해 소리 연출을 만들지 않았습니다.");
            return null;
        }

        if (!AssetDatabase.CopyAsset(FeedbackPrefabPath, FlashbangFeedbackPath))
        {
            Debug.LogError($"{LogPrefix} {FeedbackPrefabPath}을 {FlashbangFeedbackPath}로 복사하지 못했습니다.");
            return null;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(FlashbangFeedbackPath);
        GameObject result = null;
        try
        {
            contents.name = "FlashbangFeedback";
            FeedbackPlayer feedbackPlayer = contents.GetComponent<FeedbackPlayer>();
            MMF_Player grab = FindChildPlayer(contents.transform, "Grab");
            MMF_Player drop = FindChildPlayer(contents.transform, "Drop");
            if (feedbackPlayer == null || grab == null || drop == null)
            {
                Debug.LogError($"{LogPrefix} {FeedbackPrefabPath}의 구조(FeedbackPlayer, 자식 Grab·Drop)가 달라 소리 연출을 채우지 못했습니다.");
                return null;
            }

            MMF_Player throwPlayer = DuplicatePlayer(drop, "Throw");
            MMF_Player explodePlayer = DuplicatePlayer(drop, "Explode");

            // 음량·들리는 거리(m)입니다. 폭발은 멀리서도 들리게, 던지기는 가까이에서만 들리게 합니다.
            bool configured =
                ConfigureSound(drop, landClip, 0.8f, 20f) &&
                ConfigureSound(throwPlayer, throwClip, 0.6f, 12f) &&
                ConfigureSound(explodePlayer, explodeClip, 1f, 40f);
            if (!configured)
            {
                Debug.LogError($"{LogPrefix} MMF_Player에서 MMSoundManager Sound 피드백을 찾지 못해 소리 연출을 채우지 못했습니다.");
                return null;
            }

            SerializedObject feedbackObject = new(feedbackPlayer);
            SerializedProperty bindings = feedbackObject.FindProperty("bindings");
            bindings.arraySize = 4;
            SetBinding(bindings.GetArrayElementAtIndex(0), FeedbackCueId.ItemGrab, grab);
            SetBinding(bindings.GetArrayElementAtIndex(1), FeedbackCueId.ItemLand, drop);
            SetBinding(bindings.GetArrayElementAtIndex(2), FeedbackCueId.FlashbangThrow, throwPlayer);
            SetBinding(bindings.GetArrayElementAtIndex(3), FeedbackCueId.FlashbangExplode, explodePlayer);
            feedbackObject.ApplyModifiedPropertiesWithoutUndo();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(contents, FlashbangFeedbackPath, out bool success);
            if (!success || saved == null)
            {
                Debug.LogError($"{LogPrefix} 소리 연출 저장 실패: {FlashbangFeedbackPath}");
                return null;
            }

            result = saved;
            return saved;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);

            // 채우다 실패한 복사본이 남으면 다음 실행에서 빈 연출이 그대로 연결되므로 지웁니다.
            if (result == null)
            {
                AssetDatabase.DeleteAsset(FlashbangFeedbackPath);
            }
        }
    }

    private static MMF_Player FindChildPlayer(Transform root, string childName)
    {
        Transform child = root.Find(childName);
        return child != null ? child.GetComponent<MMF_Player>() : null;
    }

    private static MMF_Player DuplicatePlayer(MMF_Player source, string name)
    {
        GameObject copy = Object.Instantiate(source.gameObject, source.transform.parent);
        copy.name = name;
        return copy.GetComponent<MMF_Player>();
    }

    private static bool ConfigureSound(MMF_Player player, AudioClip clip, float volume, float maxDistance)
    {
        MMF_MMSoundManagerSound sound = player.GetFeedbackOfType<MMF_MMSoundManagerSound>();
        if (sound == null)
        {
            return false;
        }

        sound.Sfx = clip;
        sound.MinVolume = volume;
        sound.MaxVolume = volume;
        sound.MaxDistance = maxDistance;
        EditorUtility.SetDirty(player);
        return true;
    }

    private static void SetBinding(SerializedProperty binding, FeedbackCueId cueId, MMF_Player player)
    {
        binding.FindPropertyRelative("cueId").intValue = (int)cueId;
        binding.FindPropertyRelative("player").objectReferenceValue = player;
        binding.FindPropertyRelative("firstPersonPlayer").objectReferenceValue = null;
    }

    /// <summary>
    /// 평소에는 꺼져 있다가 터질 때 FlashbangBurstLight가 켜는 점광원 자식을 만듭니다. 그림자(Soft)를 켜서 벽 뒤는 밝히지 않습니다.
    /// 세기·반경·지속 시간은 FlashbangBurstLight의 기본값(60, 15m, 0.25초)을 씁니다.
    /// </summary>
    private static FlashbangBurstLight CreateBurstLight(Transform root)
    {
        GameObject lightObject = new("Burst Light") { layer = ItemLayer };
        lightObject.transform.SetParent(root, false);

        Light pointLight = lightObject.AddComponent<Light>();
        pointLight.type = LightType.Point;
        pointLight.color = new Color(1f, 0.97f, 0.9f);
        pointLight.intensity = 0f;
        pointLight.range = 15f;
        // 벽 너머까지 밝아지지 않도록 그림자를 켭니다. 0.25초만 켜지는 빛이라 점광원 그림자 비용은 잠깐입니다.
        pointLight.shadows = LightShadows.Soft;
        pointLight.enabled = false;

        return lightObject.AddComponent<FlashbangBurstLight>();
    }

    /// <summary>
    /// 던진 섬광탄을 따라오는 흰 빛줄기 자식 'Throw Trail'을 모형 가운데(충돌 캡슐 중심)에 만듭니다.
    /// 평소에는 그리지 않다가 FlashbangItem이 던짐을 보면 켜고 폭발을 보면 끕니다.
    /// </summary>
    private static TrailRenderer CreateThrowTrail(Transform root)
    {
        Material material = AssetDatabase.LoadAssetAtPath<Material>(TrailMaterialPath);
        if (material == null)
        {
            Debug.LogError($"{LogPrefix} 궤적 재질 {TrailMaterialPath}을 찾지 못해 궤적을 만들지 않았습니다.");
            return null;
        }

        GameObject trailObject = new("Throw Trail") { layer = EffectLayer };
        trailObject.transform.SetParent(root, false);
        CapsuleCollider capsule = root.GetComponentInChildren<CapsuleCollider>(true);
        if (capsule != null)
        {
            trailObject.transform.localPosition =
                root.InverseTransformPoint(capsule.transform.TransformPoint(capsule.center));
        }

        Gradient fade = new();
        fade.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.5f, 0f), new GradientAlphaKey(0f, 1f) });

        TrailRenderer trail = trailObject.AddComponent<TrailRenderer>();
        trail.sharedMaterial = material;
        trail.time = 0.3f;
        trail.widthMultiplier = 0.05f;
        trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
        trail.colorGradient = fade;
        trail.minVertexDistance = 0.05f;
        trail.shadowCastingMode = ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;
        return trail;
    }

    private static LensFlareComponentSRP FindFlashlightFlare()
    {
        GameObject flashlight = AssetDatabase.LoadAssetAtPath<GameObject>(FlashlightPrefabPath);
        return flashlight != null
            ? flashlight.GetComponentInChildren<LensFlareComponentSRP>(true)
            : null;
    }

    /// <summary>
    /// 손전등 'Dazzle Flare'의 LensFlareComponentSRP를 값까지 그대로 복사한 'Flash Flare' 자식을 만들고 FlashbangFlashView를 붙입니다.
    /// 포스트프로세싱이 뷰모델 오버레이 카메라에서만 돌기 때문에 손전등처럼 Viewmodel 레이어에 둡니다.
    /// </summary>
    private static FlashbangFlashView CreateFlashFlare(Transform root, LensFlareComponentSRP sourceFlare)
    {
        GameObject flareObject = new("Flash Flare") { layer = ViewmodelLayer };
        flareObject.transform.SetParent(root, false);

        if (!ComponentUtility.CopyComponent(sourceFlare) ||
            !ComponentUtility.PasteComponentAsNew(flareObject))
        {
            Debug.LogError($"{LogPrefix} 손전등 눈부심 플레어를 복사하지 못했습니다.");
            return null;
        }

        LensFlareComponentSRP flare = flareObject.GetComponent<LensFlareComponentSRP>();
        // 평소에는 꺼 두고, 터질 때 FlashbangFlashView가 세기를 올립니다. 가림은 판정이 맡고 화면 밖에서도 그립니다.
        flare.intensity = 0f;
        flare.useOcclusion = false;
        flare.allowOffScreen = true;
        flare.attenuationByLightShape = false;

        return flareObject.AddComponent<FlashbangFlashView>();
    }

    /// <summary>
    /// 정의의 기본 정보(id, 이름, 프리팹, 무게)와 좌클릭 '던지기' 조작 안내를 채웁니다. 투척·기절 수치는 정의 클래스의 기본값을 씁니다.
    /// </summary>
    private static void FillDefinition(FlashbangItemDefinition definition, NetworkObject prefab)
    {
        SerializedObject definitionObject = new(definition);
        definitionObject.FindProperty("id").stringValue = ItemId;
        definitionObject.FindProperty("displayName").stringValue = DisplayName;
        definitionObject.FindProperty("prefab").objectReferenceValue = prefab;
        definitionObject.FindProperty("weight").floatValue = ItemWeight;
        definitionObject.FindProperty("maxDurability").floatValue = 0f;

        // 손전등 '사용' 안내와 같은 좌클릭(UseItem) 액션을 가리키고 이름만 '던지기'로 바꿉니다.
        FlashlightItemDefinition flashlight = AssetDatabase.LoadAssetAtPath<FlashlightItemDefinition>(FlashlightDefinitionPath);
        SerializedProperty sourceHints = flashlight != null
            ? new SerializedObject(flashlight).FindProperty("controlHints")
            : null;
        SerializedProperty hints = definitionObject.FindProperty("controlHints");
        if (sourceHints != null && sourceHints.arraySize > 0)
        {
            SerializedProperty sourceHint = sourceHints.GetArrayElementAtIndex(0);
            hints.arraySize = 1;
            SerializedProperty hint = hints.GetArrayElementAtIndex(0);
            hint.FindPropertyRelative("action").objectReferenceValue =
                sourceHint.FindPropertyRelative("action").objectReferenceValue;
            hint.FindPropertyRelative("bindingIndex").intValue =
                sourceHint.FindPropertyRelative("bindingIndex").intValue;
            hint.FindPropertyRelative("keyText").stringValue = string.Empty;
            hint.FindPropertyRelative("label").stringValue = "Throw";
        }
        else
        {
            Debug.LogWarning($"{LogPrefix} 손전등 정의에서 좌클릭 조작 안내를 찾지 못해 섬광탄 조작 안내를 비워 둡니다.", definition);
        }

        definitionObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(definition);
    }

    /// <summary>
    /// 손에 든 섬광탄이 씬을 넘어 이월되도록 ItemPersistenceCatalog 끝에 추가합니다. 추가했으면 true입니다.
    /// </summary>
    private static bool RegisterToItemCatalog(FlashbangItemDefinition definition)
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
        EditorUtility.SetDirty(catalog);
        return true;
    }

    /// <summary>
    /// 로비 상점 카탈로그에 LobbyProductId.Flashbang 상품(임시 가격)을 추가합니다. 이미 있으면 그대로 두고 false를 돌려줍니다.
    /// LobbySessionCatalog는 모든 LobbyProductId가 등록돼 있어야 검증을 통과하므로, 이 메뉴를 실행해야 상점이 다시 열립니다.
    /// </summary>
    private static bool RegisterToLobbyCatalog(FlashbangItemDefinition definition)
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
            if (products.GetArrayElementAtIndex(i).FindPropertyRelative("productId").intValue == (int)LobbyProductId.Flashbang)
            {
                return false;
            }
        }

        products.arraySize++;
        SerializedProperty entry = products.GetArrayElementAtIndex(products.arraySize - 1);
        entry.FindPropertyRelative("productId").intValue = (int)LobbyProductId.Flashbang;
        entry.FindPropertyRelative("price").intValue = ProductPrice;
        entry.FindPropertyRelative("definition").objectReferenceValue = definition;
        entry.FindPropertyRelative("description").stringValue = ProductDescription;
        catalogObject.ApplyModifiedPropertiesWithoutUndo();
        catalog.ClearCache();
        EditorUtility.SetDirty(catalog);
        return true;
    }
}

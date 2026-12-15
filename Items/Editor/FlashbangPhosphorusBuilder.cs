using UnityEditor;
using UnityEngine;

/// <summary>
/// [섬광탄 백린 파티클] 섬광탄이 터질 때 쓰는 백린 파티클 프리팹(Assets/Prefabs/VFX/FlashbangPhosphorus.prefab)을 만들고,
/// 섬광탄 프리팹(Flashbang.prefab)에 자식 'Phosphorus Burst'로 넣어 FlashbangItem.phosphorusBurst에 연결하는 에디터 메뉴입니다.
/// 실행: Tools/Items/Build Flashbang Phosphorus.
/// 만드는 구성:
/// - Phosphorus Burst(루트): 하얀 불똥이 위·바깥 원뿔로 튀어 중력으로 떨어지고, 짧은 빛 꼬리(Trails)를 남깁니다. Default 레이어에 닿으면 사라집니다.
/// - Ground Ember(Collision 서브 이미터): 불똥이 닿은 자리에 잔불을 남겼다가 꺼집니다.
/// 연기는 쓰지 않습니다.
/// 이미 만든 VFX 프리팹이 있으면 Inspector에서 손본 값을 덮어쓰기 전에 확인합니다.
/// 머티리얼: 불똥·잔불 모두 섬광탄 전용 FlashbangPhosphorusSpark(HitSparkDot을 복사해 기본 색을 3배 밝게 한 가산 점)를 씁니다.
/// HitSparkDot은 타격 이펙트와 함께 쓰므로 직접 밝히지 않습니다.
/// </summary>
public static class FlashbangPhosphorusBuilder
{
    private const string MenuPath = "Tools/Items/Build Flashbang Phosphorus";
    private const string LogPrefix = "[FlashbangPhosphorusBuilder]";

    private const string FlashbangPrefabPath = "Assets/Prefabs/Items/Flashbang.prefab";
    private const string VfxPrefabPath = "Assets/Prefabs/VFX/FlashbangPhosphorus.prefab";
    private const string SparkMaterialPath = "Assets/Materials/VFX/FlashbangPhosphorusSpark.mat";

    private const string RootName = "Phosphorus Burst";

    // 아이템에 딸린 효과 렌더러용 TransparentFX 레이어입니다(InventoryItemVisual.EffectLayer와 같음).
    // 이 레이어여야 InventoryItemVisual·FlashbangItem이 파티클을 아이템 모형으로 보고 숨기거나 뷰모델 레이어로 바꾸지 않습니다.
    private const int EffectLayer = 1;

    [MenuItem(MenuPath)]
    public static void Build()
    {
        Material sparkMaterial = AssetDatabase.LoadAssetAtPath<Material>(SparkMaterialPath);
        if (sparkMaterial == null)
        {
            Debug.LogError($"{LogPrefix} 파티클 머티리얼을 찾지 못했습니다: {SparkMaterialPath}");
            return;
        }

        GameObject vfxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(VfxPrefabPath);
        if (vfxAsset != null &&
            !EditorUtility.DisplayDialog(
                "섬광탄 백린 파티클",
                $"{VfxPrefabPath}가 이미 있습니다.\n다시 만들면 Inspector에서 손본 파티클 값이 기본값으로 돌아갑니다.\n\n다시 만들까요? (아니요를 누르면 기존 프리팹을 섬광탄에 연결만 합니다.)",
                "다시 만들기",
                "연결만"))
        {
            AttachToFlashbang(vfxAsset);
            return;
        }

        vfxAsset = CreateVfxPrefab(sparkMaterial);
        if (vfxAsset != null)
        {
            AttachToFlashbang(vfxAsset);
        }
    }

    // 파티클 계층을 씬 밖 임시 오브젝트로 만들어 VFX 프리팹으로 저장합니다.
    private static GameObject CreateVfxPrefab(Material sparkMaterial)
    {
        GameObject root = new(RootName);
        try
        {
            root.layer = EffectLayer;
            ParticleSystem sparks = root.AddComponent<ParticleSystem>();
            ConfigureSparks(sparks, sparkMaterial);

            ParticleSystem groundEmber = CreateChildSystem(root.transform, "Ground Ember");
            ConfigureGroundEmber(groundEmber, sparkMaterial);

            // 잔불은 불똥이 바닥·벽에 닿을 때 생깁니다.
            ParticleSystem.SubEmittersModule subEmitters = sparks.subEmitters;
            subEmitters.enabled = true;
            subEmitters.AddSubEmitter(
                groundEmber,
                ParticleSystemSubEmitterType.Collision,
                ParticleSystemSubEmitterProperties.InheritNothing);

            root.AddComponent<FlashbangPhosphorusBurst>();

            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, VfxPrefabPath, out bool success);
            if (!success)
            {
                Debug.LogError($"{LogPrefix} 백린 파티클 프리팹을 저장하지 못했습니다: {VfxPrefabPath}");
                return null;
            }

            Debug.Log($"{LogPrefix} 백린 파티클 프리팹을 만들었습니다: {VfxPrefabPath}", saved);
            return saved;
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    // 섬광탄 프리팹에 VFX 프리팹 인스턴스를 자식으로 넣고(이미 있으면 그대로 두고) FlashbangItem 참조를 연결합니다.
    private static void AttachToFlashbang(GameObject vfxAsset)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(FlashbangPrefabPath);
        try
        {
            FlashbangItem item = contents.GetComponent<FlashbangItem>();
            if (item == null)
            {
                Debug.LogError($"{LogPrefix} {FlashbangPrefabPath} 루트에 FlashbangItem이 없어 백린 파티클을 연결하지 않았습니다.");
                return;
            }

            FlashbangPhosphorusBurst burst = contents.GetComponentInChildren<FlashbangPhosphorusBurst>(true);
            if (burst == null)
            {
                GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(vfxAsset, contents.transform);
                instance.name = RootName;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                burst = instance.GetComponent<FlashbangPhosphorusBurst>();
            }

            SerializedObject itemObject = new(item);
            itemObject.FindProperty("phosphorusBurst").objectReferenceValue = burst;
            itemObject.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(contents, FlashbangPrefabPath, out bool saved);
            if (!saved)
            {
                Debug.LogError($"{LogPrefix} 백린 파티클을 넣은 섬광탄 프리팹을 저장하지 못했습니다: {FlashbangPrefabPath}");
                return;
            }

            Debug.Log($"{LogPrefix} 섬광탄 프리팹에 백린 파티클을 연결했습니다: {FlashbangPrefabPath}");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static ParticleSystem CreateChildSystem(Transform parent, string name)
    {
        GameObject child = new(name);
        child.layer = EffectLayer;
        child.transform.SetParent(parent, false);
        return child.AddComponent<ParticleSystem>();
    }

    // 모든 파티클의 공통 시작 설정입니다. 재생은 FlashbangPhosphorusBurst.Play가 직접 하므로 자동 재생을 끕니다.
    // 터진 자리에 남아야 하므로 월드 공간에서 시뮬레이션합니다.
    private static ParticleSystem.MainModule PrepareMain(ParticleSystem system, float duration, int maxParticles)
    {
        // 재생 중에는 duration을 바꿀 수 없어 먼저 멈춥니다.
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = system.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = duration;
        main.maxParticles = maxParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        return main;
    }

    private static void ConfigureSparks(ParticleSystem system, Material material)
    {
        ParticleSystem.MainModule main = PrepareMain(system, 0.2f, 80);
        // 느리게 떨어지도록 중력을 낮춘 만큼 튀는 속도도 낮춰, 멀리 날아가지 않고(약 2m 안) 큼직한 불똥이 천천히 내려오게 합니다.
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 1f, 1f, 1f),
            new Color(1f, 0.95f, 0.75f, 1f));
        main.gravityModifier = 0.45f;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)45) });

        // 원뿔은 기본으로 +Z를 향하므로 X축 -90도 돌려 위(+Y)로 퍼지게 합니다.
        ParticleSystem.ShapeModule shape = system.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 75f;
        shape.radius = 0.05f;
        shape.rotation = new Vector3(-90f, 0f, 0f);

        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = system.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(CreateGradient(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(1f, 0.9f, 0.6f), 0.6f),
                new GradientColorKey(new Color(1f, 0.6f, 0.3f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(1f, 0.8f),
                new GradientAlphaKey(0f, 1f),
            }));

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = system.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.7f));

        // Default 레이어(바닥·벽)에 닿으면 불똥은 사라지고 그 자리에 잔불(Collision 서브 이미터)이 생깁니다.
        ParticleSystem.CollisionModule collision = system.collision;
        collision.enabled = true;
        collision.type = ParticleSystemCollisionType.World;
        collision.mode = ParticleSystemCollisionMode.Collision3D;
        collision.collidesWith = LayerMask.GetMask("Default");
        collision.quality = ParticleSystemCollisionQuality.Medium;
        collision.dampen = 0.5f;
        collision.bounce = 0.1f;
        collision.lifetimeLoss = 1f;

        // 불똥 뒤로 짧게 빛나는 꼬리를 남깁니다.
        ParticleSystem.TrailModule trails = system.trails;
        trails.enabled = true;
        trails.mode = ParticleSystemTrailMode.PerParticle;
        trails.ratio = 1f;
        trails.lifetime = 0.25f;
        trails.minVertexDistance = 0.05f;
        trails.dieWithParticles = false;
        trails.inheritParticleColor = true;
        trails.textureMode = ParticleSystemTrailTextureMode.Stretch;
        trails.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

        ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.trailMaterial = material;
    }

    private static void ConfigureGroundEmber(ParticleSystem system, Material material)
    {
        // Collision 서브 이미터라 불똥이 닿은 자리마다 한 개씩 생겨 제자리에 남습니다.
        ParticleSystem.MainModule main = PrepareMain(system, 0.1f, 80);
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
        main.startColor = new Color(1f, 0.95f, 0.8f, 1f);
        main.gravityModifier = 0f;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1) });

        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;

        // 하얗게 타다가 주황 → 어두운 빨강으로 식으며 꺼집니다.
        ParticleSystem.ColorOverLifetimeModule colorOverLifetime = system.colorOverLifetime;
        colorOverLifetime.enabled = true;
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(CreateGradient(
            new[]
            {
                new GradientColorKey(Color.white, 0f),
                new GradientColorKey(new Color(1f, 0.75f, 0.35f), 0.4f),
                new GradientColorKey(new Color(0.6f, 0.15f, 0.05f), 1f),
            },
            new[]
            {
                new GradientAlphaKey(1f, 0f),
                new GradientAlphaKey(0.9f, 0.6f),
                new GradientAlphaKey(0f, 1f),
            }));

        ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = system.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));

        ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
    }

    private static Gradient CreateGradient(GradientColorKey[] colors, GradientAlphaKey[] alphas)
    {
        Gradient gradient = new();
        gradient.SetKeys(colors, alphas);
        return gradient;
    }
}

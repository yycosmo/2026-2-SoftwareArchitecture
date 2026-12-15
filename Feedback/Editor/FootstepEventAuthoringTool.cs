#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 선택한 FBX의 이동 클립을 샘플링해 양발이 땅에 닿는 시점을 찾고,
/// 그 시점에 OnFootstep 애니메이션 이벤트를 모델 임포터에 기록합니다.
/// 기존 이벤트는 교체합니다. 클립당 접지가 2개(양발 1회씩)가 아니면 기록하지 않고 경고만 남깁니다.
/// </summary>
public static class FootstepEventAuthoringTool
{
    const string MenuPath = "Tools/Footstep/Write Footstep Events For Selected Clips";
    const string SampleModelPath = "Assets/ThirdParty/Kevin Iglesias/Human Animations/Models/HumanM_Model.fbx";
    const string EventFunctionName = "OnFootstep";
    const string PreviewClipPrefix = "__preview__";
    const int SampleCount = 240;
    const int ExpectedPlantCount = 2;

    // 다음 접지로 인정하기까지 발을 최소로 들어올려야 하는 높이입니다. 단위는 미터(m)입니다.
    const float MinLiftBetweenPlants = 0.04f;

    [MenuItem(MenuPath)]
    static void WriteEventsForSelection()
    {
        string[] fbxPaths = Selection.objects
            .Select(AssetDatabase.GetAssetPath)
            .Where(path => AssetImporter.GetAtPath(path) is ModelImporter)
            .Distinct()
            .ToArray();
        WriteEvents(fbxPaths);
    }

    [MenuItem(MenuPath, true)]
    static bool ValidateSelection()
    {
        return Selection.objects.Any(selected =>
            AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(selected)) is ModelImporter);
    }

    /// <summary>
    /// 지정한 FBX 경로들의 클립에 접지 이벤트를 기록합니다. 메뉴와 CLI 호출이 함께 사용합니다.
    /// </summary>
    public static void WriteEvents(IEnumerable<string> fbxPaths)
    {
        GameObject sampleModel = AssetDatabase.LoadAssetAtPath<GameObject>(SampleModelPath);
        if (sampleModel == null)
        {
            Debug.LogError($"{nameof(FootstepEventAuthoringTool)}: 샘플링용 모델을 찾지 못했습니다. {SampleModelPath}");
            return;
        }

        // 열린 씬을 더럽히지 않도록 미리보기 씬에서 샘플링합니다.
        Scene previewScene = EditorSceneManager.NewPreviewScene();
        GameObject instance = Object.Instantiate(sampleModel);
        SceneManager.MoveGameObjectToScene(instance, previewScene);
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        try
        {
            Animator animator = instance.GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman)
            {
                Debug.LogError($"{nameof(FootstepEventAuthoringTool)}: 샘플링용 모델에 Humanoid Animator가 없습니다.");
                return;
            }

            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);

            AnimationMode.StartAnimationMode();
            try
            {
                foreach (string fbxPath in fbxPaths)
                {
                    WriteEventsForModel(fbxPath, animator.gameObject, instance.transform, leftFoot, rightFoot);
                }
            }
            finally
            {
                AnimationMode.StopAnimationMode();
            }
        }
        finally
        {
            Object.DestroyImmediate(instance);
            EditorSceneManager.ClosePreviewScene(previewScene);
        }
    }

    static void WriteEventsForModel(
        string fbxPath,
        GameObject sampleRoot,
        Transform referenceRoot,
        Transform leftFoot,
        Transform rightFoot)
    {
        if (AssetImporter.GetAtPath(fbxPath) is not ModelImporter importer)
        {
            Debug.LogWarning($"{nameof(FootstepEventAuthoringTool)}: 모델 임포터가 아니라 건너뜁니다. {fbxPath}");
            return;
        }

        ModelImporterClipAnimation[] clipSettings = importer.clipAnimations;
        if (clipSettings.Length == 0)
        {
            clipSettings = importer.defaultClipAnimations;
        }

        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(fbxPath)
            .OfType<AnimationClip>()
            .Where(clip => !clip.name.StartsWith(PreviewClipPrefix))
            .ToArray();

        bool changed = false;
        foreach (AnimationClip clip in clips)
        {
            ModelImporterClipAnimation setting =
                clipSettings.FirstOrDefault(candidate => candidate.name == clip.name);
            if (setting == null)
            {
                Debug.LogWarning($"{nameof(FootstepEventAuthoringTool)}: 임포터에 '{clip.name}' 클립 설정이 없어 건너뜁니다. {fbxPath}");
                continue;
            }

            List<float> plantTimes = FindPlantTimes(clip, sampleRoot, referenceRoot, leftFoot, rightFoot);
            string timeList = string.Join(", ", plantTimes.Select(time => time.ToString("F3")));
            if (plantTimes.Count != ExpectedPlantCount)
            {
                Debug.LogWarning(
                    $"{nameof(FootstepEventAuthoringTool)}: '{clip.name}' 접지 {plantTimes.Count}개 ({timeList}s) - " +
                    $"{ExpectedPlantCount}개가 아니라 기록하지 않았습니다. 임포터에서 직접 확인하세요.");
                continue;
            }

            // 임포터 이벤트의 time은 클립 길이에 대한 정규화 값(0~1)입니다.
            setting.events = plantTimes
                .Select(time => new AnimationEvent
                {
                    time = time / clip.length,
                    functionName = EventFunctionName,
                    // 수신기가 없는 Animator(서드파티 데모 씬, 래그돌)에서 오류가 나지 않게 합니다.
                    messageOptions = SendMessageOptions.DontRequireReceiver
                })
                .ToArray();
            changed = true;
            Debug.Log($"{nameof(FootstepEventAuthoringTool)}: '{clip.name}' 접지 {plantTimes.Count}개 ({timeList}s / 길이 {clip.length:F3}s) 기록");
        }

        if (!changed)
        {
            return;
        }

        importer.clipAnimations = clipSettings;
        importer.SaveAndReimport();
    }

    /// <summary>
    /// 클립을 한 주기 샘플링해 양발의 접지 시점(초)을 시간순으로 돌려줍니다.
    /// </summary>
    static List<float> FindPlantTimes(
        AnimationClip clip,
        GameObject sampleRoot,
        Transform referenceRoot,
        Transform leftFoot,
        Transform rightFoot)
    {
        float[] leftHeights = new float[SampleCount];
        float[] rightHeights = new float[SampleCount];
        for (int index = 0; index < SampleCount; index++)
        {
            float time = clip.length * index / SampleCount;
            AnimationMode.SampleAnimationClip(sampleRoot, clip, time);
            leftHeights[index] = referenceRoot.InverseTransformPoint(leftFoot.position).y;
            rightHeights[index] = referenceRoot.InverseTransformPoint(rightFoot.position).y;
        }

        List<float> plantTimes = new();
        foreach (int index in FindPlantIndices(leftHeights))
        {
            plantTimes.Add(clip.length * index / SampleCount);
        }

        foreach (int index in FindPlantIndices(rightHeights))
        {
            plantTimes.Add(clip.length * index / SampleCount);
        }

        plantTimes.Sort();
        return plantTimes;
    }

    /// <summary>
    /// 순환하는 높이 열에서 최저점을 찾습니다.
    /// 이웃한 최저점 사이에서 발이 최소 높이 이상 들리지 않으면 더 높은 쪽을 버립니다.
    /// 샘플 0에 걸린 최저점은 루프 경계이므로 시간 0으로 기록됩니다.
    /// </summary>
    static List<int> FindPlantIndices(float[] heights)
    {
        int count = heights.Length;
        List<int> minima = new();
        for (int index = 0; index < count; index++)
        {
            float previous = heights[(index - 1 + count) % count];
            float next = heights[(index + 1) % count];
            if (heights[index] < previous && heights[index] <= next)
            {
                minima.Add(index);
            }
        }

        bool merged = true;
        while (merged && minima.Count > 1)
        {
            merged = false;
            for (int i = 0; i < minima.Count; i++)
            {
                int current = minima[i];
                int following = minima[(i + 1) % minima.Count];
                float peak = PeakBetween(heights, current, following);
                float higherFloor = Mathf.Max(heights[current], heights[following]);
                if (peak - higherFloor >= MinLiftBetweenPlants)
                {
                    continue;
                }

                minima.Remove(heights[current] >= heights[following] ? current : following);
                merged = true;
                break;
            }
        }

        minima.Sort();
        return minima;
    }

    static float PeakBetween(float[] heights, int fromIndex, int toIndex)
    {
        int count = heights.Length;
        float peak = float.MinValue;
        int index = fromIndex;
        do
        {
            index = (index + 1) % count;
            peak = Mathf.Max(peak, heights[index]);
        }
        while (index != toIndex);

        return peak;
    }
}
#endif

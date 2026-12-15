using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// [오르골] MusicBox 프리팹의 가운데 모형(geometry_0.001)이 지금 놓인 자리에서 제자리 회전하도록 회전 축과 애니메이션을 만듭니다.
/// 모형 메시의 원점(피벗)이 모형 중심이 아니라서 그대로 돌리면 엉뚱한 곳을 축으로 돌기 때문에,
/// 모형 메시 중심 위치에 빈 회전 축(SpinPivot)을 만들고 모형을 그 아래로 옮긴 뒤(보이는 위치는 그대로) 회전 축을 돌립니다.
/// FBX 모델 인스턴스의 자식 계층을 바꾸려면 모델 인스턴스를 풀어야(Unpack) 하므로, 이후 FBX의 계층·Transform 변경은 프리팹에 자동 반영되지 않습니다.
/// (메시·재질 데이터는 계속 FBX 에셋을 참조하므로 메시 수정은 반영됩니다.)
/// 여러 번 실행해도 이미 회전 축이 있으면 계층은 그대로 두고 애니메이션 클립·컨트롤러만 다시 맞춥니다.
/// </summary>
public static class MusicBoxSpinSetup
{
    private const string PrefabPath = "Assets/Prefabs/Items/Valuables/MusicBox.prefab";
    private const string ControllerPath = "Assets/Animations/Item/Music box.controller";
    private const string ClipPath = "Assets/Animations/Item/MusicBoxSpin.anim";
    private const string TargetName = "geometry_0.001";
    private const string PivotName = "SpinPivot";
    private const string StateName = "Spin";

    // 한 바퀴(360도)를 도는 시간(초)입니다. 만든 뒤 Animation 창에서 마지막 키 시간을 바꾸거나 Animator 상태의 Speed로 조절할 수 있습니다.
    private const float SecondsPerTurn = 4f;

    [MenuItem("Tools/Items/MusicBox 제자리 회전 축과 애니메이션 만들기")]
    public static void SetupFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) == null)
        {
            Debug.LogError($"[MusicBox] '{PrefabPath}' 프리팹을 찾지 못했습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            Animator animator = contents.GetComponentInChildren<Animator>(true);
            Transform target = FindDeep(contents.transform, TargetName);
            if (animator == null || target == null)
            {
                Debug.LogError($"[MusicBox] 프리팹에서 Animator 또는 '{TargetName}'을 찾지 못했습니다.");
                return;
            }

            Transform pivot = target.parent != null && target.parent.name == PivotName
                ? target.parent
                : CreatePivot(animator.transform, target);
            if (pivot == null)
            {
                return;
            }

            string pivotPath = AnimationUtility.CalculateTransformPath(pivot, animator.transform);
            AnimationClip clip = SetupClip(pivotPath);
            SetupController(animator, clip);

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[MusicBox] '{TargetName}'을 '{pivotPath}' 축으로 {SecondsPerTurn}초에 한 바퀴씩 제자리 회전하도록 설정했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // 모형 메시 중심에 회전 축을 만들고, 모형을 보이는 위치 그대로 회전 축 아래로 옮깁니다.
    private static Transform CreatePivot(Transform animatorRoot, Transform target)
    {
        Vector3 worldCenter;
        if (target.TryGetComponent(out MeshFilter meshFilter) && meshFilter.sharedMesh != null)
        {
            worldCenter = target.TransformPoint(meshFilter.sharedMesh.bounds.center);
        }
        else if (target.TryGetComponent(out Renderer targetRenderer))
        {
            worldCenter = targetRenderer.bounds.center;
        }
        else
        {
            Debug.LogError($"[MusicBox] '{target.name}'에 MeshFilter나 Renderer가 없어 중심을 계산하지 못했습니다.");
            return null;
        }

        // FBX 모델 인스턴스 안의 자식은 그대로는 옮길 수 없으므로 모델 인스턴스를 풉니다.
        GameObject modelInstanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(target.gameObject);
        if (modelInstanceRoot != null)
        {
            PrefabUtility.UnpackPrefabInstance(
                modelInstanceRoot,
                PrefabUnpackMode.OutermostRoot,
                InteractionMode.AutomatedAction);
        }

        // 회전 축은 Animator가 붙은 모델 루트 바로 아래에 두고 루트와 같은 방향으로 맞춰, 회전 축의 Y가 오르골의 위쪽이 되게 합니다.
        GameObject pivotObject = new(PivotName);
        Transform pivot = pivotObject.transform;
        pivot.SetParent(animatorRoot, false);
        pivot.position = worldCenter;
        pivot.rotation = animatorRoot.rotation;
        pivot.localScale = Vector3.one;
        target.SetParent(pivot, true);
        return pivot;
    }

    // 회전 축의 Y 각도를 0도에서 360도까지 일정한 속도로 돌리는 반복 클립을 만듭니다.
    private static AnimationClip SetupClip(string pivotPath)
    {
        AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipPath);
        if (clip == null)
        {
            clip = new AnimationClip { name = "MusicBox" };
            AssetDatabase.CreateAsset(clip, ClipPath);
        }

        clip.ClearCurves();
        SetEulerCurve(clip, pivotPath, "x", AnimationCurve.Constant(0f, SecondsPerTurn, 0f));
        SetEulerCurve(clip, pivotPath, "y", AnimationCurve.Linear(0f, 0f, SecondsPerTurn, 360f));
        SetEulerCurve(clip, pivotPath, "z", AnimationCurve.Constant(0f, SecondsPerTurn, 0f));

        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    private static void SetEulerCurve(AnimationClip clip, string path, string axis, AnimationCurve curve)
    {
        // localEulerAnglesRaw는 360도를 넘는 회전을 쿼터니언 보간 없이 그대로 돌려, 한 바퀴가 끊김 없이 반복됩니다.
        EditorCurveBinding binding = EditorCurveBinding.FloatCurve(path, typeof(Transform), $"localEulerAnglesRaw.{axis}");
        AnimationUtility.SetEditorCurve(clip, binding, curve);
    }

    // 컨트롤러의 기본 상태를 회전 클립으로 맞추고 Animator에 연결합니다.
    private static void SetupController(Animator animator, AnimationClip clip)
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        }

        if (controller.layers.Length == 0)
        {
            controller.AddLayer("Base Layer");
        }

        AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
        AnimatorState spinState = null;
        foreach (ChildAnimatorState child in stateMachine.states)
        {
            if (child.state.motion == clip || child.state.name == StateName)
            {
                spinState = child.state;
                break;
            }
        }

        if (spinState == null)
        {
            spinState = stateMachine.AddState(StateName);
        }

        spinState.motion = clip;
        stateMachine.defaultState = spinState;
        EditorUtility.SetDirty(controller);

        animator.runtimeAnimatorController = controller;
    }

    private static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name)
        {
            return root;
        }

        foreach (Transform child in root)
        {
            Transform found = FindDeep(child, name);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }
}

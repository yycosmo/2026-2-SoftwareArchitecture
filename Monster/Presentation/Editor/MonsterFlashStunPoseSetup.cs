using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// [몬스터 기절 자세] 해골·집사 Animator Controller에 섬광탄 기절용 'Flash Stun' 레이어를 맞추는 에디터 메뉴입니다.
/// AS_StaggerBreak_02를 나눈 서브클립으로 시작(쓰러짐) → 반복(비틀거림) → 끝(일어남) 상태를 만들고,
/// 남은 기절 시간(StunRemaining)이 끝 클립 길이보다 짧아지면 끝으로 넘어가 기절이 끝나는 순간 일어선 자세가 되게 합니다.
/// 레이어는 마스크 없는 Override, 기본 가중치 0이며, 실행 중에는 MonsterAnimatorBase가 기절 동안만 가중치를 올립니다.
/// 기사는 이 레이어 없이 맞은 순간의 자세로 굳으므로 넣지 않습니다. 두 몬스터 모두 Humanoid 리그라 같은 클립을 그대로 씁니다. 여러 번 실행해도 레이어·상태를 새로 만들지 않고 연결만 맞춥니다.
/// </summary>
public static class MonsterFlashStunPoseSetup
{
    private const string MenuPath = "Tools/Monsters/Add Flash Stun Pose";
    private const string LogPrefix = "[FlashStunPose]";

    private const string StaggerFbxPath =
        "Assets/ThirdParty/TheMightyCat/DamageHitReactAnimationPack/Animations/AS_StaggerBreak_02.FBX";
    private const string StartClipName = "Clip_StaggerBreak_02_Start";
    private const string LoopClipName = "Clip_StaggerBreak_02_Loop";
    private const string EndClipName = "Clip_StaggerBreak_02_End";

    private const string LoopStateName = "StunLoop";
    private const string EndStateName = "StunEnd";

    // 비틀거리다 일어서기로, 일어서던 중 다시 비틀거리기로 넘어갈 때의 크로스페이드 시간(초)입니다.
    private const float ToEndBlendSeconds = 0.15f;
    private const float BackToLoopBlendSeconds = 0.25f;

    private static readonly string[] ControllerPaths =
    {
        "Assets/Animations/Monster/Skeleton/Skeleton.controller",
        "Assets/Animations/Monster/ButlerAnimator.controller",
    };

    [MenuItem(MenuPath)]
    public static void Setup()
    {
        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(StaggerFbxPath).OfType<AnimationClip>().ToArray();
        AnimationClip startClip = clips.FirstOrDefault(clip => clip.name == StartClipName);
        AnimationClip loopClip = clips.FirstOrDefault(clip => clip.name == LoopClipName);
        AnimationClip endClip = clips.FirstOrDefault(clip => clip.name == EndClipName);
        if (startClip == null || loopClip == null || endClip == null)
        {
            Debug.LogError($"{LogPrefix} {StaggerFbxPath}에서 {StartClipName}·{LoopClipName}·{EndClipName} 서브클립을 찾지 못했습니다.");
            return;
        }

        int updatedCount = 0;
        foreach (string controllerPath in ControllerPaths)
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
            {
                Debug.LogWarning($"{LogPrefix} Animator Controller를 찾지 못해 건너뜁니다: {controllerPath}");
                continue;
            }

            EnsureStunPoseLayer(controller, startClip, loopClip, endClip);
            updatedCount++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log(
            $"{LogPrefix} Animator {updatedCount}개에 '{MonsterAnimatorBase.FlashStunLayerName}' 레이어(" +
            $"{MonsterAnimatorBase.StunStartStateName} → {LoopStateName} → {EndStateName}, 끝 전환 기준 {endClip.length:0.###}초)를 맞췄습니다.");
    }

    [MenuItem(MenuPath, true)]
    private static bool ValidateSetup()
    {
        // 플레이 중에는 Animator Controller 변경이 섞이지 않도록 메뉴를 끕니다.
        return !EditorApplication.isPlayingOrWillChangePlaymode;
    }

    /// <summary>
    /// Flash Stun 레이어가 없으면 맨 위에 추가하고, 레이어 설정(Override·마스크 없음·기본 가중치 0)과
    /// StunRemaining 파라미터, 시작·반복·끝 상태(클립, Write Defaults 끔)와 그 사이 전이를 맞춥니다.
    /// </summary>
    private static void EnsureStunPoseLayer(
        AnimatorController controller,
        AnimationClip startClip,
        AnimationClip loopClip,
        AnimationClip endClip)
    {
        string layerName = MonsterAnimatorBase.FlashStunLayerName;
        int layerIndex = Array.FindIndex(controller.layers, layer => layer.name == layerName);
        if (layerIndex < 0)
        {
            // AddLayer는 상태 머신을 컨트롤러의 하위 에셋으로 함께 만들어 줍니다.
            controller.AddLayer(layerName);
            layerIndex = controller.layers.Length - 1;
        }

        // layers는 복사본을 돌려주므로 고친 뒤 통째로 다시 넣어야 저장됩니다.
        AnimatorControllerLayer[] layers = controller.layers;
        AnimatorControllerLayer stunLayer = layers[layerIndex];
        stunLayer.defaultWeight = 0f;
        stunLayer.blendingMode = AnimatorLayerBlendingMode.Override;
        stunLayer.avatarMask = null;
        stunLayer.iKPass = false;
        controller.layers = layers;

        string remainingParameter = MonsterAnimatorBase.StunRemainingParameterName;
        if (controller.parameters.All(parameter => parameter.name != remainingParameter))
        {
            controller.AddParameter(remainingParameter, AnimatorControllerParameterType.Float);
        }

        AnimatorStateMachine stateMachine = stunLayer.stateMachine;
        AnimatorState start = EnsureState(stateMachine, MonsterAnimatorBase.StunStartStateName, startClip, new Vector3(300f, 0f));
        AnimatorState loop = EnsureState(stateMachine, LoopStateName, loopClip, new Vector3(300f, 100f));
        AnimatorState end = EnsureState(stateMachine, EndStateName, endClip, new Vector3(300f, 200f));
        stateMachine.defaultState = start;

        // 남은 기절 시간이 끝 클립 길이보다 짧아지면 일어서기 시작해, 기절이 끝나는 순간 일어선 자세가 됩니다.
        float endSeconds = endClip.length;

        // 짧은 기절이면 쓰러지는 도중에도 바로 일어서기로 넘어갑니다. 위에 있는 전이가 먼저 검사됩니다.
        AddTransition(start, end, ToEndBlendSeconds, AnimatorConditionMode.Less, endSeconds);
        AnimatorStateTransition startToLoop = start.AddTransition(loop);
        startToLoop.hasExitTime = true;
        startToLoop.exitTime = 1f;
        startToLoop.hasFixedDuration = true;
        startToLoop.duration = 0f;

        AddTransition(loop, end, ToEndBlendSeconds, AnimatorConditionMode.Less, endSeconds);
        // 일어서던 중 섬광을 다시 맞아 기절이 늘어나면 비틀거리기로 돌아갑니다.
        AddTransition(end, loop, BackToLoopBlendSeconds, AnimatorConditionMode.Greater, endSeconds);

        EditorUtility.SetDirty(stateMachine);
        EditorUtility.SetDirty(controller);
    }

    /// <summary>
    /// 이름으로 상태를 찾거나 만들고, 클립과 Write Defaults(끔)를 맞춘 뒤 기존 전이를 비웁니다.
    /// 레이어 가중치로만 보이고 숨기므로, 클립에 없는 값을 기본값으로 덮어쓰지 않게 Write Defaults를 끕니다.
    /// </summary>
    private static AnimatorState EnsureState(AnimatorStateMachine stateMachine, string stateName, AnimationClip clip, Vector3 position)
    {
        AnimatorState state = stateMachine.states
            .Select(child => child.state)
            .FirstOrDefault(candidate => candidate.name == stateName);
        if (state == null)
        {
            state = stateMachine.AddState(stateName, position);
        }

        state.motion = clip;
        state.writeDefaultValues = false;
        foreach (AnimatorStateTransition transition in state.transitions)
        {
            state.RemoveTransition(transition);
        }

        return state;
    }

    private static void AddTransition(
        AnimatorState from,
        AnimatorState to,
        float blendSeconds,
        AnimatorConditionMode mode,
        float threshold)
    {
        AnimatorStateTransition transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.hasFixedDuration = true;
        transition.duration = blendSeconds;
        transition.AddCondition(mode, threshold, MonsterAnimatorBase.StunRemainingParameterName);
    }
}

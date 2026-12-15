using Fusion.Editor;
using MoreMountains.Feedbacks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// [차량 경적] VehicleRoot 프리팹에 경적을 조립합니다.
/// 1. 고른 경적 소리를 효과음 라이브러리에서 Assets/Sound로 그대로 복사합니다(파일 내용은 바꾸지 않습니다).
/// 2. 차량의 엔진 소리 MMF_Player(Feedback_Engine)를 복제해 Feedback_Horn을 만들고, MMSoundManager Sound 피드백에 경적 소리를 넣은 뒤
///    누르는 동안 계속 나도록 Loop와 StopSoundOnFeedbackStop만 켭니다. 음량 같은 나머지 값은 Feedback_Engine 그대로 두며, 조절은 Feedback_Horn Inspector에서 합니다.
/// 3. VehicleNetwork 오브젝트에 VehicleHorn을 붙이고 좌석 상태와 Feedback_Horn을 연결합니다.
/// 4. 차량 NetworkObject가 VehicleHorn을 NetworkBehaviour로 등록하도록 프리팹과 Lobby·InGame 씬을 Fusion으로 다시 베이크합니다.
///    두 씬은 차량 NetworkObject의 NetworkedBehaviours 목록을 씬에서 덮어쓰고 있어, 프리팹만 베이크하면 씬의 차량에서는 VehicleHorn이 돌지 않습니다.
/// 다시 실행하면 Feedback_Horn을 지우고 Feedback_Engine에서 새로 복제하므로, Inspector에서 바꾼 Feedback_Horn 값은 사라집니다.
/// </summary>
public static class VehicleHornSetup
{
    private const string MenuPath = "Tools/Vehicle/Add Horn To VehicleRoot";
    private const string LogPrefix = "[VehicleHornSetup]";
    private const string PrefabPath = "Assets/Prefabs/Environment/VehicleRoot.prefab";
    private static readonly string[] VehicleScenePaths =
    {
        "Assets/Scenes/Lobby.unity",
        "Assets/Scenes/InGame.unity"
    };
    private const string SourceClipPath = "Assets/UniversalAudioSFX/CarsSounds/Model2/SFX_Honk01.wav";
    private const string ClipFolder = "Assets/Sound/Environment/Vehicle";
    private const string ClipPath = ClipFolder + "/SFX_Honk01.wav";
    private const string TemplatePlayerName = "Feedback_Engine";
    private const string HornPlayerName = "Feedback_Horn";

    [MenuItem(MenuPath)]
    public static void Setup()
    {
        AudioClip clip = EnsureClip();
        if (clip == null)
        {
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (contents == null)
        {
            Debug.LogError($"{LogPrefix} {PrefabPath} 프리팹을 열지 못했습니다.");
            return;
        }

        try
        {
            // 좌석 상태가 있는 VehicleNetwork 오브젝트에 붙여, 차량 NetworkObject가 경적 상태를 함께 복제하게 합니다.
            VehicleBoardingState boardingState = contents.GetComponentInChildren<VehicleBoardingState>(true);
            if (boardingState == null)
            {
                Debug.LogError($"{LogPrefix} {PrefabPath}에서 VehicleBoardingState를 찾지 못해 경적을 붙이지 못했습니다.");
                return;
            }

            MMF_Player template = FindPlayer(contents.transform, TemplatePlayerName);
            MMF_MMSoundManagerSound templateSound = template != null
                ? template.GetFeedbackOfType<MMF_MMSoundManagerSound>()
                : null;
            if (templateSound == null)
            {
                Debug.LogError($"{LogPrefix} {PrefabPath}에서 복제할 소리 MMF_Player({TemplatePlayerName})를 찾지 못해 경적 소리를 만들지 못했습니다.");
                return;
            }

            // 예전에 만든 Feedback_Horn은 지우고 Feedback_Engine 값 그대로 새로 복제합니다.
            MMF_Player oldHornPlayer = FindPlayer(contents.transform, HornPlayerName);
            if (oldHornPlayer != null)
            {
                Object.DestroyImmediate(oldHornPlayer.gameObject);
            }

            GameObject copy = Object.Instantiate(template.gameObject, template.transform.parent);
            copy.name = HornPlayerName;
            MMF_Player hornPlayer = copy.GetComponent<MMF_Player>();
            // 소리를 바꾸고, 누르는 동안 계속 나도록 반복 재생(Loop)과 뗄 때 멈춤만 켭니다. 나머지 값은 Feedback_Engine 그대로 둡니다.
            MMF_MMSoundManagerSound hornSound = hornPlayer.GetFeedbackOfType<MMF_MMSoundManagerSound>();
            hornSound.Sfx = clip;
            hornSound.Loop = true;
            hornSound.StopSoundOnFeedbackStop = true;
            hornSound.Timing.RepeatForever = false;
            EditorUtility.SetDirty(hornPlayer);

            GameObject target = boardingState.gameObject;
            VehicleHorn horn = target.GetComponent<VehicleHorn>();
            if (horn == null)
            {
                horn = target.AddComponent<VehicleHorn>();
            }

            SerializedObject hornObject = new(horn);
            hornObject.FindProperty("boardingState").objectReferenceValue = boardingState;
            hornObject.FindProperty("hornPlayer").objectReferenceValue = hornPlayer;
            hornObject.ApplyModifiedPropertiesWithoutUndo();

            // 새로 붙인 NetworkBehaviour는 NetworkObject의 NetworkedBehaviours에 들어가야 Fusion이 FixedUpdateNetwork·Render를 부릅니다.
            new NetworkObjectBakerEditTime().Bake(contents);

            PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath, out bool success);
            if (!success)
            {
                Debug.LogError($"{LogPrefix} {PrefabPath} 저장에 실패했습니다.");
                return;
            }

            Debug.Log($"{LogPrefix} {PrefabPath}에 경적({HornPlayerName}, {ClipPath})을 조립했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        foreach (string scenePath in VehicleScenePaths)
        {
            BakeVehicleScene(scenePath);
        }
    }

    /// <summary>
    /// 씬의 NetworkObject를 Fusion으로 다시 베이크하고 저장합니다. 씬이 열려 있지 않으면 추가로 열었다가 저장 후 닫습니다.
    /// 열어 둔 씬에 저장하지 않은 수정이 있으면 그 수정까지 저장하지 않도록 베이크만 하고 저장은 사용자에게 맡깁니다.
    /// </summary>
    private static void BakeVehicleScene(string scenePath)
    {
        Scene scene = SceneManager.GetSceneByPath(scenePath);
        bool openedByTool = !scene.isLoaded;
        if (openedByTool)
        {
            scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        }

        bool canAutoSave = openedByTool || !scene.isDirty;
        try
        {
            NetworkObjectPostprocessor.BakeScene(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!canAutoSave)
            {
                Debug.LogWarning($"{LogPrefix} {scenePath}에 저장하지 않은 수정이 있어 베이크만 하고 저장하지 않았습니다. 확인 후 씬을 저장하세요.");
                return;
            }

            if (EditorSceneManager.SaveScene(scene))
            {
                Debug.Log($"{LogPrefix} {scenePath}를 베이크해 차량 경적을 등록하고 저장했습니다.");
            }
            else
            {
                Debug.LogError($"{LogPrefix} {scenePath}를 저장하지 못했습니다. 씬을 열어 직접 저장하세요.");
            }
        }
        finally
        {
            if (openedByTool)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }

    /// <summary>
    /// 경적 소리를 라이브러리에서 Assets/Sound로 복사합니다. 이미 있으면 그대로 씁니다.
    /// </summary>
    private static AudioClip EnsureClip()
    {
        AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
        if (clip != null)
        {
            return clip;
        }

        if (!AssetDatabase.IsValidFolder(ClipFolder))
        {
            AssetDatabase.CreateFolder("Assets/Sound/Environment", "Vehicle");
        }

        if (!AssetDatabase.CopyAsset(SourceClipPath, ClipPath))
        {
            Debug.LogError($"{LogPrefix} {SourceClipPath}를 {ClipPath}로 복사하지 못했습니다.");
            return null;
        }

        clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
        if (clip == null)
        {
            Debug.LogError($"{LogPrefix} 복사한 {ClipPath}를 AudioClip으로 읽지 못했습니다.");
        }

        return clip;
    }

    private static MMF_Player FindPlayer(Transform root, string objectName)
    {
        foreach (MMF_Player player in root.GetComponentsInChildren<MMF_Player>(true))
        {
            if (player.name == objectName)
            {
                return player;
            }
        }

        return null;
    }
}

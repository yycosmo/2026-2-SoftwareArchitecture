using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

/// <summary>
/// 테스트 씬을 열어 둔 채 Play하면 Bootstrap부터 시작해 세션을 만든 뒤 그 테스트 씬으로 들어가게 합니다.
/// 테스트 씬은 PersistentRoot와 세션이 있어야 설치되므로, 실제 부팅 흐름을 그대로 거치게 하는 것입니다.
/// 테스트 씬이 아닌 씬에서 Play하면 아무것도 바꾸지 않습니다.
/// </summary>
[InitializeOnLoad]
internal static class TestScenePlayModeStarter
{
    private const string TestSceneFolder = "Assets/Scenes/TestScene/";
    private const string BootstrapScenePath = "Assets/Scenes/Bootstrap.unity";

    static TestScenePlayModeStarter()
    {
        EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
    }

    private static void HandlePlayModeStateChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode)
        {
            PrepareTestScenePlay();
        }
        else if (change == PlayModeStateChange.EnteredEditMode)
        {
            Clear();
        }
    }

    private static void PrepareTestScenePlay()
    {
        Clear();
        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.path.StartsWith(TestSceneFolder))
        {
            return;
        }

        // Play 중에는 테스트 씬을 디스크에서 다시 불러오므로, 저장하지 않은 수정은 반영되지 않습니다.
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            EditorApplication.isPlaying = false;
            return;
        }

        EditorSceneManager.playModeStartScene =
            AssetDatabase.LoadAssetAtPath<SceneAsset>(BootstrapScenePath);
        SessionState.SetString(PersistentRoot.EditorTestSceneKey, activeScene.name);
    }

    private static void Clear()
    {
        EditorSceneManager.playModeStartScene = null;
        SessionState.EraseString(PersistentRoot.EditorTestSceneKey);
    }
}

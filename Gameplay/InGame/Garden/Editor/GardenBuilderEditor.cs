using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 정원 생성기 인스펙터에 시드로 미리보기를 만들고 지우는 버튼을 답니다.
/// 미리보기는 게임과 같은 코드로 만들며, 저장되지 않게 표시하고 지울 때 옮긴 오브젝트와 지형 데이터를 되돌립니다.
/// </summary>
[CustomEditor(typeof(GardenBuilder))]
public sealed class GardenBuilderEditor : Editor
{
    private const string SeedKey = "GardenBuilderEditor.Seed";

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        GardenBuilder builder = (GardenBuilder)target;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("미리보기", EditorStyles.boldLabel);
        int seed = EditorGUILayout.IntField("시드", SessionState.GetInt(SeedKey, 1));
        SessionState.SetInt(SeedKey, seed);

        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("미리보기 만들기"))
            {
                builder.Build(seed);
            }

            if (GUILayout.Button("무작위 시드로 미리보기"))
            {
                seed = Random.Range(1, int.MaxValue);
                SessionState.SetInt(SeedKey, seed);
                builder.Build(seed);
            }

            if (GUILayout.Button("미리보기 지우기"))
            {
                builder.Clear();
            }
        }

        if (builder.IsBuilt && !EditorApplication.isPlaying)
        {
            EditorGUILayout.HelpBox("미리보기 중입니다. 씬 저장·씬 닫기·플레이·스크립트 다시 불러오기 직전에 자동으로 지워집니다.", MessageType.Info);
        }
    }
}

/// <summary>
/// 인스펙터가 닫혀 있어도 정원 미리보기가 씬에 저장되거나 남지 않게, 저장·닫기·플레이·스크립트 다시 불러오기 직전에 지웁니다.
/// </summary>
[InitializeOnLoad]
public static class GardenPreviewGuard
{
    static GardenPreviewGuard()
    {
        EditorSceneManager.sceneSaving += (_, _) => ClearAll();
        EditorSceneManager.sceneClosing += (_, _) => ClearAll();
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                ClearAll();
            }
        };
        AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
    }

    public static void ClearAll()
    {
        if (EditorApplication.isPlaying)
        {
            return;
        }

        foreach (GardenBuilder builder in Object.FindObjectsByType<GardenBuilder>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (builder.IsBuilt)
            {
                builder.Clear();
            }
        }
    }
}

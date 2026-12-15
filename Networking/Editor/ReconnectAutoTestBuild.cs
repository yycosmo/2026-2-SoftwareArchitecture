using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// [임시 테스트] 재접속 자동 검증용 배치 모드 도구입니다. 검증이 끝나면 이 파일을 지워도 됩니다.
/// - AddConnectionPresenceToPlayerPrefab: Player 프리팹 루트에 PlayerConnectionPresence를 붙입니다(없을 때만).
/// - BuildWindowsDevelopment: 빌드 설정의 활성 씬으로 Windows Development 플레이어를 만듭니다.
///   출력 경로는 명령줄 -buildOutput 값을 씁니다.
/// </summary>
public static class ReconnectAutoTestBuild
{
    private const string PlayerPrefabPath = "Assets/Prefabs/Player/Player.prefab";

    public static void AddConnectionPresenceToPlayerPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            if (root.GetComponent<PlayerConnectionPresence>() != null)
            {
                Debug.Log($"[AUTOTEST] {PlayerPrefabPath}에 PlayerConnectionPresence가 이미 있습니다.");
                return;
            }

            root.AddComponent<PlayerConnectionPresence>();
            PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            Debug.Log($"[AUTOTEST] {PlayerPrefabPath}에 PlayerConnectionPresence를 추가했습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
    }

    public static void BuildWindowsDevelopment()
    {
        string outputPath = GetArgument("-buildOutput") ?? "Builds/ReconnectAutoTest/AlphaProject.exe";
        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled)
            .Select(scene => scene.path)
            .ToArray();

        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
            options = BuildOptions.Development
        });

        Debug.Log(
            $"[AUTOTEST] 빌드 결과 {report.summary.result}, 오류 {report.summary.totalErrors}개, 출력 {outputPath}");
        if (report.summary.result != BuildResult.Succeeded)
        {
            EditorApplication.Exit(1);
        }
    }

    private static string GetArgument(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return arguments[index + 1];
            }
        }

        return null;
    }
}

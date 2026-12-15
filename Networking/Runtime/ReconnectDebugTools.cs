#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Text;
using Fusion;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// [임시 테스트] 재접속 기능을 ParrelSync로 직접 확인하기 위한 디버그 도구입니다. 에디터와 Development 빌드에서만 컴파일됩니다.
/// - F8: 실제로 연결이 끊긴 것처럼 Runner를 ConnectionTimeout 사유로 종료합니다.
///   Client에서 누르면 Host가 아바타를 유예 시간 동안 보존하고, 이 Client는 메인 메뉴에서 자동 재접속을 시작합니다.
///   Host에서 누르면 남은 Client 중 한 명이 호스트를 승계하고, 이 피어는 Client로 자동 재접속해 자기 아바타를 되찾습니다.
/// - Host 화면 왼쪽 위: 재접속을 기다리는 아바타와 남은 유예 시간을 보여 줍니다(기다리는 아바타가 있을 때만).
/// 씬·프리팹 연결 없이 앱 시작 때 스스로 생성됩니다. 기능 검증이 끝나면 이 파일만 지우면 됩니다.
/// </summary>
public sealed class ReconnectDebugTools : MonoBehaviour
{
    private readonly StringBuilder overlayText = new();
    private SessionCoordinator sessionCoordinator;
    private GUIStyle overlayStyle;

    /// <summary>
    /// 첫 씬이 뜬 뒤 씬을 넘어 유지되는 디버그 오브젝트를 하나 만듭니다.
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateInstance()
    {
        GameObject root = new GameObject($"[임시 테스트] {nameof(ReconnectDebugTools)}");
        DontDestroyOnLoad(root);
        root.AddComponent<ReconnectDebugTools>();
    }

    private void Update()
    {
        // F9는 화면 크게 만들기에, F6·F7은 다른 디버그 도구에 쓰이므로 비어 있는 F8을 씁니다.
        if (Keyboard.current == null || !Keyboard.current.f8Key.wasPressedThisFrame)
        {
            return;
        }

        SimulateConnectionLoss();
    }

    /// <summary>
    /// Runner를 연결 끊김 사유로 종료합니다. 사용자가 세션을 떠난 것이 아니므로 SessionCoordinator가
    /// 예기치 않은 종료(ConnectionLost)로 기록하고 재참가 정보를 남깁니다.
    /// 다른 피어에는 이 플레이어가 나간 것으로 전달되어 아바타 보존(또는 Host였다면 호스트 승계) 흐름을 탑니다.
    /// </summary>
    private void SimulateConnectionLoss()
    {
        NetworkRunner runner = FindSessionRunner();
        if (runner == null || !runner.IsRunning)
        {
            Debug.Log($"[임시 테스트] {nameof(ReconnectDebugTools)}: 참가 중인 세션이 없어 끊김을 흉내 내지 않습니다.");
            return;
        }

        if (runner.GameMode == GameMode.Single)
        {
            Debug.Log($"[임시 테스트] {nameof(ReconnectDebugTools)}: 싱글 플레이에서는 끊김을 흉내 내지 않습니다.");
            return;
        }

        Debug.Log($"[임시 테스트] {nameof(ReconnectDebugTools)}: 연결 끊김을 흉내 냅니다. (ShutdownReason.ConnectionTimeout)");
        _ = runner.Shutdown(true, ShutdownReason.ConnectionTimeout);
    }

    private void OnGUI()
    {
        NetworkRunner runner = FindSessionRunner();
        if (runner == null ||
            !runner.IsRunning ||
            !runner.IsServer ||
            !runner.TryGetComponent(out PlayerRebindService rebindService))
        {
            return;
        }

        overlayText.Clear();
        foreach (PlayerConnectionPresence presence in rebindService.DisconnectedAvatars)
        {
            string key = presence.Key.ToString();
            overlayText.AppendLine(
                $"재접속 대기: {key.Substring(0, 8)}…  남은 시간 {presence.RemainingGraceSeconds:0}초");
        }

        if (overlayText.Length == 0)
        {
            return;
        }

        overlayStyle ??= new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.UpperLeft,
            fontSize = 16
        };
        GUILayout.BeginArea(new Rect(10f, 10f, 420f, 200f));
        GUILayout.Label(overlayText.ToString(), overlayStyle);
        GUILayout.EndArea();
    }

    private NetworkRunner FindSessionRunner()
    {
        if (sessionCoordinator == null)
        {
            sessionCoordinator = FindAnyObjectByType<SessionCoordinator>();
        }

        return sessionCoordinator != null
            ? sessionCoordinator.CurrentRuntime?.Runner
            : null;
    }
}
#endif

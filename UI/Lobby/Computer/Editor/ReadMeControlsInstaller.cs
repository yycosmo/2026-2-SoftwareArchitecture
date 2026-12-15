using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터 ReadMe] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)의 ReadMe.txt 창에 조작키 키캡 줄을 넣습니다.
/// 창을 키우고, 본문(Body)의 목표·순서 글자(Text)는 번역 연결을 유지한 채 두고 나머지 자식을 지운 뒤
/// RetroDesktopPrefabBuilder.BuildHelpBody로 제목·키캡 줄·ESC 안내를 다시 만듭니다. 다시 실행해도 결과가 같습니다.
/// 프리팹을 통째로 다시 만들면 내부 오브젝트 ID가 바뀌어 씬 연결이 끊기므로, 다른 설치 도구처럼 프리팹을 열어 제자리에서 바꿉니다.
/// 새로 생긴 글자(제목·ESC 안내)의 번역·언어별 폰트는 Tools/Settings Language/1 → 3을 다시 실행해 붙입니다.
/// </summary>
public static class ReadMeControlsInstaller
{
    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "11. ReadMe 창에 조작키 키캡 줄 넣기")]
    public static void InstallFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            RectTransform window = contents.transform.Find("Desktop/Windows/HelpWindow") as RectTransform;
            Transform introTransform = window != null ? window.Find("Body/Text") : null;
            if (introTransform == null)
            {
                Debug.LogError("[LobbyComputer] 화면 프리팹에서 ReadMe 창 본문 글자(Desktop/Windows/HelpWindow/Body/Text)를 찾지 못했습니다.");
                return;
            }

            RetroDesktopPrefabBuilder.PrepareResources();
            window.sizeDelta = RetroDesktopPrefabBuilder.HelpWindowSize;
            window.anchoredPosition = RetroDesktopPrefabBuilder.HelpWindowOffset;

            RectTransform body = (RectTransform)introTransform.parent;
            for (int index = body.childCount - 1; index >= 0; index--)
            {
                Transform child = body.GetChild(index);
                if (child != introTransform)
                {
                    Object.DestroyImmediate(child.gameObject);
                }
            }

            if (body.TryGetComponent(out VerticalLayoutGroup oldLayout))
            {
                Object.DestroyImmediate(oldLayout);
            }

            RetroDesktopPrefabBuilder.BuildHelpBody(body, introTransform.GetComponent<TextMeshProUGUI>());
            PrefabUtility.SaveAsPrefabAsset(contents, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }

        Debug.Log("[LobbyComputer] ReadMe 창에 조작키 키캡 줄을 넣었습니다. Tools/Settings Language/1 → 3을 실행해 새 글자에 번역을 붙이세요.");
    }
}

using TMPro;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [잔액] 이미 만든 모니터 화면 프리팹(LobbyComputerScreen)의 작업 표시줄에서, 시계 칸 안에 글자로만 있던 공동 자금 표시를
/// 시계 칸 왼쪽의 잔액 패널(금화 아이콘 + 'Balance' 라벨 + 큰 금액)로 바꿉니다.
/// 프리팹을 다시 만들면 내부 오브젝트 ID가 바뀌어 씬 연결이 끊길 수 있으므로, TreasureHunterAppInstaller처럼 프리팹을 열어 제자리에서 고칩니다.
/// 시계 칸은 시계만 들어가게 줄이고, 예전 금액 글자(FundsText)는 지우며, 열린 창 버튼 줄은 잔액 패널 왼쪽에서 끝나게 줄입니다.
/// 이미 잔액 패널이 있으면 금화만 지금 모양(매끈한 원판 + $ 글자)으로 맞춥니다.
/// </summary>
public static class TaskbarBalanceInstaller
{
    private const string PanelName = "BalancePanel";

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "10. 작업 표시줄 보유 금액을 잔액 패널로 바꾸기")]
    public static void InstallFromMenu()
    {
        string path = RetroDesktopPrefabBuilder.PrefabPath;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
        {
            Debug.LogWarning($"[LobbyComputer] '{path}'가 없어 잔액 패널을 넣을 화면 프리팹이 없습니다.");
            return;
        }

        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        try
        {
            RetroTaskbar taskbar = contents.GetComponentInChildren<RetroTaskbar>(true);
            if (taskbar == null)
            {
                Debug.LogError("[LobbyComputer] 화면 프리팹에서 작업 표시줄(RetroTaskbar)을 찾지 못했습니다.");
                return;
            }

            RectTransform bar = (RectTransform)taskbar.transform;
            Transform existingPanel = bar.Find(PanelName);
            if (existingPanel != null)
            {
                // 이미 패널이 있으면 금화만 지금 모양(매끈한 원판 + $ 글자)으로 맞춥니다. 패널의 다른 내용은 그대로 둡니다.
                if (existingPanel.Find("Coin") is not RectTransform coinRect)
                {
                    Debug.LogWarning("[LobbyComputer] 잔액 패널에서 금화(Coin)를 찾지 못해 바꾸지 않았습니다.");
                    return;
                }

                RetroDesktopPrefabBuilder.PrepareResources();
                RetroDesktopPrefabBuilder.BuildBalanceCoin(coinRect);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                Debug.Log("[LobbyComputer] 잔액 패널이 이미 있어 금화만 매끈한 원판과 $ 글자로 바꿨습니다.");
                return;
            }

            SerializedObject taskbarObject = new(taskbar);
            TMP_Text oldFundsText = taskbarObject.FindProperty("fundsText").objectReferenceValue as TMP_Text;
            TMP_Text clockText = taskbarObject.FindProperty("clockText").objectReferenceValue as TMP_Text;
            RectTransform taskButtons = taskbarObject.FindProperty("taskButtonContainer").objectReferenceValue as RectTransform;
            if (clockText == null || clockText.transform.parent is not RectTransform tray)
            {
                Debug.LogError("[LobbyComputer] 작업 표시줄에서 시계 글자(clockText)와 그 칸(Tray)을 찾지 못했습니다.");
                return;
            }

            // 시계 칸을 시계만 들어가는 폭으로 줄입니다. 오른쪽 끝 기준이라 왼쪽이 줄어듭니다.
            tray.sizeDelta = new Vector2(RetroDesktopPrefabBuilder.ClockTrayWidth, tray.sizeDelta.y);
            RetroDesktopPrefabBuilder.FitClockText((RectTransform)clockText.transform);

            // 예전 금액 글자는 시계 칸 안에 있었으므로, 그 칸 안에 있을 때만 지웁니다(다른 곳으로 옮겨 쓰는 경우는 건드리지 않음).
            if (oldFundsText != null && oldFundsText.transform.parent == tray)
            {
                Object.DestroyImmediate(oldFundsText.gameObject);
            }

            // 열린 창 버튼 줄이 잔액 패널 밑으로 들어가지 않게 오른쪽 끝을 패널 왼쪽으로 당깁니다.
            if (taskButtons != null)
            {
                taskButtons.offsetMax = new Vector2(-RetroDesktopPrefabBuilder.TaskButtonsRightInset, taskButtons.offsetMax.y);
            }

            RetroDesktopPrefabBuilder.PrepareResources();
            RetroDesktopPrefabBuilder.BuildTaskbarBalance(bar, out TextMeshProUGUI balanceLabel, out TextMeshProUGUI amountText);
            LobbyComputerEditorUtility.SetRef(taskbar, "fundsText", amountText);
            LobbyComputerEditorUtility.SetRef(taskbar, "balanceLabel", balanceLabel);

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            Debug.Log("[LobbyComputer] 작업 표시줄 보유 금액을 잔액 패널(BalancePanel)로 바꿨습니다.");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}

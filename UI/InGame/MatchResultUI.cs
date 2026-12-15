using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

/// <summary>
/// 매치 결과를 구독해 가방을 닫고 종료 입력 모드로 넘깁니다.
/// 전원 사망 화면은 DeathScreenUI의 사망 화면이 맡습니다.
/// </summary>
[MovedFrom(true, sourceClassName: "MatchResultView")]
[DisallowMultipleComponent]
public sealed class MatchResultUI : MonoBehaviour
{
    private IInGameMatchState matchState;
    private IInputModeService inputModes;
    private IBackpackCommands backpackCommands;

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(
        IInGameMatchState activeMatchState,
        LocalPlayerContext context)
    {
        Unbind();
        matchState = activeMatchState;
        inputModes = context.InputModes;
        backpackCommands = context.BackpackCommands;
        if (matchState == null)
        {
            return;
        }

        matchState.SnapshotChanged += HandleSnapshotChanged;
        HandleSnapshotChanged(matchState.Snapshot);
    }

    public void Unbind()
    {
        if (matchState != null)
        {
            matchState.SnapshotChanged -= HandleSnapshotChanged;
        }

        matchState = null;
        inputModes = null;
        backpackCommands = null;
    }

    private void HandleSnapshotChanged(MatchSnapshot snapshot)
    {
        if (snapshot.Result == InGameMatchResult.None)
        {
            return;
        }

        backpackCommands?.RequestCloseBackpack();
        inputModes?.EnterTerminalMode(
            snapshot.Result == InGameMatchResult.AllPlayersDead
                ? LocalInputMode.GameOver
                : LocalInputMode.Reward);
    }
}

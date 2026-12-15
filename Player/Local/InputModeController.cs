using System;
using System.Collections.Generic;
using UnityEngine;

public enum LocalInputMode
{
    Gameplay,
    Backpack,
    Pause,
    Spectator,
    LobbyMap,
    Reward,
    GameOver,
    // [로비 컴퓨터] 모니터로 줌인해 레트로 바탕화면을 마우스로 조작하는 동안의 모드입니다. 기존 값을 유지하려고 끝에 추가합니다.
    Computer
}

[DisallowMultipleComponent]
public sealed class InputModeController : MonoBehaviour, IInputModeService
{
    private readonly struct ModeEntry
    {
        public ModeEntry(int token, LocalInputMode mode)
        {
            Token = token;
            Mode = mode;
        }

        public int Token { get; }
        public LocalInputMode Mode { get; }
    }

    private readonly List<ModeEntry> modeStack = new();
    private int nextToken = 1;
    private bool isPlayerBound;
    // 다음 LateUpdate에서 커서를 다시 적용할지입니다. 처음 켜질 때 한 번 적용합니다.
    private bool isCursorDirty = true;

    public LocalInputMode CurrentMode => modeStack.Count > 0
        ? modeStack[^1].Mode
        : LocalInputMode.Gameplay;

    public bool AllowsGameplayInput => CurrentMode == LocalInputMode.Gameplay;
    public bool AllowsBackpackInput => CurrentMode == LocalInputMode.Backpack;
    public bool AllowsSpectatorInput => CurrentMode == LocalInputMode.Spectator;
    // 컴퓨터 사용 중의 Pause 키는 Pause 메뉴 대신 LocalInputController.MenuBackRequested로 창 닫기·컴퓨터 나가기에 씁니다.
    public bool AllowsPauseInput =>
        CurrentMode != LocalInputMode.Reward &&
        CurrentMode != LocalInputMode.GameOver &&
        CurrentMode != LocalInputMode.Computer;

    public event Action<LocalInputMode> ModeChanged;

    private void OnDisable()
    {
        // 커서는 다음 화면이 정합니다. 다음 세션 씬의 InputModeController가 숨기고, 메인 메뉴는 MainMenuUIController가 보입니다.
        // 여기서 커서를 보이면 씬 전환 로딩 화면 가운데에 커서가 뜹니다.
        isPlayerBound = false;
        ResetModes();
    }

    private void LateUpdate()
    {
        // 한 프레임 동안의 모드·연결 변경을 프레임 끝에 마지막 상태로 한 번만 적용합니다.
        // 로비 첫 입장처럼 연결 직후 바로 컴퓨터 화면으로 들어갈 때 커서를 잠갔다 곧바로 풀지 않게 합니다.
        // 에디터의 ESC나 창 전환으로 풀린 잠금도 다시 겁니다.
        if (isCursorDirty ||
            (ShouldLockCursor &&
             Application.isFocused &&
             Cursor.lockState != CursorLockMode.Locked))
        {
            isCursorDirty = false;
            ApplyCursor();
        }
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus)
        {
            isCursorDirty = true;
        }
    }

    /// <summary>
    /// 로컬 플레이어 바인딩 여부를 알려 시점 조작 중에만 커서를 잠그게 합니다.
    /// </summary>
    public void SetPlayerBound(bool isBound)
    {
        if (isPlayerBound == isBound)
        {
            return;
        }

        isPlayerBound = isBound;
        isCursorDirty = true;
    }

    public int PushMode(LocalInputMode mode)
    {
        if (mode == LocalInputMode.Gameplay)
        {
            return 0;
        }

        int token = nextToken++;
        ModeEntry entry = new(token, mode);
        // 관전(사망 데스캠·아군 관전)은 메뉴가 아니라 바탕 상태라, 열려 있는 ESC 메뉴·지도·가방 아래에 둡니다.
        // 그 창을 닫으면 관전으로 돌아갑니다.
        if (mode == LocalInputMode.Spectator)
        {
            modeStack.Insert(0, entry);
        }
        else
        {
            modeStack.Add(entry);
        }

        NotifyModeChanged();
        return token;
    }

    public void PopMode(int token)
    {
        if (token <= 0)
        {
            return;
        }

        for (int i = modeStack.Count - 1; i >= 0; i--)
        {
            if (modeStack[i].Token != token)
            {
                continue;
            }

            modeStack.RemoveAt(i);
            NotifyModeChanged();
            return;
        }
    }

    public int EnterTerminalMode(LocalInputMode mode)
    {
        if (mode != LocalInputMode.Reward && mode != LocalInputMode.GameOver)
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        modeStack.Clear();
        int token = nextToken++;
        modeStack.Add(new ModeEntry(token, mode));
        NotifyModeChanged();
        return token;
    }

    public void ResetModes()
    {
        if (modeStack.Count == 0)
        {
            return;
        }

        modeStack.Clear();
        NotifyModeChanged();
    }

    private void NotifyModeChanged()
    {
        isCursorDirty = true;
        ModeChanged?.Invoke(CurrentMode);
    }

    // 마우스로 누를 메뉴·창이 떠 있는 모드입니다. 관전은 마우스로 시점을 돌리고 클릭할 UI가 없어 게임플레이와 같이 봅니다.
    private bool ShowsCursor =>
        CurrentMode != LocalInputMode.Gameplay &&
        CurrentMode != LocalInputMode.Spectator;

    private bool ShouldLockCursor => isPlayerBound && !ShowsCursor;

    // 커서 모양은 Player Settings의 Default Cursor가 정하고, 여기서는 보임과 잠금만 바꿉니다.
    private void ApplyCursor()
    {
        if (ShowsCursor)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            return;
        }

        // 시점 조작 모드입니다. 로컬 플레이어가 연결돼 있으면 잠그고, 씬 전환 중처럼 연결 전후에는 잠그지 않고 숨기기만 합니다.
        Cursor.lockState = isPlayerBound ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = false;
    }
}

using UnityEngine;

/// <summary>
/// 로컬 플레이어의 생존 상태와 입력 모드에 따라 일반 플레이 UI 표시를 관리합니다.
/// 사망하면 일반 플레이 UI를 끄고, 화면 전체를 쓰는 입력 모드(로비 컴퓨터)에서는 끄지 않고 보이지 않게만 합니다.
/// 죽은 뒤 아군을 관전하는 동안에는 대상의 HUD와 의뢰를 보여 주도록 다시 켭니다. 조준점·상호작용 안내·가방 창은
/// 각자 게임플레이 입력 모드에서만 보이므로 관전 입력 모드에서는 스스로 숨습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerUIVisibilityController : MonoBehaviour
{
    [Tooltip("플레이어가 생존 중일 때 표시할 일반 플레이 UI입니다.")]
    [SerializeField] private GameObject playerUI;

    private IPlayerStatusReadModel statusReadModel;
    private IInputModeService inputModes;
    // [로비 컴퓨터] 모드에 따라 숨길 때 쓰는 CanvasGroup입니다. playerUI에 없으면 처음 숨길 때 붙입니다.
    private CanvasGroup modeHideGroup;
    private bool isLocalPlayerDead;
    // [관전 HUD] 죽은 뒤 아군을 관전하는 중인지입니다. SpectatorHUDController만 바꿉니다.
    private bool isSpectatingTeammate;

    public bool HasRequiredReferences => playerUI != null;

    private void OnDestroy()
    {
        Unbind();
    }

    public void Bind(LocalPlayerContext context)
    {
        Unbind();
        statusReadModel = context.StatusReadModel;
        inputModes = context.InputModes;

        // 입력 모드 구독은 생존 상태 구독과 별개로, 모드 서비스가 있을 때만 등록합니다.
        if (inputModes != null)
        {
            inputModes.ModeChanged += HandleModeChanged;
            HandleModeChanged(inputModes.CurrentMode);
        }

        if (statusReadModel == null)
        {
            return;
        }

        statusReadModel.StatusSnapshotChanged += HandleStatusChanged;
        HandleStatusChanged(statusReadModel.StatusSnapshot);
    }

    public void Unbind()
    {
        if (statusReadModel != null)
        {
            statusReadModel.StatusSnapshotChanged -= HandleStatusChanged;
        }

        if (inputModes != null)
        {
            inputModes.ModeChanged -= HandleModeChanged;
        }

        statusReadModel = null;
        inputModes = null;
        isLocalPlayerDead = false;
        isSpectatingTeammate = false;
        SetHiddenForMode(false);
        SetPlayerUIVisible(true);
    }

    /// <summary>
    /// [관전 HUD] 죽은 뒤 아군을 관전하는 동안 일반 플레이 UI를 다시 켭니다.
    /// </summary>
    public void SetSpectatingTeammate(bool spectating)
    {
        isSpectatingTeammate = spectating;
        RefreshPlayerUIVisible();
    }

    private void HandleStatusChanged(PlayerStatusSnapshot snapshot)
    {
        isLocalPlayerDead = snapshot.IsDead;
        RefreshPlayerUIVisible();
    }

    private void RefreshPlayerUIVisible()
    {
        SetPlayerUIVisible(!isLocalPlayerDead || isSpectatingTeammate);
    }

    private void HandleModeChanged(LocalInputMode mode)
    {
        SetHiddenForMode(HidesPlayerUI(mode));
    }

    // [로비 컴퓨터] 모니터로 줌인한 동안에는 HUD·조준점·상호작용 안내가 화면을 가리지 않게 숨깁니다.
    private static bool HidesPlayerUI(LocalInputMode mode)
    {
        return mode == LocalInputMode.Computer;
    }

    private void SetPlayerUIVisible(bool visible)
    {
        if (playerUI != null && playerUI.activeSelf != visible)
        {
            playerUI.SetActive(visible);
        }
    }

    // 오브젝트를 끄면 가방 UI·피드백 재생기의 OnDisable까지 실행되므로, 모드로 숨길 때는 투명도와 클릭만 막습니다.
    private void SetHiddenForMode(bool hidden)
    {
        if (playerUI == null)
        {
            return;
        }

        if (modeHideGroup == null)
        {
            if (!hidden)
            {
                return;
            }

            if (!playerUI.TryGetComponent(out modeHideGroup))
            {
                modeHideGroup = playerUI.AddComponent<CanvasGroup>();
            }
        }

        modeHideGroup.alpha = hidden ? 0f : 1f;
        modeHideGroup.blocksRaycasts = !hidden;
    }
}

using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.UI;

public interface ILobbyMapCommands
{
    void Open();
}

/// <summary>
/// 로비 지도 선택 화면과 입력 모드를 관리합니다.
/// </summary>
[MovedFrom(true, sourceClassName: "LobbyMapView")]
[DisallowMultipleComponent]
public sealed class LobbyMapUI : MonoBehaviour, ILobbyMapCommands
{
    [Tooltip("플레이어가 목적지를 선택할 때 표시할 지도 패널입니다.")]
    [SerializeField] private GameObject chooseMapPanel;

    [Tooltip("현재 구현된 저택 목적지를 선택할 버튼입니다.")]
    [SerializeField] private Button firstMapButton;

    [Tooltip("목적지를 선택하지 않고 지도 패널을 닫을 버튼입니다.")]
    [SerializeField] private Button closeMapButton;

    private ILobbySessionCommands commands;
    private IInputModeService inputModes;
    private bool hasLocalPlayer;
    private int modeToken;

    public bool HasRequiredReferences =>
        chooseMapPanel != null &&
        firstMapButton != null &&
        closeMapButton != null;

    private void Awake()
    {
        SetVisible(false);
    }

    private void OnEnable()
    {
        RegisterButtonListeners();
    }

    private void OnDisable()
    {
        UnregisterButtonListeners();
        ReleaseInputMode();
    }

    private void OnDestroy()
    {
        Unbind();
    }

    public void BindCommands(ILobbySessionCommands activeCommands)
    {
        commands = activeCommands;
        if (commands == null)
        {
            Close();
        }
    }

    public void BindLocalPlayer(LocalPlayerContext context)
    {
        UnbindLocalPlayer();
        inputModes = context.InputModes;
        hasLocalPlayer = true;
    }

    public void UnbindLocalPlayer()
    {
        Close();
        inputModes = null;
        hasLocalPlayer = false;
    }

    public void Unbind()
    {
        UnbindLocalPlayer();
        commands = null;
    }

    public void Open()
    {
        if (commands == null ||
            !hasLocalPlayer ||
            inputModes == null)
        {
            Debug.LogWarning(
                "[Lobby] 지도 화면을 열기 위한 세션 또는 로컬 플레이어가 준비되지 않았습니다.",
                this);
            return;
        }

        if (modeToken == 0)
        {
            modeToken = inputModes.PushMode(LocalInputMode.LobbyMap);
        }

        SetVisible(true);
    }

    private void Close()
    {
        SetVisible(false);
        ReleaseInputMode();
    }

    private void SelectMansion()
    {
        commands?.RequestSelectMap(LobbyMapId.Mansion);
        Close();
    }

    private void ReleaseInputMode()
    {
        if (modeToken == 0)
        {
            return;
        }

        inputModes?.PopMode(modeToken);
        modeToken = 0;
    }

    private void RegisterButtonListeners()
    {
        if (firstMapButton != null)
        {
            firstMapButton.onClick.RemoveListener(SelectMansion);
            firstMapButton.onClick.AddListener(SelectMansion);
        }

        if (closeMapButton != null)
        {
            closeMapButton.onClick.RemoveListener(Close);
            closeMapButton.onClick.AddListener(Close);
        }
    }

    private void UnregisterButtonListeners()
    {
        if (firstMapButton != null)
        {
            firstMapButton.onClick.RemoveListener(SelectMansion);
        }

        if (closeMapButton != null)
        {
            closeMapButton.onClick.RemoveListener(Close);
        }
    }

    private void SetVisible(bool visible)
    {
        if (chooseMapPanel != null)
        {
            chooseMapPanel.SetActive(visible);
        }
    }
}

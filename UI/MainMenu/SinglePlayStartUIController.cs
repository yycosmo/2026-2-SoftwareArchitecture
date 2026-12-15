using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 메인 메뉴의 싱글 플레이 시작 버튼과 로비 진입 흐름을 제어합니다.
/// </summary>
public sealed class SinglePlayStartUIController : MonoBehaviour
{
    [Tooltip("싱글 플레이 세션을 시작하고 로비 씬으로 이동하는 버튼입니다.")]
    [SerializeField] private Button singlePlayButton;
    [Tooltip("세션 시작 때 확정 소리와 확대·암전을 내고, 실패하면 되돌리는 연출입니다.")]
    [SerializeField] private MainMenuStartTransition startTransition;
    private ILobbyEntryService lobbyEntryService;

    public void Bind(ILobbyEntryService activeLobbyEntryService)
    {
        lobbyEntryService = activeLobbyEntryService;
    }

    public void Unbind()
    {
        lobbyEntryService = null;
    }

    private void OnEnable()
    {
        if (singlePlayButton != null)
        {
            singlePlayButton.onClick.AddListener(StartSinglePlay);
        }
    }

    private void OnDisable()
    {
        if (singlePlayButton != null)
        {
            singlePlayButton.onClick.RemoveListener(StartSinglePlay);
        }
    }

    /// <summary>
    /// 싱글 플레이 Runner를 준비하고 기존 네트워크 씬 흐름으로 로비에 진입합니다.
    /// </summary>
    public async void StartSinglePlay()
    {
        if (!CanStartSession())
        {
            return;
        }

        if (singlePlayButton != null)
        {
            singlePlayButton.interactable = false;
        }

        startTransition.Play();
        SessionStartResult result =
            await lobbyEntryService.StartSingleAsync();

        if (this == null)
        {
            return;
        }

        if (!result.IsSuccess)
        {
            Debug.LogError($"{nameof(SinglePlayStartUIController)}: {result.ErrorMessage}", this);
            startTransition.Cancel();

            if (singlePlayButton != null)
            {
                singlePlayButton.interactable = true;
            }

            return;
        }
    }

    private bool CanStartSession()
    {
        if (lobbyEntryService == null)
        {
            Debug.LogError(
                $"{nameof(SinglePlayStartUIController)}: 로비 진입 서비스가 없습니다.",
                this);
            return false;
        }

        return true;
    }
}

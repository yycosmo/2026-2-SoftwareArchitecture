using UnityEngine;

/// <summary>
/// Bootstrap 전역 서비스를 MainMenu UI에 한 번 전달합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class MainMenuBootstrap : MonoBehaviour, ISceneInstaller
{
    [Tooltip("싱글 플레이 시작 UI입니다.")]
    [SerializeField] private SinglePlayStartUIController singlePlayController;
    [Tooltip("방 생성 UI입니다.")]
    [SerializeField] private RoomCreateUIController roomCreateController;
    [Tooltip("공개 방 목록 UI입니다.")]
    [SerializeField] private PublicRoomListUIController publicRoomListController;
    [Tooltip("세션이 예기치 않게 끝난 이유를 안내하는 UI입니다.")]
    [SerializeField] private SessionEndNoticeUI sessionEndNotice;
    [Tooltip("세션 시작 때 확대·암전 연출을 내는 컴포넌트입니다.")]
    [SerializeField] private MainMenuStartTransition startTransition;

    private bool installed;

    public void Install(PersistentServices services)
    {
        if (services.Session == null ||
            services.SceneFlow == null ||
            services.LobbyEntry == null ||
            singlePlayController == null ||
            roomCreateController == null ||
            publicRoomListController == null ||
            sessionEndNotice == null ||
            startTransition == null)
        {
            Debug.LogError(
                $"{nameof(MainMenuBootstrap)}: 전역 서비스 또는 MainMenu UI 연결이 준비되지 않았습니다.",
                this);
            return;
        }

        installed = true;
        singlePlayController.Bind(services.LobbyEntry);
        roomCreateController.Bind(services.LobbyEntry);
        publicRoomListController.Bind(
            services.Session,
            services.LobbyEntry);
        sessionEndNotice.Bind(services.Session, services.Reconnect);
        startTransition.Bind(services.SceneFlow);
    }

    private void Start()
    {
        if (!installed)
        {
            Debug.LogError(
                $"{nameof(MainMenuBootstrap)}: Bootstrap을 거치지 않은 직접 실행은 지원하지 않습니다.",
                this);
            enabled = false;
        }
    }

    private void OnDestroy()
    {
        if (singlePlayController != null)
        {
            singlePlayController.Unbind();
        }

        if (roomCreateController != null)
        {
            roomCreateController.Unbind();
        }

        if (publicRoomListController != null)
        {
            publicRoomListController.Unbind();
        }
    }
}

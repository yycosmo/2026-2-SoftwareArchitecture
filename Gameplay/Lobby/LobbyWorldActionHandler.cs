using Fusion;
using UnityEngine;

/// <summary>
/// 로비 월드 버튼 요청을 세션 Command와 지도 패널에 전달합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class LobbyWorldActionHandler : MonoBehaviour, ILobbyWorldActions
{
    private LobbySessionGateway authorityGateway;
    private ILobbyMapCommands mapCommands;
    private LobbyWorldButton[] worldButtons;

    public NetworkObject AuthorityObject =>
        authorityGateway != null ? authorityGateway.Object : null;

    public void ConfigureButtons(LobbyWorldButton[] buttons)
    {
        worldButtons = buttons;
        authorityGateway?.ConfigureWorldButtons(worldButtons);
    }

    public void Bind(
        ILobbySessionCommands activeCommands,
        ILobbyMapCommands activeMapCommands)
    {
        authorityGateway = activeCommands as LobbySessionGateway;
        mapCommands = activeMapCommands;
        authorityGateway?.ConfigureWorldButtons(worldButtons);
    }

    public void UnbindCommands()
    {
        authorityGateway?.ConfigureWorldButtons(null);
        authorityGateway = null;
    }

    public void Unbind()
    {
        authorityGateway?.ConfigureWorldButtons(null);
        authorityGateway = null;
        mapCommands = null;
        worldButtons = null;
    }

    public void RequestOpenMapPanel()
    {
        mapCommands?.Open();
    }
}

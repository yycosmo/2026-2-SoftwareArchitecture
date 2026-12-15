using Fusion;

/// <summary>
/// State Authority에서 로비 목적지 선택 규칙을 적용합니다.
/// </summary>
public sealed class LobbyMapSelectionService
{
    private readonly NetworkRunner runner;
    private readonly LobbySessionState state;

    public LobbyMapSelectionService(
        NetworkRunner runner,
        LobbySessionState state)
    {
        this.runner = runner;
        this.state = state;
    }

    public LobbyCommandResultCode TrySelect(
        PlayerRef requester,
        LobbyMapId mapId)
    {
        if (runner == null ||
            !runner.IsRunning ||
            state == null ||
            !state.HasStateAuthority ||
            !state.IsInitialized)
        {
            return LobbyCommandResultCode.NotStateAuthority;
        }

        if (!requester.IsRealPlayer ||
            runner.GetPlayerObject(requester) == null)
        {
            return LobbyCommandResultCode.InvalidPlayer;
        }

        if (mapId != LobbyMapId.Mansion)
        {
            return LobbyCommandResultCode.InvalidMap;
        }

        return state.TrySetSelectedMap(mapId)
            ? LobbyCommandResultCode.Success
            : LobbyCommandResultCode.NotStateAuthority;
    }
}

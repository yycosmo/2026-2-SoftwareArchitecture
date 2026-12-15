using Fusion;

/// <summary>
/// 세션 Runner를 시작할 때 필요한 접속 설정을 묶습니다.
/// </summary>
internal sealed class SessionRuntimeConfig
{
    public SessionRuntimeConfig(
        GameMode gameMode,
        string roomName,
        bool isPublicSession,
        byte[] passwordHash)
    {
        GameMode = gameMode;
        RoomName = roomName ?? string.Empty;
        IsPublicSession = isPublicSession;
        PasswordHash = passwordHash;
    }

    public GameMode GameMode { get; }

    /// <summary>
    /// 비공개 방 코드 또는 공개 방 이름입니다. 싱글 플레이는 빈 문자열입니다.
    /// </summary>
    public string RoomName { get; }

    /// <summary>
    /// 방 목록에 노출되는 공개 방인지 여부입니다.
    /// </summary>
    public bool IsPublicSession { get; }

    /// <summary>
    /// 공개 방 비밀번호 해시입니다. Host는 접속 검증에, Client는 접속 토큰에 사용하며 null이면 비밀번호가 없습니다.
    /// </summary>
    public byte[] PasswordHash { get; }

    public bool IsSinglePlayer => GameMode == GameMode.Single;
}

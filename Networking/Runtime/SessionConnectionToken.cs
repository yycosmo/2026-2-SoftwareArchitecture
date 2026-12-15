using System;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Fusion 접속 토큰을 만들고 읽습니다.
/// 토큰에는 [형식 버전 1바이트][플레이어 키 16바이트][공개 방 비밀번호 해시 32바이트(있을 때만)]가 들어갑니다.
/// 비밀번호 원문은 어디에도 저장하지 않고 해시만 전달하며, 플레이어 키는 재접속한 플레이어를 알아보는 데 씁니다.
/// </summary>
internal static class SessionConnectionToken
{
    private const byte FormatVersion = 1;
    private const int PasswordHashLength = 32;
    private const int HeaderLength = 1 + PlayerKey.ByteLength;

    /// <summary>
    /// 입력 비밀번호를 고정 길이 해시로 변환하며, 빈 비밀번호는 검증 없음(null)으로 표현합니다.
    /// </summary>
    public static byte[] CreatePasswordHash(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return null;
        }

        using SHA256 sha256 = SHA256.Create();
        return sha256.ComputeHash(Encoding.UTF8.GetBytes(password));
    }

    /// <summary>
    /// 플레이어 키와 비밀번호 해시(없으면 null)를 접속 토큰 하나로 묶습니다.
    /// </summary>
    public static byte[] Create(byte[] passwordHash, PlayerKey playerKey)
    {
        bool hasPassword = passwordHash != null && passwordHash.Length == PasswordHashLength;
        byte[] token = new byte[HeaderLength + (hasPassword ? PasswordHashLength : 0)];
        token[0] = FormatVersion;
        playerKey.WriteTo(token, 1);
        if (hasPassword)
        {
            Buffer.BlockCopy(passwordHash, 0, token, HeaderLength, PasswordHashLength);
        }

        return token;
    }

    /// <summary>
    /// 접속 토큰에서 플레이어 키와 비밀번호 해시를 꺼냅니다. 형식이 맞지 않으면(이전 버전 클라이언트 등) false를 반환합니다.
    /// 비밀번호 없이 접속했다면 passwordHash는 null입니다.
    /// </summary>
    public static bool TryParse(byte[] token, out PlayerKey playerKey, out byte[] passwordHash)
    {
        playerKey = default;
        passwordHash = null;
        if (token == null ||
            token.Length < HeaderLength ||
            token[0] != FormatVersion ||
            (token.Length != HeaderLength && token.Length != HeaderLength + PasswordHashLength) ||
            !PlayerKey.TryRead(token, 1, out playerKey) ||
            !playerKey.IsValid)
        {
            playerKey = default;
            return false;
        }

        if (token.Length == HeaderLength + PasswordHashLength)
        {
            passwordHash = new byte[PasswordHashLength];
            Buffer.BlockCopy(token, HeaderLength, passwordHash, 0, PasswordHashLength);
        }

        return true;
    }
}

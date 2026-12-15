using System;
using System.Globalization;
using Fusion;

/// <summary>
/// [재접속] PlayerRef가 바뀌어도 같은 사람을 알아보기 위한 128비트 플레이어 키입니다.
/// 기기마다 한 번 만들어 저장한 GUID(PlayerIdentity)를 접속 토큰으로 보내고, 호스트는 아바타에 복제해 둡니다.
/// 재접속하면 새 PlayerRef를 받지만 같은 키를 들고 오므로, 호스트가 이 키로 기존 아바타와 소지품을 다시 연결합니다.
/// </summary>
[Serializable]
public struct PlayerKey : INetworkStruct, IEquatable<PlayerKey>
{
    /// <summary>
    /// 접속 토큰에 실리는 키의 바이트 길이입니다.
    /// </summary>
    public const int ByteLength = 16;

    // PlayerRef로 만든 대체 키를 진짜 키와 구분하는 표식입니다. GUID의 상위 8바이트가 이 값일 확률은 무시할 수 있습니다.
    private const ulong PlayerRefFallbackMarker = 0xFFFF_FFFF_FFFF_FFFEUL;

    public ulong High;
    public ulong Low;

    /// <summary>
    /// 값이 채워진 키인지 여부입니다. 기본값(0, 0)은 키가 없다는 뜻입니다.
    /// </summary>
    public bool IsValid => High != 0 || Low != 0;

    /// <summary>
    /// 접속 토큰이 없어 PlayerRef로 대신 만든 키인지 여부입니다. 이런 키는 재접속에서 같은 사람을 알아보는 데 쓸 수 없습니다.
    /// </summary>
    public bool IsPlayerRefFallback => High == PlayerRefFallbackMarker;

    /// <summary>
    /// 새 GUID로 키를 만듭니다.
    /// </summary>
    public static PlayerKey FromGuid(Guid guid)
    {
        return FromBytes(guid.ToByteArray(), 0);
    }

    /// <summary>
    /// 접속 토큰을 읽지 못한 플레이어를 위해 PlayerRef로 대체 키를 만듭니다.
    /// 같은 연결이 유지되는 동안(예: 씬 전환)에는 PlayerRef가 같으므로 스냅샷 키로 쓸 수 있습니다.
    /// </summary>
    public static PlayerKey FromPlayerRef(PlayerRef player)
    {
        return new PlayerKey
        {
            High = PlayerRefFallbackMarker,
            Low = unchecked((ulong)(uint)player.RawEncoded)
        };
    }

    /// <summary>
    /// 바이트 배열의 offset 위치에서 16바이트를 읽어 키를 만듭니다. 길이가 모자라면 false를 반환합니다.
    /// </summary>
    public static bool TryRead(byte[] bytes, int offset, out PlayerKey key)
    {
        key = default;
        if (bytes == null || offset < 0 || bytes.Length - offset < ByteLength)
        {
            return false;
        }

        key = FromBytes(bytes, offset);
        return true;
    }

    /// <summary>
    /// 키를 buffer의 offset 위치에 16바이트로 씁니다.
    /// </summary>
    public void WriteTo(byte[] buffer, int offset)
    {
        Buffer.BlockCopy(BitConverter.GetBytes(High), 0, buffer, offset, 8);
        Buffer.BlockCopy(BitConverter.GetBytes(Low), 0, buffer, offset + 8, 8);
    }

    /// <summary>
    /// PlayerPrefs에 저장한 32자리 16진수 문자열을 키로 되돌립니다.
    /// </summary>
    public static bool TryParse(string text, out PlayerKey key)
    {
        key = default;
        if (string.IsNullOrEmpty(text) || text.Length != 32)
        {
            return false;
        }

        if (!ulong.TryParse(
                text.Substring(0, 16),
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out ulong high) ||
            !ulong.TryParse(
                text.Substring(16, 16),
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out ulong low))
        {
            return false;
        }

        key = new PlayerKey { High = high, Low = low };
        return true;
    }

    public override string ToString()
    {
        return High.ToString("x16", CultureInfo.InvariantCulture) +
               Low.ToString("x16", CultureInfo.InvariantCulture);
    }

    public bool Equals(PlayerKey other) => High == other.High && Low == other.Low;

    public override bool Equals(object obj) => obj is PlayerKey other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(High, Low);

    public static bool operator ==(PlayerKey left, PlayerKey right) => left.Equals(right);

    public static bool operator !=(PlayerKey left, PlayerKey right) => !left.Equals(right);

    private static PlayerKey FromBytes(byte[] bytes, int offset)
    {
        return new PlayerKey
        {
            High = BitConverter.ToUInt64(bytes, offset),
            Low = BitConverter.ToUInt64(bytes, offset + 8)
        };
    }
}

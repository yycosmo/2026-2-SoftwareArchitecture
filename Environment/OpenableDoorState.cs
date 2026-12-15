/// <summary>
/// 일반 문의 네트워크 동기화 상태입니다. Broken은 문짝이 경첩에서 떨어져 쓰러진 뒤 돌아오지 않는 상태입니다.
/// </summary>
public enum OpenableDoorState : byte
{
    Closed,
    Opening,
    Open,
    Closing,
    Broken
}

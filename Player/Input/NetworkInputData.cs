using Fusion;
using UnityEngine;

/// <summary>
/// 네트워크 입력으로 보내는 버튼입니다. 입력에는 눌림 상태만 담고, 받는 쪽이 이전 틱의 버튼과 비교해 누름과 뗌을 판정합니다.
/// </summary>
public enum PlayerInputButton
{
    Sprint,
    Crouch,
    Jump,
    UseItem,
    DropItem,
    Dance,
    Slot1,
    Slot2,
    Slot3,
    Slot4,
    // [차량 경적] 탑승 중 아이템 사용 키(좌클릭)를 누르는 동안 켜집니다. 운전석이면 VehicleHorn이 경적을 울립니다.
    VehicleHorn
}

public struct NetworkInputData : INetworkInput
{
    // 시선 기준 로컬 이동 입력입니다. x는 좌우, y는 전후입니다.
    public Vector2 moveInput;
    // 클라이언트가 누적한 수평 시선 각도(도)입니다. 서버 보정이 적용되기 전의 원시값입니다.
    public float lookYaw;
    // 상하 시선 각도(도)입니다. 아래를 볼수록 값이 커집니다.
    public float lookPitch;
    // 시선 값이 유효한지 나타냅니다. false면 시선 값을 무시합니다.
    public NetworkBool hasLook;
    // PlayerInputButton별 눌림 상태입니다. 누름·뗌은 받는 쪽이 [Networked] 이전 버튼과 비교해 판정하므로,
    // 입력이 늦거나 빠진 틱이 있어도 누름이 사라지거나 두 번 잡히지 않습니다.
    public NetworkButtons buttons;
    // 이번 입력 동안 누적된 마우스 휠 칸 수입니다. 양수는 휠 올림(핫바 번호 증가), 음수는 휠 내림(번호 감소)입니다.
    // 번호 키 누름이 같은 입력에 있으면 번호 키를 우선하고 이 값은 무시합니다.
    public sbyte hotbarScrollSteps;
}

/// <summary>
/// 몬스터가 문을 어떻게 다루는지 정의합니다. MonsterMovementConfig에서 설정합니다.
/// </summary>
public enum MonsterDoorPolicy
{
    /// <summary>문을 인식하지 않습니다. 활동 영역에 문이 없는 몬스터(정원 전용)용입니다.</summary>
    None,

    /// <summary>열린 문만 통과합니다. 닫힌 문 앞에서는 멈추고 경로를 다시 찾습니다.</summary>
    PassOpenDoors,

    /// <summary>닫힌 문 앞에서 멈춰 열기를 요청한 뒤 통과합니다.</summary>
    OpenDoors
}

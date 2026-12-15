/// <summary>
/// 몬스터 AI가 자신에게 연결된 MonsterDefinition을 노출할 때 구현합니다.
/// MonsterAttack/MonsterVision 등 공용 컴포넌트가 어떤 AI 타입이 붙어 있는지
/// 몰라도 GetComponent로 이 인터페이스만 찾아 수치 설정을 읽도록 합니다.
/// </summary>
public interface IMonsterDefinitionSource
{
    MonsterDefinition Definition { get; }

    /// <summary>
    /// 밤 진행도(0~1)입니다. 공용 컴포넌트가 설정의 낮 값과 밤 끝 값을 이 비율로 섞습니다.
    /// </summary>
    float NightProgress { get; }
}

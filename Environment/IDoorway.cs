using UnityEngine;

/// <summary>
/// 몬스터 이동이 문의 통과 가능 여부를 확인하고 열기를 요청할 때 쓰는 계약입니다.
/// 문은 이 인터페이스를 통해서만 몬스터 쪽에 노출되며 몬스터 타입을 알지 않습니다.
/// </summary>
public interface IDoorway
{
    /// <summary>문턱 바닥 중심(문 루트 위치)입니다.</summary>
    Vector3 Center { get; }

    /// <summary>문 평면의 법선(ExitFront 방향)입니다.</summary>
    Vector3 Normal { get; }

    /// <summary>문 폭의 절반입니다.</summary>
    float HalfWidth { get; }

    /// <summary>통과할 수 없을 때 에이전트가 문 평면에서 떨어져 대기할 거리입니다.</summary>
    float HoldDistance { get; }

    /// <summary>문짝이 충분히 열려 지나갈 수 있는지 여부입니다.</summary>
    bool IsPassable { get; }

    /// <summary>열기 요청을 받아들일 수 있는지 여부입니다(잠금 등 대비).</summary>
    bool CanRequestOpen { get; }

    /// <summary>
    /// 상태 권한 측에서 문 열기를 요청합니다. 요청자 위치 반대편으로 열립니다.
    /// 이미 열렸거나 열리는 중이면 true를 반환합니다.
    /// </summary>
    bool TryRequestOpen(Vector3 requesterPosition);
}

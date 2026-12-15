using UnityEngine;

/// <summary>
/// 기사의 칼을 손 소켓과 바닥에 짚는 소켓 사이에서 옮겨 붙입니다.
/// 두 소켓은 칼의 같은 로컬 자세를 기준으로 배치되어 있어 부모만 바꿉니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class KnightSwordSocketView : MonoBehaviour
{
    [Header("연결")]
    [Tooltip("옮겨 붙일 칼입니다.")]
    [SerializeField] private Transform sword;
    [Tooltip("전투 중 칼을 쥐는 오른손 소켓입니다.")]
    [SerializeField] private Transform handSocket;
    [Tooltip("Dormant 대기 중 칼을 바닥에 짚어 세워 두는 소켓입니다.")]
    [SerializeField] private Transform plantedSocket;

    public void SetPlanted(bool planted)
    {
        Transform socket = planted ? plantedSocket : handSocket;
        if (sword.parent != socket)
        {
            sword.SetParent(socket, false);
        }
    }
}

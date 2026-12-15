using UnityEngine;

/// <summary>
/// 가구의 서랍·수납 칸 안이나 가구 위에서 아이템이 놓일 수 있는 자리입니다.
/// 이 오브젝트의 위치가 자리 바닥의 가운데이고, 방을 생성할 때 이 공간에 들어가는 아이템만 놓입니다.
/// 가구 프리팹에 넣어 두면 그 가구를 쓰는 방이 자리를 그대로 가져갑니다.
/// </summary>
public sealed class ItemSpawnSpot : MonoBehaviour
{
    [Tooltip("아이템이 들어갈 수 있는 공간의 크기(m)입니다. 로컬 X가 가로, Y가 높이, Z가 깊이입니다.")]
    [SerializeField] private Vector3 size = new(0.3f, 0.2f, 0.3f);
    [Tooltip("가구 위처럼 열린 자리입니다. 같은 방의 서랍·수납 칸에 들어갈 자리가 없는 아이템만 놓입니다.")]
    [SerializeField] private bool isOpen;

    public Vector3 Size => size;
    public bool IsOpen => isOpen;

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = Matrix4x4.TRS(transform.position, transform.rotation, Vector3.one);
        Gizmos.color = isOpen ? Color.cyan : Color.yellow;
        Gizmos.DrawWireCube(Vector3.up * (size.y * 0.5f), size);
    }
}

using UnityEngine;

/// <summary>
/// 생김새만 다른 같은 소품을 자식으로 모아 두고, 매 판 그중 하나만 켜는 묶음입니다.
/// 방이 복제받은 씨앗으로 고르므로 모든 플레이어가 같은 것을 봅니다.
/// 자식은 네트워크 오브젝트가 아닌 소품이어야 합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class RandomPropVariant : MonoBehaviour
{
    /// <summary>
    /// 씨앗과 묶음 번호로 자식 하나를 골라 켭니다. 같은 값을 넣으면 어느 컴퓨터에서나 같은 결과가 나옵니다.
    /// </summary>
    public void Apply(int seed, int groupIndex)
    {
        int count = transform.childCount;
        if (count == 0)
        {
            return;
        }

        int picked = (int)((uint)Hash(seed, groupIndex) % (uint)count);
        for (int i = 0; i < count; i++)
        {
            transform.GetChild(i).gameObject.SetActive(i == picked);
        }
    }

    private static int Hash(int seed, int groupIndex)
    {
        unchecked
        {
            int hash = seed * 486187739 + groupIndex * 16777619;
            hash ^= hash >> 13;
            hash *= 1274126177;
            return hash ^ (hash >> 16);
        }
    }
}

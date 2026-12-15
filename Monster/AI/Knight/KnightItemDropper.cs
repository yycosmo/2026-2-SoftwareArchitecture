using Fusion;
using UnityEngine;

/// <summary>
/// 기사 몬스터 사망 시 검을 생성하고 주변에 배치합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class KnightItemDropper : MonoBehaviour, IMonsterDeathAction
{
    [Header("검 드롭")]
    [SerializeField] private NetworkObject swordPrefab;
    [SerializeField] private Transform itemDropPos;
    [SerializeField] private Transform itemDropRotator;

    [Tooltip("검을 놓을 자리를 찾기 시작하는 몸 중심에서의 거리(m)입니다.")]
    [SerializeField, Min(0f)] private float dropStartDistance = 0.5f;

    [Tooltip("한 거리에서 둘러볼 방향 수입니다. 360도를 이 수로 나눠 돌아가며 자리를 찾습니다.")]
    [SerializeField, Min(1)] private int dropDirectionCount = 8;

    [Tooltip("한 바퀴 다 막혀 있을 때 거리를 늘리는 간격(m)입니다.")]
    [SerializeField, Min(0.1f)] private float dropDistanceStep = 1f;

    [Tooltip("거리를 늘려 다시 둘러보는 최대 횟수입니다.")]
    [SerializeField, Min(1)] private int dropRingCount = 3;

    public void ExecuteDeathAction(NetworkRunner runner)
    {
        NetworkObject swordItem = runner.Spawn(
            swordPrefab,
            transform.position,
            transform.rotation);
        InventoryItem swordScript = swordItem.GetComponent<InventoryItem>();
        itemDropPos.transform.parent = itemDropRotator.transform;
        itemDropPos.transform.localPosition = new Vector3(0f, 0f, dropStartDistance);
        int count = -1;
        int rotationCount = 0;
        float angleStep = 360f / dropDirectionCount;

        do
        {
            count++;
            itemDropRotator.transform.localRotation =
                Quaternion.Euler(0f, angleStep * count, 0f);
            if (count == dropDirectionCount)
            {
                count = 0;
                rotationCount++;
                itemDropPos.transform.localPosition = new Vector3(
                    0f,
                    0f,
                    itemDropPos.transform.localPosition.z + dropDistanceStep);
            }
        } while (!swordScript.TryPlaceInWorld(
                     ItemLocation.World,
                     null,
                     itemDropPos.transform.position,
                     itemDropPos.transform.rotation) &&
                 rotationCount < dropRingCount);
    }
}

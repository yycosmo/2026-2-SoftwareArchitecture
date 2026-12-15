using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 자동차 짐칸 구역 안에 놓인 월드 아이템을 찾습니다.
/// 출발할 때 이 구역의 아이템만 다음 씬 차량 짐칸으로 이어집니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class VehicleTrunk : MonoBehaviour
{
    private const int OverlapBufferSize = 64;

    [Tooltip("짐칸 구역의 중심입니다. 이 오브젝트 로컬 좌표입니다.")]
    [SerializeField] private Vector3 center;

    [Tooltip("짐칸 구역의 크기입니다. 이 오브젝트 로컬 기준이며 단위는 미터(m)입니다.")]
    [SerializeField] private Vector3 size = Vector3.one;

    [Tooltip("짐칸 구역에서 찾을 월드 아이템의 물리 레이어입니다.")]
    [SerializeField] private LayerMask itemLayers;

    private readonly Collider[] overlapBuffer = new Collider[OverlapBufferSize];

    /// <summary>
    /// 짐칸 구역에 걸친 월드 아이템을 중복 없이 채웁니다.
    /// </summary>
    public void CollectItems(List<NetworkObject> items)
    {
        items.Clear();
        int count = Physics.OverlapBoxNonAlloc(
            transform.TransformPoint(center),
            Vector3.Scale(size, transform.lossyScale) * 0.5f,
            overlapBuffer,
            transform.rotation,
            itemLayers,
            QueryTriggerInteraction.Ignore);
        for (int index = 0; index < count; index++)
        {
            InventoryItem item =
                overlapBuffer[index].GetComponentInParent<InventoryItem>();
            if (item != null &&
                item.Location == ItemLocation.World &&
                item.ContainerObject == null &&
                !items.Contains(item.Object))
            {
                items.Add(item.Object);
            }
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(center, size);
    }
}

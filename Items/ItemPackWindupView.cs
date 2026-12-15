using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// [로비 포장] 포장대 위 아이템이 판매 상자로 바뀌기 직전, 이 기기에서 아이템이 부풀며 떨리는 연출입니다.
/// 아이템 모델 렌더러를 렌더러만 있는 사본으로 바꿔 움직이므로, 원본의 콜라이더·물리·네트워크 위치는 그대로입니다.
/// 실제로 상자로 바뀌는 것(아이템 회수와 상자 생성)은 State Authority의 LobbyPackingService가 하고, PackingTableFeedback이 런타임에 붙입니다.
/// 아이템이 회수될 때까지 계속 떨리며, 도중에 누가 줍거나 떨림 시간이 지나도 회수되지 않으면(포장 취소) 원래 모습으로 되돌립니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class ItemPackWindupView : MonoBehaviour
{
    // 떨림 시간이 지나도 아이템이 회수되지 않으면 포장이 취소된 것으로 보고 되돌리기까지 기다리는 시간(초)입니다.
    private const float RestoreGraceSeconds = 2f;

    // 떨림이 끝날 때 원래 크기보다 커지는 비율입니다.
    private const float MaxInflate = 0.2f;

    // 떨릴 때 모델이 제자리에서 벗어나는 최대 거리(m)와 기우는 최대 각도(도), 떨림 빠르기입니다.
    private const float ShakeDistance = 0.02f;
    private const float ShakeAngle = 8f;
    private const float ShakeFrequency = 30f;

    private readonly List<Renderer> hiddenRenderers = new();
    private InventoryItem item;
    private Transform pivot;
    private Vector3 pivotRestLocalPosition;
    private float windupSeconds;
    private float elapsed;
    private float noiseSeed;

    /// <summary>
    /// 아이템을 windupSeconds 동안 점점 크게 부풀리며 떨게 합니다. 이미 떨고 있으면 처음부터 다시 시작합니다.
    /// </summary>
    public static void Play(InventoryItem targetItem, float windupSeconds)
    {
        if (targetItem == null)
        {
            return;
        }

        if (!targetItem.TryGetComponent(out ItemPackWindupView view))
        {
            view = targetItem.gameObject.AddComponent<ItemPackWindupView>();
        }

        view.Begin(targetItem, windupSeconds);
    }

    private void Begin(InventoryItem targetItem, float seconds)
    {
        Restore();
        item = targetItem;
        windupSeconds = Mathf.Max(0.01f, seconds);
        elapsed = 0f;
        noiseSeed = Random.value * 100f;

        // 줍기 대상 외곽선은 PickupTargetOutline이 따로 관리하므로 사본으로 바꾸지 않습니다.
        TryGetComponent(out PickupTargetOutline outline);
        var sources = new List<MeshRenderer>();
        Bounds bounds = default;
        foreach (MeshRenderer source in GetComponentsInChildren<MeshRenderer>())
        {
            if (!source.enabled ||
                source.forceRenderingOff ||
                !InventoryItemVisual.IsItemModelRenderer(source) ||
                InventoryItemVisual.IsLowerLodRenderer(source) ||
                (outline != null && outline.IsOutlineVisual(source.transform)) ||
                !source.TryGetComponent(out MeshFilter filter) ||
                filter.sharedMesh == null)
            {
                continue;
            }

            if (sources.Count == 0)
            {
                bounds = source.bounds;
            }
            else
            {
                bounds.Encapsulate(source.bounds);
            }

            sources.Add(source);
        }

        if (sources.Count == 0)
        {
            return;
        }

        // 모델 중심을 기준으로 부풀도록 사본들을 중심점 아래에 모읍니다.
        pivot = new GameObject("PackWindupPivot").transform;
        pivot.SetParent(transform, false);
        pivot.SetPositionAndRotation(bounds.center, transform.rotation);
        pivotRestLocalPosition = pivot.localPosition;
        foreach (MeshRenderer source in sources)
        {
            Transform sourceTransform = source.transform;
            var copy = new GameObject(source.name);
            copy.layer = source.gameObject.layer;
            copy.transform.SetPositionAndRotation(sourceTransform.position, sourceTransform.rotation);
            copy.transform.localScale = sourceTransform.lossyScale;
            copy.transform.SetParent(pivot, true);
            copy.AddComponent<MeshFilter>().sharedMesh = source.GetComponent<MeshFilter>().sharedMesh;
            MeshRenderer copyRenderer = copy.AddComponent<MeshRenderer>();
            copyRenderer.sharedMaterials = source.sharedMaterials;
            copyRenderer.shadowCastingMode = source.shadowCastingMode;

            // 다른 연출이 켜고 끄는 enabled와 겹치지 않도록 렌더링만 따로 끕니다.
            source.forceRenderingOff = true;
            hiddenRenderers.Add(source);
        }
    }

    private void LateUpdate()
    {
        if (pivot == null)
        {
            return;
        }

        // 회수되는 중인 아이템은 곧 파괴되므로 네트워크 상태를 읽지 않습니다.
        if (item == null || item.Object == null || !item.Object.IsValid)
        {
            return;
        }

        // 떨리는 도중 누가 주우면 포장에서 빠지므로 원래 모습으로 되돌립니다.
        if (!item.IsWorldItemReadyAndFree)
        {
            Finish();
            return;
        }

        elapsed += Time.deltaTime;
        if (elapsed >= windupSeconds + RestoreGraceSeconds)
        {
            Finish();
            return;
        }

        // 처음엔 살짝, 상자로 바뀌기 직전에 가장 크게 부풀고 세게 떨립니다.
        float strength = Mathf.Clamp01(elapsed / windupSeconds);
        float time = elapsed * ShakeFrequency;
        Vector3 offset = new(
            Mathf.PerlinNoise(noiseSeed, time) - 0.5f,
            Mathf.PerlinNoise(noiseSeed + 10f, time) - 0.5f,
            Mathf.PerlinNoise(noiseSeed + 20f, time) - 0.5f);
        pivot.localPosition = pivotRestLocalPosition +
                              transform.InverseTransformVector(offset * (2f * ShakeDistance * strength));
        pivot.localRotation = Quaternion.Euler(
            (Mathf.PerlinNoise(noiseSeed + 30f, time) - 0.5f) * 2f * ShakeAngle * strength,
            0f,
            (Mathf.PerlinNoise(noiseSeed + 40f, time) - 0.5f) * 2f * ShakeAngle * strength);
        pivot.localScale = Vector3.one * (1f + MaxInflate * strength * strength);
    }

    private void OnDisable()
    {
        Restore();
    }

    private void Finish()
    {
        Restore();
        Destroy(this);
    }

    private void Restore()
    {
        if (pivot != null)
        {
            Destroy(pivot.gameObject);
            pivot = null;
        }

        foreach (Renderer hidden in hiddenRenderers)
        {
            if (hidden != null)
            {
                hidden.forceRenderingOff = false;
            }
        }

        hiddenRenderers.Clear();
    }
}

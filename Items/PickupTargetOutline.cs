using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 선택된 월드 아이템의 원본 렌더러를 변경하지 않고 로컬 외곽선을 표시합니다.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(InventoryItem))]
public sealed class PickupTargetOutline : MonoBehaviour
{
    private readonly List<OutlineRendererPair> rendererPairs = new();
    private Material outlineMaterial;
    private bool isInitialized;

    /// <summary>
    /// 외곽선 머티리얼을 연결하고 필요한 렌더러 복사본을 한 번 생성합니다.
    /// </summary>
    public void Initialize(Material material)
    {
        if (material == null)
        {
            return;
        }

        if (isInitialized && outlineMaterial == material)
        {
            return;
        }

        ClearOutlineRenderers();
        outlineMaterial = material;

        Renderer[] sourceRenderers = GetComponentsInChildren<Renderer>(true);
        foreach (Renderer sourceRenderer in sourceRenderers)
        {
            if (!InventoryItemVisual.IsItemModelRenderer(sourceRenderer) ||
                InventoryItemVisual.IsLowerLodRenderer(sourceRenderer))
            {
                continue;
            }

            Renderer outlineRenderer = CreateOutlineRenderer(sourceRenderer);
            if (outlineRenderer == null)
            {
                continue;
            }

            rendererPairs.Add(new OutlineRendererPair(
                sourceRenderer,
                outlineRenderer));
        }

        isInitialized = true;
        SetHighlighted(false);
    }

    /// <summary>
    /// 원본 렌더러가 보이는 경우에만 외곽선을 켜거나 끕니다.
    /// </summary>
    public void SetHighlighted(bool highlighted)
    {
        foreach (OutlineRendererPair pair in rendererPairs)
        {
            if (pair.OutlineRenderer != null)
            {
                pair.OutlineRenderer.enabled =
                    highlighted &&
                    pair.SourceRenderer != null &&
                    pair.SourceRenderer.enabled &&
                    pair.SourceRenderer.gameObject.activeInHierarchy;
            }
        }
    }

    /// <summary>
    /// 지정한 Transform이 이 컴포넌트가 생성한 외곽선 시각 요소인지 확인합니다.
    /// </summary>
    internal bool IsOutlineVisual(Transform target)
    {
        if (target == null)
        {
            return false;
        }

        foreach (OutlineRendererPair pair in rendererPairs)
        {
            if (pair.OutlineRenderer != null &&
                pair.OutlineRenderer.transform == target)
            {
                return true;
            }
        }

        return false;
    }

    private void OnDisable()
    {
        SetHighlighted(false);
    }

    private void OnDestroy()
    {
        ClearOutlineRenderers();
    }

    private Renderer CreateOutlineRenderer(Renderer sourceRenderer)
    {
        if (sourceRenderer is MeshRenderer sourceMeshRenderer)
        {
            MeshFilter sourceMeshFilter =
                sourceMeshRenderer.GetComponent<MeshFilter>();
            if (sourceMeshFilter == null || sourceMeshFilter.sharedMesh == null)
            {
                return null;
            }

            GameObject outlineObject = CreateOutlineObject(sourceRenderer);
            MeshFilter outlineMeshFilter = outlineObject.AddComponent<MeshFilter>();
            outlineMeshFilter.sharedMesh = sourceMeshFilter.sharedMesh;

            MeshRenderer outlineMeshRenderer =
                outlineObject.AddComponent<MeshRenderer>();
            ConfigureOutlineRenderer(sourceRenderer, outlineMeshRenderer);
            return outlineMeshRenderer;
        }

        if (sourceRenderer is SkinnedMeshRenderer sourceSkinnedRenderer &&
            sourceSkinnedRenderer.sharedMesh != null)
        {
            GameObject outlineObject = CreateOutlineObject(sourceRenderer);
            SkinnedMeshRenderer outlineSkinnedRenderer =
                outlineObject.AddComponent<SkinnedMeshRenderer>();
            outlineSkinnedRenderer.sharedMesh = sourceSkinnedRenderer.sharedMesh;
            outlineSkinnedRenderer.bones = sourceSkinnedRenderer.bones;
            outlineSkinnedRenderer.rootBone = sourceSkinnedRenderer.rootBone;
            outlineSkinnedRenderer.localBounds = sourceSkinnedRenderer.localBounds;
            outlineSkinnedRenderer.quality = sourceSkinnedRenderer.quality;
            outlineSkinnedRenderer.updateWhenOffscreen =
                sourceSkinnedRenderer.updateWhenOffscreen;
            ConfigureOutlineRenderer(
                sourceSkinnedRenderer,
                outlineSkinnedRenderer);
            return outlineSkinnedRenderer;
        }

        return null;
    }

    private static GameObject CreateOutlineObject(Renderer sourceRenderer)
    {
        GameObject outlineObject =
            new($"{sourceRenderer.gameObject.name} Pickup Outline");
        outlineObject.layer = sourceRenderer.gameObject.layer;

        Transform outlineTransform = outlineObject.transform;
        outlineTransform.SetParent(sourceRenderer.transform, false);
        outlineTransform.localPosition = Vector3.zero;
        outlineTransform.localRotation = Quaternion.identity;
        outlineTransform.localScale = Vector3.one;
        return outlineObject;
    }

    private void ConfigureOutlineRenderer(
        Renderer sourceRenderer,
        Renderer outlineRenderer)
    {
        int materialCount = Mathf.Max(sourceRenderer.sharedMaterials.Length, 1);
        Material[] outlineMaterials = new Material[materialCount];
        for (int i = 0; i < outlineMaterials.Length; i++)
        {
            outlineMaterials[i] = outlineMaterial;
        }

        outlineRenderer.sharedMaterials = outlineMaterials;
        outlineRenderer.shadowCastingMode = ShadowCastingMode.Off;
        outlineRenderer.receiveShadows = false;
        outlineRenderer.lightProbeUsage = LightProbeUsage.Off;
        outlineRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        outlineRenderer.motionVectorGenerationMode =
            MotionVectorGenerationMode.ForceNoMotion;
        outlineRenderer.enabled = false;
    }

    private void ClearOutlineRenderers()
    {
        foreach (OutlineRendererPair pair in rendererPairs)
        {
            if (pair.OutlineRenderer != null)
            {
                GameObject outlineObject = pair.OutlineRenderer.gameObject;
                outlineObject.SetActive(false);
                outlineObject.transform.SetParent(null);
                Destroy(outlineObject);
            }
        }

        rendererPairs.Clear();
        isInitialized = false;
    }

    private readonly struct OutlineRendererPair
    {
        public OutlineRendererPair(
            Renderer sourceRenderer,
            Renderer outlineRenderer)
        {
            SourceRenderer = sourceRenderer;
            OutlineRenderer = outlineRenderer;
        }

        public Renderer SourceRenderer { get; }
        public Renderer OutlineRenderer { get; }
    }
}

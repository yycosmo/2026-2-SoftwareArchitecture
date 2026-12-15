using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 스켈레톤의 부위별 SkinnedMeshRenderer를 원본 뼈대에서 떼어내 조각 단위로 움직일 수
/// 있게 합니다. 스킨 메시는 bones에 등록된 본을 따라 그려지므로, 원본 본과 같은 포즈의
/// 대역 본(프록시)으로 bones를 바꿔 끼웠다가 나중에 원래 목록으로 되돌립니다.
/// 원본 본과 Animator는 건드리지 않습니다. MonoBehaviour가 아닌 일반 C# 클래스로,
/// SkeletonBoneScatterView가 인스턴스를 만들어 위임하는 방식으로 씁니다.
/// 조각 상자는 메시의 본 가중치에서 구하므로 모델 임포트의 Read/Write가 켜져 있어야 합니다.
/// </summary>
public sealed class SkeletonBonePieceRig
{
    private const string ContainerName = "BoneScatterProxies";
    private const float MinimumExtent = 0.01f;

    private sealed class Piece
    {
        public SkinnedMeshRenderer Renderer;
        public Transform[] LiveBones;
        public Transform[] ProxyBones;
        public Transform Pivot;
        public int DominantBoneIndex;
        public Matrix4x4 BindPose;
        public Bounds MeshBounds;
        public Vector3 ReturnStartPivotPosition;
        public Quaternion ReturnStartPivotRotation;
        public Vector3[] ReturnStartLocalPositions;
        public Quaternion[] ReturnStartLocalRotations;
        public Bounds OriginalLocalBounds;
        public bool OriginalUpdateWhenOffscreen;
        public Vector3 Extents;
    }

    private readonly Transform owner;
    private readonly List<Piece> pieces = new();

    private Transform container;
    private Vector3[] scratchPositions = System.Array.Empty<Vector3>();
    private Quaternion[] scratchRotations = System.Array.Empty<Quaternion>();
    private bool hasBuiltPieces;

    public SkeletonBonePieceRig(Transform owner)
    {
        this.owner = owner;
    }

    public int PieceCount => pieces.Count;
    public bool IsDetached { get; private set; }

    /// <summary>
    /// 모든 조각을 원본 뼈대에서 떼어냅니다. 프록시를 원본 본과 같은 포즈로 맞춘 뒤
    /// bones를 바꾸므로 호출 직후에는 화면에 변화가 없습니다. 조각 상자도 바로 구합니다.
    /// </summary>
    public void Detach()
    {
        if (IsDetached)
        {
            return;
        }

        BuildPiecesIfNeeded();
        container.gameObject.SetActive(true);

        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            if (piece.Renderer == null)
            {
                continue;
            }

            // 피벗은 우선 소유자 위치에 두고, ResolvePieceBounds에서 조각 상자 중심으로 옮깁니다.
            piece.Pivot.SetPositionAndRotation(owner.position, Quaternion.identity);
            Vector3 pivotScale = piece.Pivot.lossyScale;

            for (int boneIndex = 0; boneIndex < piece.LiveBones.Length; boneIndex++)
            {
                Transform liveBone = piece.LiveBones[boneIndex];
                Transform proxyBone = piece.ProxyBones[boneIndex];
                if (liveBone == null || proxyBone == null)
                {
                    continue;
                }

                proxyBone.SetPositionAndRotation(liveBone.position, liveBone.rotation);
                // 프록시의 최종 스케일이 원본 본과 다르면 메시 크기가 달라지므로 맞춰 줍니다.
                proxyBone.localScale = DivideScale(liveBone.lossyScale, pivotScale);
            }

            piece.OriginalLocalBounds = piece.Renderer.localBounds;
            piece.OriginalUpdateWhenOffscreen = piece.Renderer.updateWhenOffscreen;
            piece.Renderer.bones = piece.ProxyBones;
            // 기본 bounds는 원본 뼈대 기준으로 고정돼 있어, 떨어진 조각이 컬링되지 않도록
            // 프록시 포즈 기준으로 매 프레임 다시 계산하게 합니다.
            piece.Renderer.updateWhenOffscreen = true;
        }

        IsDetached = true;
        ResolvePieceBounds();
    }

    /// <summary>
    /// 각 조각의 기준 프록시 본이 지금 보이는 자세로 조각 상자를 구하고, 피벗을 상자의 중심과
    /// 회전으로 옮깁니다. 프록시의 월드 포즈는 그대로라 화면에는 변화가 없습니다.
    /// </summary>
    public void ResolvePieceBounds()
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            if (piece.Renderer == null)
            {
                continue;
            }

            ResolvePieceBox(
                piece,
                piece.ProxyBones[piece.DominantBoneIndex],
                out Vector3 center,
                out Quaternion rotation,
                out Vector3 extents);
            piece.Extents = Vector3.Max(extents, Vector3.one * MinimumExtent);
            MovePivotKeepingProxies(piece, center, rotation);
        }
    }

    public Vector3 GetPieceCenter(int pieceIndex)
    {
        return pieces[pieceIndex].Pivot.position;
    }

    /// <summary>
    /// ResolvePieceBounds 시점의 조각 상자 회전입니다. 상자의 축이 GetPieceExtents의 축입니다.
    /// </summary>
    public Quaternion GetPieceRotation(int pieceIndex)
    {
        return pieces[pieceIndex].Pivot.rotation;
    }

    /// <summary>
    /// 조각 상자의 절반 크기입니다. 피벗(조각 상자) 축 기준입니다.
    /// </summary>
    public Vector3 GetPieceExtents(int pieceIndex)
    {
        return pieces[pieceIndex].Extents;
    }

    /// <summary>
    /// 조각을 상자 중심 기준으로 통째로 옮깁니다. rotation은 피벗(조각 상자)의 월드 회전입니다.
    /// </summary>
    public void SetPiecePose(int pieceIndex, Vector3 center, Quaternion rotation)
    {
        pieces[pieceIndex].Pivot.SetPositionAndRotation(center, rotation);
    }

    /// <summary>
    /// 재조립을 시작할 때 호출해 피벗의 현재 자세와 프록시의 피벗 기준 자세를 보간 시작점으로 저장합니다.
    /// </summary>
    public void CaptureReturnStart()
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            piece.ReturnStartPivotPosition = piece.Pivot.position;
            piece.ReturnStartPivotRotation = piece.Pivot.rotation;

            for (int boneIndex = 0; boneIndex < piece.ProxyBones.Length; boneIndex++)
            {
                Transform proxyBone = piece.ProxyBones[boneIndex];
                if (proxyBone == null)
                {
                    continue;
                }

                piece.ReturnStartLocalPositions[boneIndex] = proxyBone.localPosition;
                piece.ReturnStartLocalRotations[boneIndex] = proxyBone.localRotation;
            }
        }
    }

    /// <summary>
    /// 조각을 저장된 시작 자세에서 살아 있는 원본 본의 현재 자세로 보간합니다. 조각은 상자 중심을
    /// 기준으로 통째로 움직이고, 조각 안 본끼리의 상대 자세 차이만 따로 섞습니다.
    /// weight가 1이면 원본 본과 완전히 겹치므로 그 뒤 Restore를 호출해도 튀지 않습니다.
    /// </summary>
    public void BlendToLiveBones(int pieceIndex, float weight, float arcHeight)
    {
        Piece piece = pieces[pieceIndex];
        ResolvePieceBox(
            piece,
            piece.LiveBones[piece.DominantBoneIndex],
            out Vector3 targetCenter,
            out Quaternion targetRotation,
            out _);

        // 바닥을 끌며 오지 않도록 중간에 떠올랐다가 내려앉는 호를 더합니다.
        float lift = Mathf.Sin(weight * Mathf.PI) * arcHeight;
        piece.Pivot.SetPositionAndRotation(
            Vector3.Lerp(piece.ReturnStartPivotPosition, targetCenter, weight) + Vector3.up * lift,
            Quaternion.Slerp(piece.ReturnStartPivotRotation, targetRotation, weight));

        // 도착 자세의 피벗에서 본 원본 본의 로컬 자세로 섞어야 weight 1에서 원본 본과 정확히 겹칩니다.
        Quaternion inverseTargetRotation = Quaternion.Inverse(targetRotation);
        Vector3 pivotScale = piece.Pivot.lossyScale;
        for (int boneIndex = 0; boneIndex < piece.ProxyBones.Length; boneIndex++)
        {
            Transform liveBone = piece.LiveBones[boneIndex];
            Transform proxyBone = piece.ProxyBones[boneIndex];
            if (liveBone == null || proxyBone == null)
            {
                continue;
            }

            Vector3 targetLocalPosition = DivideScale(
                inverseTargetRotation * (liveBone.position - targetCenter),
                pivotScale);
            Quaternion targetLocalRotation = inverseTargetRotation * liveBone.rotation;
            proxyBone.SetLocalPositionAndRotation(
                Vector3.Lerp(piece.ReturnStartLocalPositions[boneIndex], targetLocalPosition, weight),
                Quaternion.Slerp(piece.ReturnStartLocalRotations[boneIndex], targetLocalRotation, weight));
        }
    }

    /// <summary>
    /// 모든 조각을 원본 뼈대에 다시 붙이고 렌더러 설정을 분리 전 값으로 되돌립니다.
    /// </summary>
    public void Restore()
    {
        if (!IsDetached)
        {
            return;
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            if (piece.Renderer == null)
            {
                continue;
            }

            piece.Renderer.bones = piece.LiveBones;
            piece.Renderer.updateWhenOffscreen = piece.OriginalUpdateWhenOffscreen;
            // updateWhenOffscreen이 켜져 있는 동안 바뀐 localBounds를 원래 값으로 되돌립니다.
            piece.Renderer.localBounds = piece.OriginalLocalBounds;
        }

        if (container != null)
        {
            container.gameObject.SetActive(false);
        }

        IsDetached = false;
    }

    /// <summary>
    /// 소유 컴포넌트가 파괴될 때 호출해 조각을 복원하고 프록시 오브젝트를 정리합니다.
    /// </summary>
    public void Dispose()
    {
        Restore();
        if (container != null)
        {
            Object.Destroy(container.gameObject);
            container = null;
        }

        pieces.Clear();
        hasBuiltPieces = false;
    }

    private void BuildPiecesIfNeeded()
    {
        if (hasBuiltPieces)
        {
            return;
        }

        hasBuiltPieces = true;
        // 메시 이름이 불규칙하고 모델을 다시 임포트하면 직렬화 참조가 끊길 수 있어,
        // 이름이나 Inspector 연결 없이 런타임에 수집합니다.
        SkinnedMeshRenderer[] renderers =
            owner.GetComponentsInChildren<SkinnedMeshRenderer>(true);

        // Animator 계층 안에 Transform을 추가하면 Animator가 다시 바인딩될 수 있어
        // 프록시는 소유자 루트 바로 아래에 둡니다.
        container = new GameObject(ContainerName).transform;
        container.SetParent(owner, false);

        int maxBoneCount = 0;
        for (int i = 0; i < renderers.Length; i++)
        {
            SkinnedMeshRenderer renderer = renderers[i];
            Mesh mesh = renderer.sharedMesh;
            if (mesh == null)
            {
                continue;
            }

            // bones는 메시의 본 인덱스와 길이가 같아야 하므로 렌더러가 참조하는 본 전체를 프록시로 복제합니다.
            Transform[] liveBones = renderer.bones;
            if (liveBones.Length == 0)
            {
                continue;
            }

            Transform pivot = new GameObject($"Piece_{renderer.name}").transform;
            pivot.SetParent(container, false);

            Transform[] proxyBones = new Transform[liveBones.Length];
            for (int boneIndex = 0; boneIndex < liveBones.Length; boneIndex++)
            {
                if (liveBones[boneIndex] == null)
                {
                    continue;
                }

                Transform proxyBone = new GameObject(liveBones[boneIndex].name).transform;
                proxyBone.SetParent(pivot, false);
                proxyBones[boneIndex] = proxyBone;
            }

            int dominantBoneIndex = FindDominantBoneIndex(mesh, liveBones.Length);
            pieces.Add(new Piece
            {
                Renderer = renderer,
                LiveBones = liveBones,
                ProxyBones = proxyBones,
                Pivot = pivot,
                DominantBoneIndex = dominantBoneIndex,
                BindPose = mesh.bindposes[dominantBoneIndex],
                MeshBounds = mesh.bounds,
                ReturnStartLocalPositions = new Vector3[liveBones.Length],
                ReturnStartLocalRotations = new Quaternion[liveBones.Length],
                Extents = Vector3.one * MinimumExtent
            });
            maxBoneCount = Mathf.Max(maxBoneCount, liveBones.Length);
        }

        scratchPositions = new Vector3[maxBoneCount];
        scratchRotations = new Quaternion[maxBoneCount];
    }

    /// <summary>
    /// 가중치 합이 가장 큰 본을 찾습니다. 조각 메시는 거의 본 하나에만 붙어 있어 그 본이 조각의 자세를 대표합니다.
    /// </summary>
    private static int FindDominantBoneIndex(Mesh mesh, int boneCount)
    {
        float[] weightSums = new float[boneCount];
        foreach (BoneWeight1 boneWeight in mesh.GetAllBoneWeights())
        {
            weightSums[boneWeight.boneIndex] += boneWeight.weight;
        }

        int dominantBoneIndex = 0;
        for (int boneIndex = 1; boneIndex < boneCount; boneIndex++)
        {
            if (weightSums[boneIndex] > weightSums[dominantBoneIndex])
            {
                dominantBoneIndex = boneIndex;
            }
        }

        return dominantBoneIndex;
    }

    /// <summary>
    /// 바인드 자세의 메시 bounds를 기준 본의 현재 자세로 옮겨 조각 상자의 중심, 회전, 절반 크기를 구합니다.
    /// 메시는 바인드 자세에서 축에 맞춰 만들어져 있어, 월드 축 AABB와 달리 비스듬한 조각도 꼭 맞게 감쌉니다.
    /// </summary>
    private static void ResolvePieceBox(
        Piece piece,
        Transform bone,
        out Vector3 center,
        out Quaternion rotation,
        out Vector3 extents)
    {
        Matrix4x4 meshToWorld = bone.localToWorldMatrix * piece.BindPose;
        center = meshToWorld.MultiplyPoint3x4(piece.MeshBounds.center);
        rotation = meshToWorld.rotation;
        extents = Vector3.Scale(piece.MeshBounds.extents, meshToWorld.lossyScale);
    }

    /// <summary>
    /// 자식 프록시의 월드 포즈는 그대로 둔 채 피벗만 지정한 위치와 회전으로 옮깁니다.
    /// </summary>
    private void MovePivotKeepingProxies(Piece piece, Vector3 pivotPosition, Quaternion pivotRotation)
    {
        for (int boneIndex = 0; boneIndex < piece.ProxyBones.Length; boneIndex++)
        {
            Transform proxyBone = piece.ProxyBones[boneIndex];
            if (proxyBone == null)
            {
                continue;
            }

            scratchPositions[boneIndex] = proxyBone.position;
            scratchRotations[boneIndex] = proxyBone.rotation;
        }

        piece.Pivot.SetPositionAndRotation(pivotPosition, pivotRotation);

        for (int boneIndex = 0; boneIndex < piece.ProxyBones.Length; boneIndex++)
        {
            Transform proxyBone = piece.ProxyBones[boneIndex];
            if (proxyBone == null)
            {
                continue;
            }

            proxyBone.SetPositionAndRotation(
                scratchPositions[boneIndex],
                scratchRotations[boneIndex]);
        }
    }

    private static Vector3 DivideScale(Vector3 scale, Vector3 divisor)
    {
        return new Vector3(
            Mathf.Approximately(divisor.x, 0f) ? scale.x : scale.x / divisor.x,
            Mathf.Approximately(divisor.y, 0f) ? scale.y : scale.y / divisor.y,
            Mathf.Approximately(divisor.z, 0f) ? scale.z : scale.z / divisor.z);
    }
}

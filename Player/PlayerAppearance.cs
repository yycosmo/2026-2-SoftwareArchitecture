using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// 플레이어 외형(캐릭터 × 색)을 복제합니다. 호스트가 Spawn 직전에 한 번 기록하고 이후 바꾸지 않습니다.
/// 에셋의 6개 캐릭터는 스켈레톤이 같으므로, 프리팹에 고정된 생존 리그와 래그돌 리그에
/// 선택된 캐릭터의 메시·머티리얼만 갈아 끼우고 짝 머리카락을 켭니다.
/// 1인칭 팔 리그에는 캐릭터별 팔 메시(없으면 색만)를 같은 방식으로 입힙니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerAppearance : NetworkBehaviour
{
    public const int ColorsPerCharacter = 3;

    [Serializable]
    private struct Character
    {
        [Tooltip("메시와 본 이름을 읽어 올 에셋 캐릭터 프리팹입니다.")]
        public GameObject sourcePrefab;

        [Tooltip("색 변형별 몸 머티리얼 3개(A, B, C)입니다.")]
        public Material[] colorMaterials;

        [Tooltip("1인칭 팔 메시가 든 모델 에셋입니다. 비우면 첫 캐릭터의 팔과 색을 씁니다.")]
        public GameObject armsPrefab;
    }

    [Tooltip("캐릭터 목록입니다. 외형 인덱스 = 캐릭터 번호 × 3 + 색 번호입니다.")]
    [SerializeField] private Character[] characters;

    [Tooltip("생존 리그의 몸 렌더러입니다.")]
    [SerializeField] private SkinnedMeshRenderer livingBody;

    [Tooltip("래그돌 리그의 몸 렌더러입니다.")]
    [SerializeField] private SkinnedMeshRenderer ragdollBody;

    [Tooltip("캐릭터 순서대로, 생존 리그 HEAD container 아래의 머리카락입니다.")]
    [SerializeField] private GameObject[] livingHairs;

    [Tooltip("캐릭터 순서대로, 래그돌 리그 HEAD container 아래의 머리카락입니다.")]
    [SerializeField] private GameObject[] ragdollHairs;

    [Networked] private int AppearanceIndexPlusOne { get; set; }

    public int Count => characters.Length * ColorsPerCharacter;
    public bool HasAppearance => AppearanceIndexPlusOne > 0;
    public int AppearanceIndex => AppearanceIndexPlusOne - 1;

    public int PickRandomIndex() => UnityEngine.Random.Range(0, Count);

    /// <summary>
    /// State Authority에서 외형을 기록합니다. 이미 기록된 외형은 덮어쓰지 않습니다.
    /// </summary>
    internal bool TryAssign(int index)
    {
        if (!HasStateAuthority || HasAppearance || index < 0 || index >= Count)
        {
            return false;
        }

        AppearanceIndexPlusOne = index + 1;
        return true;
    }

    public override void Spawned()
    {
        if (HasAppearance)
        {
            Apply(AppearanceIndex);
        }
    }

    private void Apply(int index)
    {
        int characterIndex = index / ColorsPerCharacter;
        int colorIndex = index % ColorsPerCharacter;
        Character character = characters[characterIndex];
        SkinnedMeshRenderer source =
            character.sourcePrefab.GetComponentInChildren<SkinnedMeshRenderer>(true);
        Material material = character.colorMaterials[colorIndex];

        Retarget(livingBody, source, material);
        Retarget(ragdollBody, source, material);
        SetActiveHair(livingHairs, characterIndex);
        SetActiveHair(ragdollHairs, characterIndex);
    }

    /// <summary>
    /// 1인칭 팔 리그 렌더러에 이 플레이어의 팔 메시와 색 머티리얼을 입힙니다.
    /// 팔 fbx끼리는 본 이름이 같으므로 몸과 같은 이름 매칭으로 메시를 옮깁니다.
    /// 텍스처 UV 가 캐릭터마다 달라, 팔 모델이 없는 캐릭터는 첫 캐릭터의 팔과 색을 함께 씁니다.
    /// </summary>
    public void ApplyArmsTo(SkinnedMeshRenderer target)
    {
        if (!HasAppearance)
        {
            return;
        }

        Character character = characters[AppearanceIndex / ColorsPerCharacter];
        if (character.armsPrefab == null)
        {
            character = characters[0];
        }

        Retarget(
            target,
            character.armsPrefab.GetComponentInChildren<SkinnedMeshRenderer>(true),
            character.colorMaterials[AppearanceIndex % ColorsPerCharacter]);
    }

    /// <summary>
    /// 원본 렌더러의 본 배열을 대상 리그에서 같은 이름의 본으로 바꿔 메시를 옮깁니다.
    /// </summary>
    private void Retarget(
        SkinnedMeshRenderer target,
        SkinnedMeshRenderer source,
        Material material)
    {
        Dictionary<string, Transform> rigBones = new();
        foreach (Transform bone in target.transform.parent.GetComponentsInChildren<Transform>(true))
        {
            rigBones.TryAdd(bone.name, bone);
        }

        Transform[] sourceBones = source.bones;
        Transform[] bones = new Transform[sourceBones.Length];
        for (int i = 0; i < sourceBones.Length; i++)
        {
            if (!rigBones.TryGetValue(sourceBones[i].name, out bones[i]))
            {
                Debug.LogError(
                    $"{nameof(PlayerAppearance)}: 리그에 '{sourceBones[i].name}' 본이 없어 '{source.sharedMesh.name}' 메시를 적용하지 못했습니다.",
                    this);
                return;
            }
        }

        target.sharedMesh = source.sharedMesh;
        target.bones = bones;
        target.rootBone = rigBones[source.rootBone.name];
        target.localBounds = source.localBounds;
        target.sharedMaterial = material;
    }

    private static void SetActiveHair(GameObject[] hairs, int characterIndex)
    {
        for (int i = 0; i < hairs.Length; i++)
        {
            hairs[i].SetActive(i == characterIndex);
        }
    }
}

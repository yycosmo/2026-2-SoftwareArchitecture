using System.Collections.Generic;
using Fusion;
using UnityEngine;

[CreateAssetMenu(
    fileName = "ItemPersistenceCatalog",
    menuName = "Game/Item Persistence Catalog")]
public sealed class ItemPersistenceCatalog : ScriptableObject
{
    [Tooltip("씬 전환 중 안정 ID로 복원할 수 있는 아이템 정의 목록입니다.")]
    [SerializeField] private ItemDefinition[] definitions;

    private readonly Dictionary<string, ItemDefinition> definitionById = new();
    private bool isCacheReady;
    private bool isCacheValid;

    /// <summary>
    /// 등록된 아이템 정의 전체입니다. [로비 컴퓨터] 시작 메뉴 Spawn Item 창이 이 순서대로 목록을 그립니다.
    /// </summary>
    public IReadOnlyList<ItemDefinition> Definitions =>
        definitions ?? System.Array.Empty<ItemDefinition>();

    public bool TryGetPrefab(string id, out NetworkObject prefab)
    {
        if (!EnsureCache())
        {
            prefab = null;
            return false;
        }

        prefab = null;
        if (string.IsNullOrWhiteSpace(id) ||
            !definitionById.TryGetValue(
                id,
                out ItemDefinition definition) ||
            definition == null)
        {
            return false;
        }

        prefab = definition.Prefab;
        return prefab != null;
    }

    public void ClearCache()
    {
        definitionById.Clear();
        isCacheReady = false;
        isCacheValid = false;
    }

    public bool TryValidateCatalog(out string errorMessage)
    {
        ClearCache();
        return BuildCache(out errorMessage);
    }

    private bool EnsureCache()
    {
        if (isCacheReady)
        {
            return isCacheValid;
        }

        bool isValid = BuildCache(out string errorMessage);
        if (!isValid)
        {
            Debug.LogError(errorMessage, this);
        }

        return isValid;
    }

    private bool BuildCache(out string errorMessage)
    {
        isCacheReady = true;
        isCacheValid = true;
        definitionById.Clear();
        List<string> errors = new();
        HashSet<NetworkObject> registeredPrefabs = new();
        if (definitions == null || definitions.Length == 0)
        {
            isCacheValid = false;
            errorMessage = $"{name}: 아이템 영속 카탈로그가 비어 있습니다.";
            return false;
        }

        foreach (ItemDefinition definition in definitions)
        {
            if (definition == null)
            {
                errors.Add("비어 있는 아이템 정의 항목이 있습니다.");
                continue;
            }

            if (!definition.TryValidate(out string validationError))
            {
                errors.Add(validationError);
                continue;
            }

            if (definitionById.ContainsKey(definition.Id))
            {
                errors.Add(
                    $"중복 아이템 영속 ID '{definition.Id}'가 있습니다.");
                continue;
            }

            if (!registeredPrefabs.Add(definition.Prefab))
            {
                errors.Add(
                    $"'{definition.DisplayName}' 프리팹이 영속 카탈로그에 중복 등록되어 있습니다.");
                continue;
            }

            definitionById.Add(definition.Id, definition);
        }

        isCacheValid = errors.Count == 0;
        errorMessage = isCacheValid
            ? string.Empty
            : $"{name}: 아이템 영속 카탈로그 검증에 실패했습니다.\n- " +
              string.Join("\n- ", errors);
        return isCacheValid;
    }

    private void OnValidate()
    {
        ClearCache();
    }

    [ContextMenu("카탈로그 검증")]
    private void ValidateCatalogFromContextMenu()
    {
        if (!TryValidateCatalog(out string errorMessage))
        {
            Debug.LogError(errorMessage, this);
        }
    }
}

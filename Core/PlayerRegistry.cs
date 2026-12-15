using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PlayerRegistry : MonoBehaviour, IPlayerRegistry
{
    private readonly Dictionary<PlayerRef, NetworkObject> players = new();
    private readonly Dictionary<NetworkObject, PlayerRef> playerRefs = new();

    public event Action<RegisteredPlayer> PlayerRegistered;
    public event Action<RegisteredPlayer> PlayerUnregistered;

    public IEnumerable<RegisteredPlayer> Players
    {
        get
        {
            RemoveStaleEntries();
            RegisteredPlayer[] snapshot =
                new RegisteredPlayer[players.Count];
            int index = 0;
            foreach (KeyValuePair<PlayerRef, NetworkObject> entry in players)
            {
                snapshot[index++] =
                    new RegisteredPlayer(entry.Key, entry.Value);
            }

            return snapshot;
        }
    }

    public bool TryGet(PlayerRef player, out NetworkObject playerObject)
    {
        if (!players.TryGetValue(player, out playerObject))
        {
            return false;
        }

        if (IsUsable(playerObject))
        {
            return true;
        }

        Unregister(player);
        playerObject = null;
        return false;
    }

    public bool TryGet(NetworkObject playerObject, out PlayerRef player)
    {
        player = default;
        if (ReferenceEquals(playerObject, null))
        {
            return false;
        }

        if (!IsUsable(playerObject))
        {
            if (playerRefs.TryGetValue(playerObject, out PlayerRef stalePlayer))
            {
                Unregister(stalePlayer, playerObject);
            }

            return false;
        }

        if (!playerRefs.TryGetValue(playerObject, out player))
        {
            return false;
        }

        if (players.TryGetValue(player, out NetworkObject current) &&
            current == playerObject)
        {
            return true;
        }

        playerRefs.Remove(playerObject);
        player = default;
        return false;
    }

    public bool Register(PlayerRef player, NetworkObject playerObject)
    {
        if (!IsUsable(playerObject))
        {
            return false;
        }

        if (players.TryGetValue(player, out NetworkObject current))
        {
            if (current == playerObject && IsUsable(current))
            {
                return true;
            }

            Unregister(player);
        }

        if (playerRefs.TryGetValue(
                playerObject,
                out PlayerRef existingPlayer))
        {
            if (players.TryGetValue(
                    existingPlayer,
                    out NetworkObject existingObject) &&
                existingObject == playerObject &&
                IsUsable(existingObject))
            {
                return false;
            }

            playerRefs.Remove(playerObject);
        }

        players.Add(player, playerObject);
        playerRefs.Add(playerObject, player);
        PlayerRegistered?.Invoke(new RegisteredPlayer(player, playerObject));
        return true;
    }

    public bool Unregister(PlayerRef player, NetworkObject playerObject = null)
    {
        if (!players.TryGetValue(player, out NetworkObject current) ||
            playerObject != null && current != playerObject)
        {
            return false;
        }

        players.Remove(player);
        playerRefs.Remove(current);
        PlayerUnregistered?.Invoke(new RegisteredPlayer(player, current));
        return true;
    }

    public bool Unregister(NetworkObject playerObject)
    {
        return TryGet(playerObject, out PlayerRef player) &&
               Unregister(player, playerObject);
    }

    public void Clear()
    {
        if (players.Count == 0)
        {
            playerRefs.Clear();
            return;
        }

        RegisteredPlayer[] removed = new RegisteredPlayer[players.Count];
        int index = 0;
        foreach (KeyValuePair<PlayerRef, NetworkObject> entry in players)
        {
            removed[index++] = new RegisteredPlayer(entry.Key, entry.Value);
        }

        players.Clear();
        playerRefs.Clear();
        foreach (RegisteredPlayer player in removed)
        {
            PlayerUnregistered?.Invoke(player);
        }
    }

    private void RemoveStaleEntries()
    {
        if (players.Count == 0)
        {
            playerRefs.Clear();
            return;
        }

        List<PlayerRef> stalePlayers = null;
        foreach (KeyValuePair<PlayerRef, NetworkObject> entry in players)
        {
            if (IsUsable(entry.Value))
            {
                continue;
            }

            stalePlayers ??= new List<PlayerRef>();
            stalePlayers.Add(entry.Key);
        }

        if (stalePlayers == null)
        {
            return;
        }

        foreach (PlayerRef player in stalePlayers)
        {
            Unregister(player);
        }
    }

    private static bool IsUsable(NetworkObject playerObject)
    {
        return playerObject != null &&
               playerObject.IsValid;
    }
}

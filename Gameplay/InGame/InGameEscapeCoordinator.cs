using System;
using System.Collections.Generic;
using Fusion;

/// <summary>
/// 인게임 차량 출발을 플레이어 처리와 매치 클리어 확정으로 조율합니다.
/// 출발하면 차 밖의 플레이어가 죽으므로, 남겨질 살아 있는 인원을 운전석 출발 안내에 알려 줍니다.
/// </summary>
public sealed class InGameEscapeCoordinator : IDisposable, IVehicleDepartureRule
{
    private readonly VehicleBoardingState vehicle;
    private readonly IInGameMatchCommands matchCommands;
    private readonly InGameRewardService rewardService;
    private readonly IPlayerRegistry players;
    private bool rewardCalculated;

    public InGameEscapeCoordinator(
        VehicleBoardingState vehicle,
        IInGameMatchCommands matchCommands,
        InGameRewardService rewardService,
        IPlayerRegistry players)
    {
        this.vehicle = vehicle;
        this.matchCommands = matchCommands;
        this.rewardService = rewardService;
        this.players = players;
        if (this.vehicle != null)
        {
            this.vehicle.BindDepartureRule(this);
            this.vehicle.DepartureRequested += HandleDepartureRequested;
            this.vehicle.DepartureConfirmationChanged +=
                HandleDepartureConfirmationChanged;
            if (this.vehicle.StateBufferIsValid &&
                this.vehicle.DepartureConfirmed)
            {
                HandleDepartureConfirmationChanged(true);
            }
        }
    }

    public void Dispose()
    {
        if (vehicle != null)
        {
            vehicle.BindDepartureRule(null);
            vehicle.DepartureRequested -= HandleDepartureRequested;
            vehicle.DepartureConfirmationChanged -=
                HandleDepartureConfirmationChanged;
        }
    }

    // 인게임은 언제든 출발할 수 있습니다.
    public bool TryGetBlockReason(out string reason)
    {
        reason = null;
        return false;
    }

    public int CountLeftBehind()
    {
        if (vehicle == null || players == null)
        {
            return 0;
        }

        int count = 0;
        foreach (RegisteredPlayer player in players.Players)
        {
            if (player.PlayerObject != null &&
                player.PlayerObject.TryGetComponent(out IVehiclePassenger passenger) &&
                passenger.IsAlive &&
                !vehicle.IsPlayerBoarded(player.PlayerObject))
            {
                count++;
            }
        }

        return count;
    }

    private void HandleDepartureRequested(VehicleBoardingState source)
    {
        if (source != vehicle ||
            source.Runner == null ||
            !source.Runner.IsRunning ||
            !source.HasStateAuthority)
        {
            return;
        }

        if (!source.TryConfirmDeparture())
        {
            return;
        }

        ForceUnboardedPlayersToSpectate(source);
        if (matchCommands?.TryEndMatch(InGameMatchResult.Cleared) != true)
        {
            source.TryRollbackDeparture();
            return;
        }
    }

    private void HandleDepartureConfirmationChanged(bool isConfirmed)
    {
        if (!isConfirmed)
        {
            rewardCalculated = false;
            return;
        }

        if (rewardCalculated)
        {
            return;
        }

        rewardCalculated = true;
        List<NetworkObject> trunkItems = new();
        if (vehicle.TryGetComponent(out VehicleTrunk trunk))
        {
            trunk.CollectItems(trunkItems);
        }

        rewardService?.Calculate(GetBoardedInventories(vehicle), trunkItems);
    }

    private static void ForceUnboardedPlayersToSpectate(
        VehicleBoardingState source)
    {
        NetworkRunner runner = source.Runner;
        foreach (PlayerRef player in runner.ActivePlayers)
        {
            NetworkObject playerObject = runner.GetPlayerObject(player);
            if (playerObject == null || source.IsPlayerBoarded(playerObject))
            {
                continue;
            }

            if (playerObject.TryGetComponent(out IVehiclePassenger passenger))
            {
                passenger.ForceDeath();
            }
        }
    }

    private static IReadOnlyList<PlayerInventory> GetBoardedInventories(
        VehicleBoardingState source)
    {
        List<PlayerInventory> inventories = new();
        IReadOnlyList<NetworkObject> boardedPlayers =
            source.GetBoardedPlayerObjects();
        for (int i = 0; i < boardedPlayers.Count; i++)
        {
            if (boardedPlayers[i] != null &&
                boardedPlayers[i].TryGetComponent(
                    out PlayerInventory inventory))
            {
                inventories.Add(inventory);
            }
        }

        return inventories;
    }
}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// [임시 테스트] 재접속 기능을 사람 없이 끝까지 돌려 보는 자동 시나리오입니다. 에디터와 Development 빌드에서만 컴파일되며,
/// 명령줄에 -reconnectAutoTest host|client|intruder 가 있을 때만 스스로 생성됩니다. 검증이 끝나면 이 파일을 지워도 됩니다.
/// - host: 공개 방을 만들고, Client 아바타의 끊김·재연결·유예 만료를 지켜봅니다. 로비에서 재연결을 확인하면 매치를 시작해 InGame으로 넘어갑니다.
/// - client: 참가 → (로비) 끊김 흉내 → 자동 재접속 후 같은 아바타·가방인지 확인 → (InGame) 한 번 더 → 마지막에 끊고 돌아오지 않음.
/// - intruder: Host가 InGame으로 넘어간 뒤 처음 보는 플레이어로 참가를 시도해 거절되는지 확인합니다.
/// 결과는 "[AUTOTEST] PASS/FAIL ..." 줄과 마지막 "[AUTOTEST] RESULT ..." 줄로 로그에 남깁니다.
/// </summary>
public sealed class ReconnectAutoTest : MonoBehaviour
{
    private const string Tag = "[AUTOTEST]";
    private const float OverallTimeoutSeconds = 540f;

    private sealed class TrackedAvatar
    {
        public bool IsDisconnected;
        public float DisconnectedAt;
    }

    private readonly Dictionary<NetworkId, TrackedAvatar> trackedAvatars = new();
    private readonly HashSet<NetworkId> seenAvatarIds = new();
    private readonly List<NetworkId> removedAvatarIds = new();

    private string role;
    private string roomName;
    private string signalDirectory;
    private SessionCoordinator coordinator;
    private SceneFlowManager sceneFlow;
    private LobbyEntryService lobbyEntry;
    private string trackedSceneName;
    private int rebindCount;
    private int expiredCount;
    private float lastExpireSeconds;
    private int failureCount;
    private bool isFinished;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateIfRequested()
    {
        string requestedRole = GetArgument("-reconnectAutoTest");
        if (string.IsNullOrEmpty(requestedRole))
        {
            return;
        }

        GameObject root = new GameObject($"[임시 테스트] {nameof(ReconnectAutoTest)}");
        DontDestroyOnLoad(root);
        ReconnectAutoTest test = root.AddComponent<ReconnectAutoTest>();
        test.role = requestedRole.ToLowerInvariant();
        test.roomName = GetArgument("-reconnectAutoTestRoom") ?? "ReconnectAutoTest";
        test.signalDirectory = GetArgument("-reconnectAutoTestDir") ?? Application.temporaryCachePath;
    }

    private void Start()
    {
        // 한 PC에서 인스턴스 여러 개를 배치 모드로 돌리므로 프레임을 묶어 CPU를 아낍니다.
        Application.targetFrameRate = 30;
        RunAsync();
    }

    private void Update()
    {
        if (!isFinished && Time.realtimeSinceStartup > OverallTimeoutSeconds)
        {
            Fail($"전체 시간 {OverallTimeoutSeconds}초 초과");
            Finish();
        }
    }

    private async void RunAsync()
    {
        try
        {
            Log($"시작 role={role} room={roomName} key={PlayerIdentity.Local}");
            if (!await WaitForServicesAsync())
            {
                Fail("메인 메뉴와 세션 서비스 준비 시간 초과");
            }
            else if (role == "host")
            {
                await RunHostAsync();
            }
            else if (role == "client")
            {
                await RunClientAsync();
            }
            else if (role == "intruder")
            {
                await RunIntruderAsync();
            }
            else if (role == "mhost")
            {
                await RunMigrationHostAsync();
            }
            else if (role == "mclient")
            {
                await RunMigrationClientAsync();
            }
            else
            {
                Fail($"알 수 없는 role '{role}'");
            }
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            Fail($"예외 {exception.GetType().Name}: {exception.Message}");
        }

        Finish();
    }

    // ---------------- Host ----------------

    private async Task RunHostAsync()
    {
        TryDeleteSignal();
        SessionStartResult created = await lobbyEntry.CreatePublicAsync(roomName, string.Empty);
        if (!created.IsSuccess)
        {
            Fail($"방 생성 실패: {created.ErrorMessage} ({created.FailureReason})");
            return;
        }

        Log("HOST_READY");
        if (!await WaitUntilAsync(() => { PollAvatars(); return rebindCount >= 1; }, 240f))
        {
            Fail("로비에서 Client 아바타 재연결을 보지 못했습니다");
            return;
        }

        Pass("HOST_LOBBY_REBIND: 끊긴 Client가 같은 아바타로 돌아왔습니다");
        await DelayAsync(5f);

        if (!coordinator.TrySetMatchInProgress(true))
        {
            Fail("매치 진행 표시에 실패했습니다");
            return;
        }

        if (!await sceneFlow.LoadNetworkInGameAsync())
        {
            Fail("InGame 로드에 실패했습니다");
            return;
        }

        if (!await WaitUntilAsync(
                () => SceneManager.GetActiveScene().name == "InGame" && !sceneFlow.IsLoading,
                90f))
        {
            Fail("InGame 활성화 대기 시간 초과");
            return;
        }

        WriteSignal("INGAME");
        Log("HOST_INGAME (매치 진행 중, 방 숨김)");

        if (!await WaitUntilAsync(() => { PollAvatars(); return rebindCount >= 2; }, 240f))
        {
            Fail("InGame에서 Client 아바타 재연결을 보지 못했습니다");
            return;
        }

        Pass("HOST_INGAME_REBIND: 매치 중 끊긴 Client를 다시 받아 같은 아바타를 돌려줬습니다");

        if (!await WaitUntilAsync(
                () => { PollAvatars(); return expiredCount >= 1; },
                SessionRules.DisconnectGraceSeconds + 120f))
        {
            Fail("유예 만료 후 아바타 정리를 보지 못했습니다");
            return;
        }

        if (lastExpireSeconds < SessionRules.DisconnectGraceSeconds - 2f ||
            lastExpireSeconds > SessionRules.DisconnectGraceSeconds + 15f)
        {
            Fail($"아바타 정리 시점이 유예 시간과 다릅니다 ({lastExpireSeconds:0.0}초)");
        }
        else
        {
            Pass($"HOST_GRACE_EXPIRE: 돌아오지 않은 아바타를 {lastExpireSeconds:0.0}초 뒤 정리했습니다");
        }

        // 침입자 시도 로그가 끝날 시간을 둡니다.
        await DelayAsync(5f);
    }

    /// <summary>
    /// 지금 씬의 아바타 상태를 이전 확인과 비교해 끊김·재연결·정리 이벤트를 셉니다. 씬 전환 중에는 건너뜁니다.
    /// </summary>
    private void PollAvatars()
    {
        NetworkRunner runner = coordinator.CurrentRuntime?.Runner;
        if (runner == null || !runner.IsRunning || sceneFlow.IsLoading || runner.IsSceneManagerBusy)
        {
            return;
        }

        string sceneName = SceneManager.GetActiveScene().name;
        if (sceneName != trackedSceneName)
        {
            trackedAvatars.Clear();
            trackedSceneName = sceneName;
        }

        float now = Time.realtimeSinceStartup;
        seenAvatarIds.Clear();
        foreach (PlayerConnectionPresence presence in
                 FindObjectsByType<PlayerConnectionPresence>(FindObjectsSortMode.None))
        {
            if (presence.Object == null || !presence.Object.IsValid)
            {
                continue;
            }

            NetworkId id = presence.Object.Id;
            seenAvatarIds.Add(id);
            if (!trackedAvatars.TryGetValue(id, out TrackedAvatar tracked))
            {
                trackedAvatars[id] = new TrackedAvatar { IsDisconnected = presence.IsDisconnected };
                Log($"[{sceneName}] 아바타 등장 {id} key={ShortKey(presence.Key)} 주인={presence.Object.InputAuthority} 호스트본인={presence.Object.InputAuthority == runner.LocalPlayer}");
                continue;
            }

            if (!tracked.IsDisconnected && presence.IsDisconnected)
            {
                tracked.IsDisconnected = true;
                tracked.DisconnectedAt = now;
                Log($"[{sceneName}] 아바타 끊김→보존 {id} 입력권한={presence.Object.InputAuthority} 남은 유예={presence.RemainingGraceSeconds:0}초");
            }
            else if (tracked.IsDisconnected &&
                     !presence.IsDisconnected &&
                     presence.Object.InputAuthority != PlayerRef.None)
            {
                tracked.IsDisconnected = false;
                rebindCount++;
                Log($"[{sceneName}] 아바타 재연결 {id} → {presence.Object.InputAuthority} ({now - tracked.DisconnectedAt:0.0}초 만에)");
            }
        }

        removedAvatarIds.Clear();
        foreach (KeyValuePair<NetworkId, TrackedAvatar> entry in trackedAvatars)
        {
            if (!seenAvatarIds.Contains(entry.Key))
            {
                removedAvatarIds.Add(entry.Key);
            }
        }

        foreach (NetworkId id in removedAvatarIds)
        {
            TrackedAvatar tracked = trackedAvatars[id];
            trackedAvatars.Remove(id);
            if (tracked.IsDisconnected)
            {
                expiredCount++;
                lastExpireSeconds = now - tracked.DisconnectedAt;
                Log($"[{sceneName}] 끊긴 아바타 정리됨 {id} (끊긴 뒤 {lastExpireSeconds:0.0}초)");
            }
            else
            {
                Log($"[{sceneName}] 아바타 사라짐 {id}");
            }
        }
    }

    // ---------------- Client ----------------

    private async Task RunClientAsync()
    {
        if (!await JoinWithRetryAsync(120f))
        {
            Fail("방에 참가하지 못했습니다");
            return;
        }

        Log("CLIENT_JOINED");
        if (!await DisconnectAndVerifyRebindAsync("CLIENT_LOBBY"))
        {
            return;
        }

        if (!await WaitUntilAsync(
                () => SceneManager.GetActiveScene().name == "InGame" &&
                      !sceneFlow.IsLoading &&
                      TryFindLocalAvatar(out _),
                180f))
        {
            Fail("InGame 진입 또는 내 아바타 대기 시간 초과");
            return;
        }

        Log("CLIENT_INGAME");
        await DelayAsync(5f);
        if (!await DisconnectAndVerifyRebindAsync("CLIENT_INGAME"))
        {
            return;
        }

        await DelayAsync(5f);
        // 마지막에는 끊은 뒤 돌아오지 않고 종료해, Host가 유예 만료 정리를 확인하게 합니다.
        // 자동 재접속 첫 시도가 2초 뒤라 그 전에 종료합니다.
        Log("CLIENT_FINAL_DISCONNECT: 끊고 돌아오지 않습니다");
        SimulateConnectionLoss();
        await DelayAsync(0.5f);
    }

    private async Task<bool> DisconnectAndVerifyRebindAsync(string label)
    {
        if (!await WaitUntilAsync(() => TryFindLocalAvatar(out _), 90f))
        {
            Fail($"{label}: 내 아바타를 찾지 못했습니다");
            return false;
        }

        // 스폰 직후 로드아웃 복원 등이 끝나도록 잠시 기다립니다.
        await DelayAsync(5f);
        if (!TryFindLocalAvatar(out PlayerConnectionPresence before))
        {
            Fail($"{label}: 끊기 직전에 내 아바타가 사라졌습니다");
            return false;
        }

        NetworkId avatarId = before.Object.Id;
        NetworkId backpackId = GetBackpackId(before);
        Vector3 position = before.transform.position;
        float yaw = before.transform.eulerAngles.y;
        Log($"{label}: 끊기 전 아바타 {avatarId} 가방 {backpackId} 위치 {position} 방향 {yaw:0.0}");

        SimulateConnectionLoss();
        if (!await WaitUntilAsync(() => coordinator.CurrentRuntime == null, 30f))
        {
            Fail($"{label}: 끊김 흉내 뒤 세션이 끝나지 않았습니다");
            return false;
        }

        Log($"{label}: 세션 종료됨, 자동 재접속을 기다립니다");
        float startedAt = Time.realtimeSinceStartup;
        if (!await WaitUntilAsync(
                () => coordinator.State == SessionLifecycleState.Active &&
                      !sceneFlow.IsLoading &&
                      TryFindLocalAvatar(out _),
                120f))
        {
            Fail($"{label}: 자동 재접속 또는 아바타 되찾기에 실패했습니다");
            return false;
        }

        TryFindLocalAvatar(out PlayerConnectionPresence after);
        Log($"{label}: 재접속까지 {Time.realtimeSinceStartup - startedAt:0.0}초, 첫 프레임 위치 {after.transform.position}");

        // 새 Runner에서 아바타가 처음 보인 프레임에는 네트워크 위치가 아직 적용되지 않았을 수 있어, 잠시 뒤 다시 잽니다.
        await DelayAsync(2f);
        if (!TryFindLocalAvatar(out after))
        {
            Fail($"{label}: 재접속 직후 내 아바타가 다시 사라졌습니다");
            return false;
        }

        NetworkId afterBackpackId = GetBackpackId(after);
        float distance = Vector3.Distance(position, after.transform.position);
        float yawDelta = Mathf.Abs(Mathf.DeltaAngle(yaw, after.transform.eulerAngles.y));
        Log($"{label}: 2초 뒤 아바타 {after.Object.Id} 가방 {afterBackpackId} 위치 {after.transform.position} (차이 {distance:0.00}m) 방향 차이 {yawDelta:0.0}도");
        if (distance > 1.5f)
        {
            Fail($"{label}: 재접속 뒤 아바타 위치가 끊긴 자리와 다릅니다 ({distance:0.00}m)");
        }

        if (after.Object.Id != avatarId)
        {
            Fail($"{label}: 다른 아바타를 받았습니다 ({avatarId} → {after.Object.Id})");
            return false;
        }

        if (afterBackpackId != backpackId)
        {
            Fail($"{label}: 가방이 바뀌었습니다 ({backpackId} → {afterBackpackId})");
            return false;
        }

        Pass($"{label}_REBIND: 같은 아바타와 같은 가방으로 돌아왔습니다");
        return true;
    }

    // ---------------- Intruder ----------------

    private async Task RunIntruderAsync()
    {
        if (!await WaitUntilAsync(() => ReadSignal() == "INGAME", 360f))
        {
            Fail("Host의 INGAME 신호를 받지 못했습니다");
            return;
        }

        await DelayAsync(3f);
        SessionStartResult result = await lobbyEntry.JoinPublicAsync(roomName, string.Empty);
        if (result.IsSuccess)
        {
            Fail("INTRUDER: 매치 중인데 처음 보는 플레이어가 들어갔습니다");
            await coordinator.LeaveSessionAsync();
            return;
        }

        Pass($"INTRUDER_REFUSED: 매치 중 처음 보는 플레이어를 거절했습니다 ({result.FailureReason})");
    }

    // ---------------- 호스트 승계 ----------------

    /// <summary>
    /// 원래 Host: 방을 만들고 Client가 들어오면 공동 자금을 바꾼 뒤 스냅샷을 올리고 떠납니다.
    /// -reconnectAutoTestInGame 이 있으면 InGame으로 넘어간 뒤 떠납니다. -reconnectAutoTestKill 이 있으면 정상 종료 대신 프로세스를 바로 끝냅니다.
    /// </summary>
    private async Task RunMigrationHostAsync()
    {
        SessionStartResult created = await lobbyEntry.CreatePublicAsync(roomName, string.Empty);
        if (!created.IsSuccess)
        {
            Fail($"방 생성 실패: {created.ErrorMessage} ({created.FailureReason})");
            return;
        }

        Log("MHOST_READY");
        if (!await WaitUntilAsync(
                () => FindObjectsByType<PlayerConnectionPresence>(FindObjectsSortMode.None).Length >= 2,
                120f))
        {
            Fail("Client 아바타가 나타나지 않았습니다");
            return;
        }

        await DelayAsync(3f);
        if (HasArgument("-reconnectAutoTestInGame"))
        {
            coordinator.TrySetMatchInProgress(true);
            if (!await sceneFlow.LoadNetworkInGameAsync() ||
                !await WaitUntilAsync(
                    () => SceneManager.GetActiveScene().name == "InGame" &&
                          !sceneFlow.IsLoading &&
                          FindObjectsByType<PlayerConnectionPresence>(FindObjectsSortMode.None).Length >= 2,
                    120f))
            {
                Fail("InGame으로 넘어가지 못했습니다");
                return;
            }

            // 저택 생성과 Client의 NavMesh 미리 굽기가 끝날 시간을 둡니다.
            await DelayAsync(12f);
        }

        LobbySessionState state = FindAnyObjectByType<LobbySessionState>();
        if (state == null || !state.TryAddFunds(777))
        {
            Fail("공동 자금을 바꾸지 못했습니다");
            return;
        }

        Log($"MHOST_FUNDS {state.PartyFunds}");
        NetworkRunner runner = coordinator.CurrentRuntime?.Runner;
        bool isPushed = runner != null && await runner.PushHostMigrationSnapshot();
        Log($"MHOST_SNAPSHOT {(isPushed ? "성공" : "실패")} Tick {runner?.Tick}");
        await DelayAsync(1f);
        if (HasArgument("-reconnectAutoTestRejoin"))
        {
            // 원래 Host가 연결이 끊긴 것처럼 내려간 뒤, 남은 Client가 승계한 세션에 자동 재접속으로 돌아와 자기 아바타를 되찾는지 봅니다.
            if (!TryFindLocalAvatar(out PlayerConnectionPresence myAvatar))
            {
                Fail("떠나기 전 내 아바타를 찾지 못했습니다");
                return;
            }

            NetworkId myAvatarId = myAvatar.Object.Id;
            Log($"MHOST_DROP: 연결 끊김을 흉내 냅니다 (내 아바타 {myAvatarId})");
            SimulateConnectionLoss();
            if (!await WaitUntilAsync(() => coordinator.CurrentRuntime == null, 30f) ||
                !await WaitUntilAsync(
                    () => coordinator.State == SessionLifecycleState.Active &&
                          coordinator.CurrentRuntime?.Runner != null &&
                          coordinator.CurrentRuntime.Runner.IsClient &&
                          !sceneFlow.IsLoading &&
                          TryFindLocalAvatar(out _),
                    120f))
            {
                Fail("원래 Host가 승계된 세션에 Client로 다시 참가하지 못했습니다");
                return;
            }

            TryFindLocalAvatar(out PlayerConnectionPresence rejoinedAvatar);
            if (rejoinedAvatar.Object.Id != myAvatarId || rejoinedAvatar.Key != PlayerIdentity.Local)
            {
                Fail($"원래 Host가 다른 아바타를 받았습니다 ({myAvatarId} → {rejoinedAvatar.Object.Id})");
                return;
            }

            Pass($"MHOST_REJOINED: 원래 Host가 Client로 돌아와 자기 아바타 {myAvatarId}를 되찾았습니다");
            await DelayAsync(5f);
            return;
        }

        if (HasArgument("-reconnectAutoTestKill"))
        {
            Log("MHOST_KILL: 정리 없이 프로세스를 끝냅니다");
            Pass("MHOST_DONE");
            Log("RESULT PASS");
            System.Diagnostics.Process.GetCurrentProcess().Kill();
            return;
        }

        Log("MHOST_LEAVING: 정상 종료로 떠납니다");
        Pass("MHOST_DONE");
    }

    /// <summary>
    /// Client: 원래 Host가 떠나면 이 피어가 새 Host가 되어 같은 세션을 이어 가는지 확인합니다.
    /// 자금·내 아바타(키·위치·가방)·떠난 Host 아바타의 보존과 유예 만료 정리를 봅니다.
    /// </summary>
    private async Task RunMigrationClientAsync()
    {
        bool isInGameScenario = HasArgument("-reconnectAutoTestInGame");
        if (!await JoinWithRetryAsync(120f))
        {
            Fail("방에 참가하지 못했습니다");
            return;
        }

        int fundsAtStart = -1;
        float clockAtStart = -1f;
        float migrationStartedAt = -1f;
        bool? migrationResult = null;
        int ticksBefore = 0;
        Vector3 positionBefore = default;
        string sceneBefore = string.Empty;
        coordinator.HostMigrationStarted += () =>
        {
            migrationStartedAt = Time.realtimeSinceStartup;
            LobbySessionState state = FindAnyObjectByType<LobbySessionState>();
            fundsAtStart = state != null ? state.PartyFunds : -1;
            NetworkRunner oldRunner = coordinator.CurrentRuntime?.Runner;
            ticksBefore = oldRunner != null ? (int)oldRunner.Tick : 0;
            if (TryFindLocalAvatar(out PlayerConnectionPresence avatar))
            {
                positionBefore = avatar.transform.position;
            }

            sceneBefore = SceneManager.GetActiveScene().name;
            InGameClockState clockBefore = FindAnyObjectByType<InGameClockState>();
            clockAtStart = clockBefore != null ? clockBefore.ElapsedSeconds : -1f;
            Log($"승계 시작 감지: 자금 {fundsAtStart}, Tick {ticksBefore}, 위치 {positionBefore}, 씬 {sceneBefore}, {DescribeInGameWorld()}");
            Log($"승계 전 NetworkObject: {DescribeRegistration()}");
        };
        coordinator.HostMigrationFinished += isMigrated => migrationResult = isMigrated;

        if (!await WaitUntilAsync(() => TryFindLocalAvatar(out _), 90f))
        {
            Fail("내 아바타를 찾지 못했습니다");
            return;
        }

        Log($"MCLIENT_JOINED (시나리오 {(isInGameScenario ? "InGame" : "Lobby")})");
        if (!await WaitUntilAsync(() => migrationResult.HasValue, 240f))
        {
            Fail("호스트 승계가 시작·완료되지 않았습니다");
            return;
        }

        float migrationSeconds = Time.realtimeSinceStartup - migrationStartedAt;
        if (migrationResult != true)
        {
            Fail("호스트 승계가 실패로 끝났습니다");
            return;
        }

        NetworkRunner runner = coordinator.CurrentRuntime?.Runner;
        Log($"승계 완료: {migrationSeconds:0.0}초, 새 역할 IsServer={runner?.IsServer}, Tick {runner?.Tick} (이전 {ticksBefore}), 씬 {SceneManager.GetActiveScene().name} (이전 {sceneBefore})");
        if (runner == null || !runner.IsServer)
        {
            Fail("두 명뿐인데 이 피어가 새 Host가 되지 않았습니다");
            return;
        }

        if (!await WaitUntilAsync(() => TryFindLocalAvatar(out _), 30f))
        {
            Fail("승계 뒤 내 아바타를 되찾지 못했습니다");
            return;
        }

        await DelayAsync(2f);
        TryFindLocalAvatar(out PlayerConnectionPresence mine);
        float distance = Vector3.Distance(positionBefore, mine.transform.position);
        LobbySessionState restoredState = FindAnyObjectByType<LobbySessionState>();
        int fundsAfter = restoredState != null ? restoredState.PartyFunds : -1;
        Log($"승계 뒤 내 아바타 {mine.Object.Id} key={ShortKey(mine.Key)} 가방 {GetBackpackId(mine)} 위치 차이 {distance:0.00}m, 자금 {fundsAfter} (이전 {fundsAtStart})");

        if (mine.Key != PlayerIdentity.Local)
        {
            Fail("내 키가 아닌 아바타를 받았습니다");
        }
        else if (distance > 1.5f)
        {
            Fail($"승계 뒤 내 아바타 위치가 달라졌습니다 ({distance:0.00}m)");
        }
        else if (GetBackpackId(mine) == default)
        {
            Fail("승계 뒤 내 가방이 없습니다");
        }
        else
        {
            Pass("MCLIENT_OWN_AVATAR: 새 Host가 자기 아바타·가방·위치를 그대로 이어받았습니다");
        }

        if (fundsAfter != fundsAtStart || fundsAtStart < 0)
        {
            Fail($"공동 자금이 이어지지 않았습니다 ({fundsAtStart} → {fundsAfter})");
        }
        else
        {
            Pass($"MCLIENT_FUNDS: 공동 자금 {fundsAfter} 유지");
        }

        // 떠난 이전 Host의 아바타는 유예 상태로 남아야 합니다.
        PlayerConnectionPresence oldHostAvatar = null;
        foreach (PlayerConnectionPresence presence in FindObjectsByType<PlayerConnectionPresence>(FindObjectsSortMode.None))
        {
            if (presence.Key != PlayerIdentity.Local)
            {
                oldHostAvatar = presence;
            }
        }

        if (oldHostAvatar == null || !oldHostAvatar.IsDisconnected)
        {
            Fail("떠난 이전 Host의 아바타가 유예 상태로 남아 있지 않습니다");
            return;
        }

        Pass($"MCLIENT_OLD_HOST_HELD: 떠난 Host 아바타 {oldHostAvatar.Object.Id}를 유예 상태로 보존 중 (남은 {oldHostAvatar.RemainingGraceSeconds:0}초)");
        // 씬에 배치된 NetworkObject(탈출 차량, InGame 시계 등)가 승계 뒤에도 Runner에 남아 있어야 합니다.
        await DelayAsync(3f);
        Log($"승계 뒤 NetworkObject: {DescribeRegistration()}");
        VehicleBoardingState vehicle = FindAnyObjectByType<VehicleBoardingState>();
        if (vehicle == null || vehicle.Object == null || !vehicle.Object.IsValid)
        {
            Fail("승계 뒤 씬의 탈출 차량(씬 NetworkObject)이 사라졌습니다");
        }
        else
        {
            Pass("MCLIENT_SCENE_OBJECTS: 씬에 배치된 차량이 승계 뒤에도 남아 있습니다");
        }

        if (isInGameScenario)
        {
            Log($"승계 직후 InGame: {DescribeInGameWorld()}");
            InGameClockState clock = FindAnyObjectByType<InGameClockState>();
            if (clock == null || clock.Object == null || !clock.Object.IsValid)
            {
                Fail("승계 뒤 InGame 시계(씬 NetworkObject)가 사라졌습니다");
            }
            else if (clock.ElapsedSeconds < clockAtStart - 3f)
            {
                Fail($"승계 뒤 InGame 시계가 초기화됐습니다 ({clockAtStart:0.0} → {clock.ElapsedSeconds:0.0})");
            }
            else
            {
                Pass($"MCLIENT_CLOCK: InGame 시계가 이어집니다 ({clockAtStart:0.0} → {clock.ElapsedSeconds:0.0}초)");
            }

            await DelayAsync(5f);
            Log($"5초 뒤 InGame: {DescribeInGameWorld()}");
        }

        NetworkId oldHostAvatarId = oldHostAvatar.Object.Id;
        if (HasArgument("-reconnectAutoTestRejoin"))
        {
            if (!await WaitUntilAsync(
                    () => oldHostAvatar != null &&
                          oldHostAvatar.Object != null &&
                          oldHostAvatar.Object.IsValid &&
                          !oldHostAvatar.IsDisconnected &&
                          oldHostAvatar.Object.InputAuthority != PlayerRef.None,
                    90f))
            {
                Fail("원래 Host가 돌아와도 보존한 아바타를 돌려주지 못했습니다");
                return;
            }

            Pass($"MCLIENT_OLD_HOST_REJOINED: 돌아온 원래 Host에게 아바타 {oldHostAvatarId}를 돌려줬습니다 (→ {oldHostAvatar.Object.InputAuthority})");
            await DelayAsync(8f);
            return;
        }

        if (!await WaitUntilAsync(
                () => oldHostAvatar == null || oldHostAvatar.Object == null || !oldHostAvatar.Object.IsValid,
                SessionRules.DisconnectGraceSeconds + 30f))
        {
            Fail("떠난 Host 아바타가 유예 뒤 정리되지 않았습니다");
            return;
        }

        Pass($"MCLIENT_OLD_HOST_EXPIRED: 떠난 Host 아바타 {oldHostAvatarId}를 유예 뒤 정리했습니다");
    }

    // ---------------- 공용 ----------------

    private async Task<bool> WaitForServicesAsync()
    {
        bool isReady = await WaitUntilAsync(() =>
        {
            coordinator ??= FindAnyObjectByType<SessionCoordinator>();
            sceneFlow ??= FindAnyObjectByType<SceneFlowManager>();
            return coordinator != null &&
                   sceneFlow != null &&
                   coordinator.State == SessionLifecycleState.Idle &&
                   !sceneFlow.IsLoading &&
                   SceneManager.GetActiveScene().name == "MainMenu";
        }, 90f);
        if (!isReady)
        {
            return false;
        }

        lobbyEntry = new LobbyEntryService(coordinator.ConnectionService, coordinator, sceneFlow);
        return true;
    }

    private async Task<bool> JoinWithRetryAsync(float timeoutSeconds)
    {
        float deadline = Time.realtimeSinceStartup + timeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            SessionStartResult result = await lobbyEntry.JoinPublicAsync(roomName, string.Empty);
            if (result.IsSuccess)
            {
                return true;
            }

            Log($"참가 재시도 대기: {result.ErrorMessage} ({result.FailureReason})");
            await DelayAsync(3f);
        }

        return false;
    }

    private bool TryFindLocalAvatar(out PlayerConnectionPresence avatar)
    {
        avatar = null;
        NetworkRunner runner = coordinator.CurrentRuntime?.Runner;
        if (runner == null || !runner.IsRunning || runner.LocalPlayer == PlayerRef.None)
        {
            return false;
        }

        foreach (PlayerConnectionPresence presence in
                 FindObjectsByType<PlayerConnectionPresence>(FindObjectsSortMode.None))
        {
            if (presence.Object != null &&
                presence.Object.IsValid &&
                presence.Object.Runner == runner &&
                presence.Object.InputAuthority == runner.LocalPlayer)
            {
                avatar = presence;
                return true;
            }
        }

        return false;
    }

    private void SimulateConnectionLoss()
    {
        NetworkRunner runner = coordinator.CurrentRuntime?.Runner;
        if (runner != null && runner.IsRunning)
        {
            Log("끊김 흉내: Runner를 ConnectionTimeout 사유로 종료합니다");
            _ = runner.Shutdown(true, ShutdownReason.ConnectionTimeout);
        }
    }

    /// <summary>
    /// 지금 씬의 NetworkObject 중 Runner에 붙은 것과 아닌 것의 수, 그리고 붙지 않은 것의 이름(종류별 개수, 활성 여부)을 요약합니다.
    /// 승계 전후를 비교해 중첩 오브젝트가 새 Runner에 붙지 않았는지 봅니다.
    /// </summary>
    private static string DescribeRegistration()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        int registered = 0;
        int detached = 0;
        int detachedActive = 0;
        Dictionary<string, int> detachedNames = new();
        foreach (NetworkObject networkObject in FindObjectsByType<NetworkObject>(
                     FindObjectsInactive.Include,
                     FindObjectsSortMode.None))
        {
            if (networkObject.gameObject.scene != activeScene)
            {
                continue;
            }

            if (networkObject.IsValid)
            {
                registered++;
                continue;
            }

            detached++;
            if (networkObject.gameObject.activeInHierarchy)
            {
                detachedActive++;
            }

            Transform root = networkObject.transform.root;
            string name = $"{root.name}/{networkObject.name}";
            detachedNames[name] = detachedNames.TryGetValue(name, out int count) ? count + 1 : 1;
        }

        List<string> samples = new();
        foreach (KeyValuePair<string, int> entry in detachedNames)
        {
            samples.Add($"{entry.Key}×{entry.Value}");
            if (samples.Count >= 8)
            {
                break;
            }
        }

        return $"붙음 {registered}, 안 붙음 {detached}(활성 {detachedActive}) 예: {string.Join(", ", samples)}";
    }

    /// <summary>
    /// InGame 월드 상태 요약입니다. 승계 전후를 비교해 중복 생성이나 초기화가 없는지 봅니다.
    /// </summary>
    private static string DescribeInGameWorld()
    {
        InGameClockState clock = FindAnyObjectByType<InGameClockState>();
        InGameMatchState match = FindAnyObjectByType<InGameMatchState>();
        int skeletons = FindObjectsByType<SkeletonMonsterAI>(FindObjectsSortMode.None).Length;
        int monsters = FindObjectsByType<MonsterAIBase>(FindObjectsSortMode.None).Length;
        int rooms = FindObjectsByType<MansionRoom>(FindObjectsSortMode.None).Length;
        int items = FindObjectsByType<InventoryItem>(FindObjectsSortMode.None).Length;
        int movingMonsters = 0;
        foreach (UnityEngine.AI.NavMeshAgent agent in FindObjectsByType<UnityEngine.AI.NavMeshAgent>(FindObjectsSortMode.None))
        {
            if (agent.enabled && agent.isOnNavMesh)
            {
                movingMonsters++;
            }
        }

        bool isClockValid = clock != null && clock.Object != null && clock.Object.IsValid;
        bool isMatchValid = match != null && match.Object != null && match.Object.IsValid;
        return $"방 {rooms}개, 몬스터 {monsters}(스켈레톤 {skeletons}), NavMesh 위 에이전트 {movingMonsters}, 아이템 {items}개, " +
               $"시계 {(isClockValid ? clock.ElapsedSeconds.ToString("0.0") : "-")}초, 결과 {(isMatchValid ? match.CurrentResult.ToString() : "-")}";
    }

    private static NetworkId GetBackpackId(PlayerConnectionPresence avatar)
    {
        return avatar.TryGetComponent(out PlayerBackpack backpack) &&
               backpack.EquippedBackpackObject != null
            ? backpack.EquippedBackpackObject.Id
            : default;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, float timeoutSeconds)
    {
        float deadline = Time.realtimeSinceStartup + timeoutSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Yield();
        }

        return condition();
    }

    private static async Task DelayAsync(float seconds)
    {
        float until = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < until)
        {
            await Task.Yield();
        }
    }

    private string SignalPath => Path.Combine(signalDirectory, roomName + ".phase");

    private void WriteSignal(string phase)
    {
        Directory.CreateDirectory(signalDirectory);
        File.WriteAllText(SignalPath, phase);
    }

    private string ReadSignal()
    {
        try
        {
            return File.Exists(SignalPath) ? File.ReadAllText(SignalPath).Trim() : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private void TryDeleteSignal()
    {
        try
        {
            if (File.Exists(SignalPath))
            {
                File.Delete(SignalPath);
            }
        }
        catch (IOException)
        {
        }
    }

    private static string ShortKey(PlayerKey key)
    {
        return key.IsValid ? key.ToString().Substring(0, 8) : "(없음)";
    }

    private void Pass(string message) => Log($"PASS {message}");

    private void Fail(string message)
    {
        failureCount++;
        Debug.LogError($"{Tag} FAIL [{role}] {message}");
    }

    private void Log(string message) => Debug.Log($"{Tag} [{role}] {message}");

    private void Finish()
    {
        if (isFinished)
        {
            return;
        }

        isFinished = true;
        Log(failureCount == 0 ? "RESULT PASS" : $"RESULT FAIL ({failureCount}건)");
#if !UNITY_EDITOR
        Application.Quit(failureCount == 0 ? 0 : 1);
#endif
    }

    private static bool HasArgument(string name)
    {
        foreach (string argument in Environment.GetCommandLineArgs())
        {
            if (string.Equals(argument, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetArgument(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return arguments[index + 1];
            }
        }

        return null;
    }
}
#endif

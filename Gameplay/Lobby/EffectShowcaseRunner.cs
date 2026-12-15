using System;
using System.Collections;
using System.Collections.Generic;
using Fusion;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// [테스트 씬 전용] F6을 누르면 이펙트가 붙은 상황을 차례로 일으키고, 시연 카메라가 단계마다 그 대상을 비춥니다.
/// 파티클을 직접 터뜨리지 않고 문 파손, 기사 사망, 배송 상자 개봉을
/// 실제 게임 경로로 실행하므로 연출 연결까지 함께 확인됩니다.
/// 시연 동안에는 플레이어 카메라 대신 씬의 시연 카메라(CinemachineBrain)가 화면을 그리고, 플레이어 입력은 관전 모드로 잠급니다.
/// 권한이 필요한 동작이라 State Authority(호스트)에서만 실행되고, 결과는 평소처럼 모든 클라이언트에 보입니다.
/// 실제 게임에서 이 사건들은 네트워크 틱 안에서 일어나므로, 시연 중에는 Runner에 전역 동작으로 등록해
/// 각 사건을 다음 FixedUpdateNetwork에서 실행합니다. 틱 밖에서 바꾼 Transform은 NetworkTransform이 되돌립니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class EffectShowcaseRunner : SimulationBehaviour
{
    private const float AnnounceSeconds = 1f;
    private const float SettleSeconds = 2.5f;

    private static readonly Dictionary<LobbyProductId, int> DemoCart = new()
    {
        { LobbyProductId.Flashlight, 2 },
        { LobbyProductId.BaseballBat, 2 }
    };

    [Header("카메라")]
    [Tooltip("로컬 플레이어의 카메라와 입력 모드를 얻을 매니저입니다.")]
    [SerializeField] private LocalPlayerManager localPlayerManager;
    [Tooltip("시연 동안 화면을 그릴 카메라입니다. CinemachineBrain과 AudioListener를 함께 두고, 평소에는 꺼 둡니다.")]
    [SerializeField] private Camera showcaseCamera;
    [Tooltip("시연 시작과 끝에 플레이어 시점으로 옮겨 두어 플레이어 시점과 이어지게 블렌드할 샷입니다.")]
    [SerializeField] private CinemachineCamera playerViewShot;
    [Tooltip("단계 순서대로 대상을 비출 샷입니다: 문 파손, 기사, 배송 상자.")]
    [SerializeField] private CinemachineCamera[] shots = Array.Empty<CinemachineCamera>();

    [Header("문")]
    [Tooltip("부숴서 문짝이 바닥에 닿을 때의 먼지를 보여 줄 문입니다.")]
    [SerializeField] private BreakableDoor breakDoor;

    [Header("몬스터")]
    [SerializeField] private NetworkHealth knight;

    [Header("배송 상자")]
    [Tooltip("배송 상자를 생성해 바로 열어 보일 자리입니다.")]
    [SerializeField] private Transform deliveryBoxPoint;

    private string message = "F6: 이펙트 시연 시작";
    private bool isRunning;
    private GUIStyle messageStyle;

    // 시연 동안 빌려 쓴 플레이어 화면과 입력 모드입니다. 끝나거나 비활성화될 때 되돌립니다.
    private bool isPlayerViewBorrowed;
    private LocalPlayerContext borrowedContext;
    private Camera borrowedPlayerCamera;
    private AudioListener borrowedPlayerListener;
    private int inputModeToken;
    private CinemachineBrain brain;

    // 시연 동안 등록한 Runner와, 다음 틱에 실행할 사건입니다.
    private NetworkRunner tickRunner;
    private Action pendingTickAction;

    private void Awake()
    {
        brain = showcaseCamera.GetComponent<CinemachineBrain>();
        showcaseCamera.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        ReturnPlayerView();
        UnregisterFromRunner();
    }

    public override void FixedUpdateNetwork()
    {
        if (pendingTickAction == null)
        {
            return;
        }

        Action action = pendingTickAction;
        pendingTickAction = null;
        action();
    }

    private void Update()
    {
        if (isRunning ||
            Keyboard.current == null ||
            !Keyboard.current.f6Key.wasPressedThisFrame)
        {
            return;
        }

        if (breakDoor == null ||
            breakDoor.Object == null ||
            !breakDoor.Object.IsValid ||
            !breakDoor.HasStateAuthority)
        {
            message = "이펙트 시연은 호스트만 시작할 수 있습니다";
            return;
        }

        if (localPlayerManager == null ||
            !localPlayerManager.TryGetContext(out LocalPlayerContext context) ||
            context.Camera.RenderCamera == null)
        {
            message = "플레이어가 아직 준비되지 않았습니다";
            return;
        }

        isRunning = true;
        tickRunner = breakDoor.Runner;
        tickRunner.AddGlobal(this);
        StartCoroutine(Run(context));
    }

    private IEnumerator Run(LocalPlayerContext context)
    {
        // 문짝이 쓰러지는 방향의 기준이 되는 관람 위치입니다.
        Vector3 viewer = transform.position;

        BorrowPlayerView(context);

        yield return Show(0, "1/3 문 파손 — 문짝이 바닥에 닿을 때 테두리 먼지");
        yield return InTick(() => breakDoor.TryApplyKick(9999, viewer));
        yield return new WaitForSeconds(SettleSeconds + 1f);

        yield return Show(1, "2/3 기사 사망 — 몸이 바닥에 부딪힐 때 먼지");
        yield return InTick(() => Kill(knight));
        yield return new WaitForSeconds(SettleSeconds + 1.5f);

        yield return Show(2, "3/3 배송 상자 개봉 — 종이 조각과 튀어나오는 상품");
        yield return OpenDeliveryBox();
        yield return new WaitForSeconds(SettleSeconds + 1.5f);

        // 플레이어 시점으로 블렌드해 돌아온 뒤 플레이어 카메라에 화면을 넘깁니다.
        MatchPlayerView();
        playerViewShot.Prioritize();
        yield return WaitForBlend();
        ReturnPlayerView();
        UnregisterFromRunner();

        message = "끝. 직접 확인: 무기를 들고 무기 테이블 옆 벽을 치면 잔상과 타격 이펙트 (다시 보려면 Play를 다시 시작)";
    }

    /// <summary>
    /// 플레이어 화면을 시연 카메라로 바꾸고 이동·조작을 관전 모드로 잠급니다.
    /// 시연 카메라는 플레이어 시점에서 출발해 첫 대상으로 블렌드합니다.
    /// </summary>
    private void BorrowPlayerView(LocalPlayerContext context)
    {
        isPlayerViewBorrowed = true;
        borrowedContext = context;
        borrowedPlayerCamera = context.Camera.RenderCamera;
        borrowedPlayerListener = borrowedPlayerCamera.GetComponent<AudioListener>();
        inputModeToken = context.InputModes.PushMode(LocalInputMode.Spectator);

        MatchPlayerView();
        playerViewShot.Prioritize();
        showcaseCamera.fieldOfView = borrowedPlayerCamera.fieldOfView;
        showcaseCamera.gameObject.SetActive(true);
        borrowedPlayerCamera.enabled = false;
        if (borrowedPlayerListener != null)
        {
            borrowedPlayerListener.enabled = false;
        }
    }

    private void ReturnPlayerView()
    {
        if (!isPlayerViewBorrowed)
        {
            return;
        }

        if (borrowedPlayerCamera != null)
        {
            borrowedPlayerCamera.enabled = true;
        }

        if (borrowedPlayerListener != null)
        {
            borrowedPlayerListener.enabled = true;
        }

        if (showcaseCamera != null)
        {
            showcaseCamera.gameObject.SetActive(false);
        }

        borrowedContext.InputModes.PopMode(inputModeToken);
        isPlayerViewBorrowed = false;
        borrowedContext = default;
        borrowedPlayerCamera = null;
        borrowedPlayerListener = null;
        inputModeToken = 0;
    }

    private void MatchPlayerView()
    {
        Transform view = borrowedPlayerCamera.transform;
        playerViewShot.transform.SetPositionAndRotation(view.position, view.rotation);
        playerViewShot.Lens.FieldOfView = borrowedPlayerCamera.fieldOfView;
    }

    private IEnumerator Show(int shotIndex, string text)
    {
        message = text;
        if (shotIndex < shots.Length && shots[shotIndex] != null)
        {
            shots[shotIndex].Prioritize();
            yield return WaitForBlend();
        }

        yield return new WaitForSeconds(AnnounceSeconds);
    }

    private IEnumerator WaitForBlend()
    {
        // 우선순위 변경은 다음 Brain 갱신에서 반영되므로 한 프레임 기다린 뒤 블렌드를 확인합니다.
        yield return null;
        while (brain != null && brain.IsBlending)
        {
            yield return null;
        }
    }

    private IEnumerator OpenDeliveryBox()
    {
        NetworkRunner runner = breakDoor.Runner;
        LobbyMarketGateway market =
            runner.TryGetComponent(out SessionRunnerContext context)
                ? context.LobbySession.Market as LobbyMarketGateway
                : null;
        if (market == null ||
            deliveryBoxPoint == null ||
            !LobbyCartCodec.TryEncode(DemoCart, out ulong packedCart))
        {
            message = "3/3 로비 세션의 마켓을 찾지 못해 건너뜁니다";
            yield break;
        }

        Vector3 position = deliveryBoxPoint.position;
        Quaternion rotation = deliveryBoxPoint.rotation;
        NetworkObject box = null;
        yield return InTick(() => box = runner.Spawn(
            market.Settings.DeliveryBoxPrefab,
            position,
            rotation,
            PlayerRef.None,
            (_, spawned) =>
            {
                if (spawned.TryGetComponent(out DeliveryBox deliveryBox))
                {
                    deliveryBox.InitializeContents(packedCart);
                }
            }));
        yield return new WaitForSeconds(1.5f);

        if (box != null && box.TryGetComponent(out DeliveryBox spawnedBox))
        {
            yield return InTick(() => market.TryOpenDeliveryBox(spawnedBox));
        }
    }

    /// <summary>
    /// 사건을 다음 네트워크 틱(FixedUpdateNetwork)에서 실행하고, 실행될 때까지 기다립니다.
    /// </summary>
    private IEnumerator InTick(Action action)
    {
        pendingTickAction = action;
        while (pendingTickAction != null)
        {
            yield return null;
        }
    }

    private void UnregisterFromRunner()
    {
        if (tickRunner != null)
        {
            tickRunner.RemoveGlobal(this);
            tickRunner = null;
        }

        pendingTickAction = null;
    }

    private static void Kill(NetworkHealth health)
    {
        if (health != null && health.IsAlive)
        {
            health.TryKill();
        }
    }

    private void OnGUI()
    {
        messageStyle ??= new GUIStyle(GUI.skin.box)
        {
            fontSize = 22,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true
        };
        GUI.Box(
            new Rect(Screen.width * 0.5f - 460f, 24f, 920f, 72f),
            message,
            messageStyle);
    }
}

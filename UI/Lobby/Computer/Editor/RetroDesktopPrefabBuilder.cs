using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 모니터 화면용 World Space Canvas 프리팹(LobbyComputerScreen)을 만듭니다.
/// 레트로 바탕화면(아이콘·창·작업 표시줄·시작 메뉴·메시지 상자)과 구매·의뢰 사이트 페이지를 만들고
/// 각 컴포넌트의 직렬화 필드를 모두 연결합니다. 만든 뒤에는 프리팹을 열어 자유롭게 꾸며도 됩니다.
/// 구매 사이트의 장바구니 패널·상품 카드 배치는 RetroDesktopPrefabBuilder.ShopCart.cs에 있습니다.
/// </summary>
public static partial class RetroDesktopPrefabBuilder
{
    public const string PrefabFolder = "Assets/Prefabs/UI/LobbyComputer";
    public const string PrefabPath = PrefabFolder + "/LobbyComputerScreen.prefab";

    // 모니터 화면 크기(4:3)와 월드 배율입니다. 1024 단위 = 0.512m입니다.
    public const float ScreenWidth = 1024f;
    public const float ScreenHeight = 768f;
    public const float ScreenWorldScale = 0.0005f;

    private const float TaskbarHeight = 40f;

    /// <summary>
    /// ReadMe.txt 창 맨 위 글자에 표시할 목표와 진행 순서입니다. LobbyComputerEnglishConverter도 기존 프리팹을 바꿀 때 같은 문구를 씁니다.
    /// 처음 하는 사람용으로 목표·순서만 둡니다. 상자 열기·탑승·출발, 손에 든 아이템 조작은 HUD 안내가 보여 줍니다.
    /// 그 아래 조작키 키캡 줄과 ESC 안내는 RetroDesktopPrefabBuilder.ReadMe.cs가 만듭니다.
    /// </summary>
    public const string HelpText =
        "<size=24><color=#000080><b>GOAL</b></color></size>  Bring valuables back from the mansion and sell them\n\n" +
        "1. Buy gear on GhostMart\n" +
        "2. Drive to the mansion together\n" +
        "3. Grab valuables and get back to the car\n" +
        "4. Put items in the SELL zone and press the SELL button";

    /// <summary>
    /// 금액 표시 형식입니다. 작업 표시줄·상품 카드가 같은 형식을 씁니다.
    /// </summary>
    public const string MoneyFormat = "${0:N0}";

    // [잔액] 작업 표시줄 잔액 패널의 큰 금액은 $와 숫자가 붙어 보이지 않게 한 칸 띄웁니다. 상점 가격 등은 MoneyFormat 그대로 씁니다.
    public const string BalanceMoneyFormat = "$ {0:N0}";

    private static readonly Color DesktopColor = new(0f, 0.5f, 0.5f, 1f);
    private static readonly Color Navy = new(0f, 0f, 0.5f, 1f);
    private static readonly Color TextBlack = new(0.05f, 0.05f, 0.05f, 1f);
    private static readonly Color TextGray = new(0.35f, 0.35f, 0.35f, 1f);
    private static readonly Color ActiveTitle = new(0.06f, 0.52f, 0.82f, 1f);
    private static readonly Color InactiveTitle = new(0.75f, 0.75f, 0.75f, 1f);

    private static TMP_FontAsset font;
    private static RetroSpriteFactory.RetroSprites sprites;

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "1. 모니터 화면(레트로 바탕화면) 프리팹 만들기")]
    public static void BuildFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) != null &&
            !EditorUtility.DisplayDialog(
                "로비 컴퓨터",
                $"{PrefabPath}가 이미 있습니다. 다시 만들면 프리팹 안에서 고친 내용이 사라집니다. 다시 만들까요?",
                "다시 만들기",
                "취소"))
        {
            return;
        }

        GameObject prefab = Build();
        if (prefab != null)
        {
            EditorGUIUtility.PingObject(prefab);
            Debug.Log($"[LobbyComputer] 모니터 화면 프리팹을 만들었습니다: {PrefabPath}", prefab);
        }
    }

    /// <summary>
    /// 프리팹을 새로 만들어 저장하고 저장된 프리팹 에셋을 돌려줍니다.
    /// </summary>
    public static GameObject Build()
    {
        PrepareResources();
        LobbyComputerEditorUtility.EnsureFolder(PrefabFolder);

        GameObject root = new("LobbyComputerScreen", typeof(RectTransform));
        try
        {
            BuildScreen(root);
            return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// 생성 도우미가 쓰는 폰트와 스프라이트를 준비합니다. 기존 프리팹에 창을 더하는 도구(TreasureHunterAppInstaller)도 먼저 호출합니다.
    /// </summary>
    internal static void PrepareResources()
    {
        font = LobbyComputerEditorUtility.LoadScreenFont();
        sprites = RetroSpriteFactory.EnsureSprites();
    }

    private static void BuildScreen(GameObject root)
    {
        RectTransform rootRect = (RectTransform)root.transform;
        rootRect.sizeDelta = new Vector2(ScreenWidth, ScreenHeight);
        rootRect.localScale = Vector3.one * ScreenWorldScale;
        Canvas canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        GraphicRaycaster raycaster = root.AddComponent<GraphicRaycaster>();
        // 사용하지 않는 동안에는 LobbyComputerTerminal이 클릭 판정을 꺼 둡니다.
        raycaster.enabled = false;

        // 바탕화면 배경이 빈 곳 클릭(아이콘 선택 해제)을 받도록 레이캐스트 대상으로 둡니다.
        RectTransform desktopRect = NewRect("Desktop", rootRect);
        Stretch(desktopRect, 0f, 0f, 0f, 0f);
        AddImage(desktopRect.gameObject, null, DesktopColor);
        RetroDesktop desktop = desktopRect.gameObject.AddComponent<RetroDesktop>();

        RectTransform iconLayer = NewRect("Icons", desktopRect);
        Stretch(iconLayer, 0f, TaskbarHeight, 0f, 0f);
        RectTransform windowLayer = NewRect("Windows", desktopRect);
        Stretch(windowLayer, 0f, TaskbarHeight, 0f, 0f);

        RetroWindow shopWindow = BuildBrowserWindow(
            windowLayer,
            "ShopWindow",
            "GhostMart - Ghost Explorer",
            sprites.IconShop,
            "http://www.ghostmart.com/",
            new Vector2(30f, 10f),
            BuildShopPage);
        RetroWindow helpWindow = BuildHelpWindow(windowLayer);
        RetroWindow treasureWindow = BuildTreasureHunterWindow(windowLayer);
        RetroWindow itemSpawnWindow = BuildItemSpawnWindow(windowLayer);

        RetroDesktopIcon shopIcon = BuildDesktopIcon(iconLayer, "Icon_Shop", "GhostMart", sprites.IconShop, 0, shopWindow);
        RetroDesktopIcon helpIcon = BuildDesktopIcon(iconLayer, "Icon_Help", "ReadMe.txt", sprites.IconHelp, 1, helpWindow);
        RetroDesktopIcon treasureIcon = BuildTreasureHunterIcon(iconLayer, 2, treasureWindow);

        RetroTaskbar taskbar = BuildTaskbar(desktopRect);
        RetroStartMenu startMenu = BuildStartMenu(desktopRect, shopWindow, helpWindow, treasureWindow, itemSpawnWindow);
        RetroMessageBox messageBox = BuildMessageBox(desktopRect);

        LobbyComputerEditorUtility.SetRef(desktop, "windowLayer", windowLayer);
        LobbyComputerEditorUtility.SetRef(desktop, "taskbar", taskbar);
        LobbyComputerEditorUtility.SetRef(desktop, "startMenu", startMenu);
        LobbyComputerEditorUtility.SetRef(desktop, "messageBox", messageBox);
        LobbyComputerEditorUtility.SetRefArray(desktop, "windows", new Object[] { shopWindow, helpWindow, treasureWindow, itemSpawnWindow });
        // [로비 시작 안내] 로비 첫 입장 때 열어 둘 ReadMe 창입니다.
        LobbyComputerEditorUtility.SetRef(desktop, "readMeWindow", helpWindow);
        LobbyComputerEditorUtility.SetRefArray(desktop, "icons", new Object[] { shopIcon, helpIcon, treasureIcon });
    }

    // ---- [의뢰] Treasure Hunter 사이트 ----

    /// <summary>
    /// 시작 메뉴 항목 한 칸의 높이입니다. 기존 프리팹에 항목을 더할 때 구분선과 시스템 종료를 이만큼 내립니다.
    /// </summary>
    internal const float StartMenuItemHeight = 44f;

    /// <summary>
    /// Treasure Hunter 사이트 창(브라우저 + 의뢰 목록 페이지)을 만듭니다. PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static RetroWindow BuildTreasureHunterWindow(RectTransform windowLayer)
    {
        return BuildBrowserWindow(
            windowLayer,
            "TreasureHunterWindow",
            "Treasure Hunter - Ghost Explorer",
            sprites.IconTreasure,
            "http://www.treasurehunter.com/",
            new Vector2(90f, -30f),
            BuildTreasureHunterPage);
    }

    /// <summary>
    /// Treasure Hunter 바탕화면 아이콘을 만듭니다. 이름이 길어 두 줄로 표시합니다.
    /// </summary>
    internal static RetroDesktopIcon BuildTreasureHunterIcon(RectTransform iconLayer, int index, RetroWindow targetWindow)
    {
        RetroDesktopIcon icon = BuildDesktopIcon(iconLayer, "Icon_TreasureHunter", "Treasure Hunter", sprites.IconTreasure, index, targetWindow);
        Transform label = icon.transform.Find("Label");
        Transform highlight = icon.transform.Find("LabelHighlight");
        if (label != null && label.TryGetComponent(out TMP_Text labelText))
        {
            labelText.textWrappingMode = TextWrappingModes.Normal;
            labelText.fontSize = 13f;
            ((RectTransform)label).sizeDelta = new Vector2(92f, 34f);
        }

        if (highlight != null)
        {
            ((RectTransform)highlight).sizeDelta = new Vector2(92f, 34f);
        }

        return icon;
    }

    /// <summary>
    /// Treasure Hunter 시작 메뉴 항목을 index번째 줄에 만듭니다.
    /// </summary>
    internal static Button BuildTreasureHunterMenuItem(RectTransform menu, int index)
    {
        return BuildMenuItem(menu, "Item_TreasureHunter", "Treasure Hunter", sprites.IconTreasure, index);
    }

    internal static Button BuildAddFundsMenuItem(RectTransform menu, int index)
    {
        return BuildMenuItem(menu, "Item_AddFunds", "Add Funds", sprites.IconDebug, index);
    }

    internal static Button BuildSpawnItemMenuItem(RectTransform menu, int index)
    {
        return BuildMenuItem(menu, "Item_SpawnItem", "Spawn Item", sprites.IconDebug, index);
    }

    // Spawn Item 창의 아이템 버튼 격자입니다. 스크롤바를 뺀 목록 폭(약 656)에 버튼 4개가 들어갑니다.
    private const int ItemSpawnColumns = 4;
    private static readonly Vector2 ItemSpawnButtonSize = new(158f, 44f);

    /// <summary>
    /// 시작 메뉴 Spawn Item 창(Spawn All 버튼 + 묶음 제목·아이콘 버튼 격자를 쌓은 세로 스크롤 목록)을 만듭니다.
    /// 묶음 제목·격자·버튼은 비활성 원본으로 두고 ItemSpawnPage가 복제해 채웁니다. PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static RetroWindow BuildItemSpawnWindow(RectTransform windowLayer)
    {
        RetroWindow window = BuildWindowShell(windowLayer, "ItemSpawnWindow", "Spawn Item", sprites.IconDebug, new Vector2(700f, 560f), Vector2.zero, out RectTransform body);
        AddImage(body.gameObject, sprites.Field, Color.white);

        Button spawnAllButton = AddButton(body, "SpawnAllButton", "Spawn All", 14f);
        Place((RectTransform)spawnAllButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(6f, -6f), new Vector2(130f, 28f));

        // 묶음 제목과 그 묶음의 버튼 격자를 위에서부터 번갈아 쌓습니다.
        RectTransform sections = NewRect("Sections", body);
        Stretch(sections, 6f, 6f, 6f, 40f);
        VerticalLayoutGroup layout = sections.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        RectTransform titleRect = NewRect("SectionTitleTemplate", sections);
        TextMeshProUGUI titleTemplate = AddText(titleRect, string.Empty, 15f, Navy, TextAlignmentOptions.BottomLeft, FontStyles.Bold);
        titleRect.gameObject.AddComponent<LayoutElement>().minHeight = 26f;
        titleRect.gameObject.SetActive(false);

        RectTransform gridTemplate = NewRect("SectionGridTemplate", sections);
        GridLayoutGroup grid = gridTemplate.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = ItemSpawnButtonSize;
        grid.spacing = new Vector2(4f, 4f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = ItemSpawnColumns;
        gridTemplate.gameObject.SetActive(false);

        // 왼쪽에 인벤토리 아이콘, 오른쪽에 이름을 두는 버튼입니다. 이름은 코드가 채우므로 비워 둡니다.
        Button itemTemplate = AddButton(sections, "ItemButtonTemplate", string.Empty, 13f);
        ((RectTransform)itemTemplate.transform).sizeDelta = ItemSpawnButtonSize;
        RectTransform iconRect = NewRect("Icon", itemTemplate.transform);
        Place(iconRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(36f, 36f));
        AddImage(iconRect.gameObject, null, Color.white, false).preserveAspect = true;
        TMP_Text label = itemTemplate.GetComponentInChildren<TMP_Text>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.Normal;
        ((RectTransform)label.transform).offsetMin = new Vector2(44f, 0f);
        itemTemplate.gameObject.SetActive(false);

        WrapProductsInScroll(sections, "ItemScroll");

        ItemSpawnPage page = body.gameObject.AddComponent<ItemSpawnPage>();
        LobbyComputerEditorUtility.SetRef(page, "sectionContainer", sections);
        LobbyComputerEditorUtility.SetRef(page, "sectionTitleTemplate", titleTemplate);
        LobbyComputerEditorUtility.SetRef(page, "sectionGridTemplate", gridTemplate);
        LobbyComputerEditorUtility.SetRef(page, "itemButtonTemplate", itemTemplate);
        LobbyComputerEditorUtility.SetRef(page, "spawnAllButton", spawnAllButton);
        return window;
    }

    // 카드 격자 크기입니다. 스크롤바(16)와 간격(4)을 뺀 페이지 폭(약 816)에 카드 4장이 들어가는 폭이고,
    // 의뢰 구역이 페이지를 넘치면 세로 스크롤로 내려 봅니다.
    private const int TreasureCardColumns = 4;
    // 카드 높이와 그림 칸 높이는 함께 늘립니다. 그림 칸이 커진 만큼 아래 이름·보너스 줄이 내려갑니다(TreasureNameTop).
    // 아래는 작은 이름(18) 한 줄과 큰 보너스(28) 한 줄이 들어갈 높이입니다.
    private static readonly Vector2 TreasureCardSize = new(196f, 164f);
    private const float TreasureCardSpacing = 8f;
    private const float TreasurePictureHeight = 100f;
    private const float TreasureNameTop = TreasurePictureHeight + 10f;
    private const float TreasureNameHeight = 18f;
    private const float TreasureRewardHeight = 28f;
    private static readonly Color TreasurePictureColor = new(0.9f, 0.9f, 0.9f, 1f);
    private static readonly Color DeliveredStampColor = new(0.24f, 0.5f, 0.24f, 1f);

    // 의뢰 카드 위쪽 구석 꼬리표 색입니다. 왼쪽 위 남은 기간은 처음에 D-3 초록이고 TreasureHunterRequestRow가 남은 일수에 따라 다시 칠합니다.
    // 오른쪽 위 NEW는 기간 꼬리표의 초록·노랑·주황·빨강 어느 것과도 겹치지 않는 청록입니다.
    private static readonly Color TreasureDaysLeftColor = new(0.15f, 0.60f, 0.20f, 1f);
    private static readonly Color TreasureNewColor = new(0.04f, 0.61f, 0.74f, 1f);

    /// <summary>
    /// Treasure Hunter 사이트 페이지(의뢰 구역 하나)를 만듭니다. 기존 프리팹의 페이지를 다시 만들 때(TreasureHunterAppInstaller)도 씁니다.
    /// PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static void BuildTreasureHunterPage(RectTransform page, RetroBrowserFrame browser)
    {
        TreasureHunterSitePage sitePage = page.gameObject.AddComponent<TreasureHunterSitePage>();
        BuildSiteHeader(page, "Treasure Hunter", "Real clients. Real rewards.", new Color(0.55f, 0.35f, 0f, 1f));

        // 헤더(62) 아래부터 페이지 끝까지가 카드 영역입니다. 의뢰는 분류 없이 격자 하나에 놓고,
        // 격자는 한 줄에 카드 4장을 왼쪽 위부터 채웁니다.
        RectTransform sections = NewRect("Sections", page);
        Stretch(sections, 0f, 0f, 0f, 68f);
        VerticalLayoutGroup layout = sections.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // 오브젝트 이름은 기존 프리팹(ActiveCards)과 맞춰 둡니다.
        RectTransform requestCards = BuildTreasureCardGrid(sections, "ActiveCards");
        TreasureHunterRequestRow cardTemplate = BuildTreasureHunterCardTemplate(requestCards);

        // 구매 사이트 상품 목록과 같은 레트로 세로 스크롤로 감싸, 카드가 페이지 아래로 넘쳐도 내려 볼 수 있게 합니다.
        WrapProductsInScroll(sections, "CardScroll");

        RectTransform emptyRect = NewRect("EmptyText", page);
        Stretch(emptyRect, 0f, 0f, 0f, 68f);
        TextMeshProUGUI emptyText = AddText(emptyRect, "No requests posted.", 15f, TextGray, TextAlignmentOptions.Center);

        LobbyComputerEditorUtility.SetRef(sitePage, "requestContainer", requestCards);
        LobbyComputerEditorUtility.SetRef(sitePage, "rowTemplate", cardTemplate);
        LobbyComputerEditorUtility.SetRef(sitePage, "emptyText", emptyText);
    }

    // 의뢰 카드를 한 줄에 4장씩 왼쪽 위부터 채우는 격자입니다. 높이는 카드 줄 수만큼 세로 레이아웃이 정합니다.
    private static RectTransform BuildTreasureCardGrid(RectTransform parent, string name)
    {
        RectTransform cards = NewRect(name, parent);
        GridLayoutGroup grid = cards.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = TreasureCardSize;
        grid.spacing = new Vector2(TreasureCardSpacing, TreasureCardSpacing);
        grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
        grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        grid.childAlignment = TextAnchor.UpperLeft;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = TreasureCardColumns;
        return cards;
    }

    // 의뢰 카드 원본입니다. 위에 그림을 크게, 그 아래에 이름과 추가보수를 둡니다.
    // 납품을 마친 카드는 그림을 어둡게 덮고 그 위에 비스듬한 초록 'Delivered' 도장을 찍습니다(StatusBadge를 켜고 끕니다).
    private static TreasureHunterRequestRow BuildTreasureHunterCardTemplate(RectTransform parent)
    {
        RectTransform card = NewRect("CardTemplate", parent);
        card.sizeDelta = TreasureCardSize;
        AddImage(card.gameObject, sprites.Raised, Color.white);

        // 그림 칸: 오목 테두리를 두른 옅은 회색 바탕 위에 아이템 그림을 비율을 지켜 크게 표시합니다.
        RectTransform pictureFrame = NewRect("Picture", card);
        Place(pictureFrame, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -6f), new Vector2(-12f, TreasurePictureHeight));
        AddImage(pictureFrame.gameObject, sprites.Field, TreasurePictureColor, false);
        RectTransform iconRect = NewRect("Icon", pictureFrame);
        // 왼쪽 위 남은 기간 꼬리표에 그림이 덜 가리도록, 크기는 그대로 두고 그림 칸 안에서 아래로 내립니다. 아래는 오목 테두리(2px)를 비웁니다.
        Stretch(iconRect, 8f, 2f, 8f, 12f);
        Image icon = AddImage(iconRect.gameObject, null, Color.white, false);
        icon.preserveAspect = true;

        // 납품을 마친 카드에만 켜는 상태 표시입니다. 그림 칸 전체를 반투명 검정으로 덮어 어둡게 하고,
        // 가운데에 흰 테두리를 두른 초록 도장을 살짝 기울여 올립니다.
        RectTransform badge = NewRect("StatusBadge", pictureFrame);
        Stretch(badge, 0f, 0f, 0f, 0f);
        AddImage(badge.gameObject, null, new Color(0f, 0f, 0f, 0.4f), false);
        RectTransform stampBorder = NewRect("Stamp", badge);
        Place(stampBorder, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -8f), new Vector2(132f, 36f));
        stampBorder.localRotation = Quaternion.Euler(0f, 0f, 14f);
        AddImage(stampBorder.gameObject, null, new Color(0.92f, 0.92f, 0.92f, 1f), false);
        RectTransform stampFace = NewRect("StampFace", stampBorder);
        Stretch(stampFace, 2f, 2f, 2f, 2f);
        AddImage(stampFace.gameObject, null, DeliveredStampColor, false);
        RectTransform statusRect = NewRect("StatusText", stampFace);
        Stretch(statusRect, 4f, 0f, 4f, 0f);
        TextMeshProUGUI statusText = AddText(statusRect, "Delivered", 18f, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
        badge.gameObject.SetActive(false);

        // 이름은 작게, 플레이어가 가장 신경 쓰는 보너스는 카드에서 가장 큰 글자로 둡니다.
        // 한국어 글꼴은 한 줄 높이가 글자 크기보다 커서(14pt → 18px), 칸이 그보다 낮으면 말줄임 처리로 줄이 통째로 사라집니다.
        RectTransform nameRect = NewRect("Name", card);
        Place(nameRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -TreasureNameTop), new Vector2(-12f, TreasureNameHeight));
        TextMeshProUGUI nameText = AddText(nameRect, "Item", 12f, TextBlack, TextAlignmentOptions.Center);

        RectTransform rewardRect = NewRect("Reward", card);
        Place(rewardRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -(TreasureNameTop + TreasureNameHeight)), new Vector2(-12f, TreasureRewardHeight));
        TextMeshProUGUI rewardText = AddText(rewardRect, "+$0", 20f, new Color(0.75f, 0f, 0f, 1f), TextAlignmentOptions.Center, FontStyles.Bold);

        TextMeshProUGUI daysLeftText = BuildTreasureCardDaysLeft(card);
        GameObject newBadge = BuildTreasureCardNewBadge(card);

        TreasureHunterRequestRow requestCard = card.gameObject.AddComponent<TreasureHunterRequestRow>();
        LobbyComputerEditorUtility.SetRef(requestCard, "iconImage", icon);
        LobbyComputerEditorUtility.SetRef(requestCard, "statusBadge", badge.gameObject);
        LobbyComputerEditorUtility.SetRef(requestCard, "nameText", nameText);
        LobbyComputerEditorUtility.SetRef(requestCard, "rewardText", rewardText);
        LobbyComputerEditorUtility.SetRef(requestCard, "statusText", statusText);
        LobbyComputerEditorUtility.SetRef(requestCard, "daysLeftBadge", daysLeftText.transform.parent.GetComponent<Image>());
        LobbyComputerEditorUtility.SetRef(requestCard, "daysLeftText", daysLeftText);
        LobbyComputerEditorUtility.SetRef(requestCard, "daysLeftBlink", daysLeftText.transform.parent.GetComponent<RetroBlink>());
        LobbyComputerEditorUtility.SetRef(requestCard, "newBadge", newBadge);
        card.gameObject.SetActive(false);
        return requestCard;
    }

    /// <summary>
    /// [의뢰 기간] 의뢰 카드 왼쪽 위 구석(그림 칸 위)에 남은 일수를 D-day로 표시할 꼬리표(DaysLeft)를 만들고, 그 안의 글자를 돌려줍니다.
    /// 꼬리표는 돌려준 글자의 부모입니다.
    /// 글자와 색은 TreasureHunterRequestRow가 남은 일수로 채우고, D-DAY에는 꼬리표에 붙은 RetroBlink를 켜 깜빡입니다.
    /// 이미 만든 화면 프리팹에 더하는 도구(TreasureHunterAppInstaller)도 씁니다. PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static TextMeshProUGUI BuildTreasureCardDaysLeft(RectTransform card)
    {
        // 그림 칸(카드 안쪽 6px)보다 2px 더 안쪽에 놓아 그림 칸 테두리 안에서 구석을 덮게 합니다.
        RectTransform tag = Anchored(card, "DaysLeft", new Vector2(8f, -8f), new Vector2(56f, 20f));
        AddImage(tag.gameObject, null, TreasureDaysLeftColor, false);
        AddTagBevel(tag);
        tag.gameObject.AddComponent<RetroBlink>().enabled = false;
        RectTransform textRect = NewRect("Text", tag);
        Stretch(textRect, 4f, 0f, 4f, 0f);
        return AddText(textRect, "D-3", 13f, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
    }

    /// <summary>
    /// [새 의뢰] 의뢰 카드 오른쪽 위 구석(그림 칸 위)에 NEW 꼬리표(NewBadge)를 만들어 돌려줍니다.
    /// 글자는 언어와 관계없이 NEW 그대로 두고, 켜고 끄는 것은 TreasureHunterRequestRow가 합니다. PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static GameObject BuildTreasureCardNewBadge(RectTransform card)
    {
        // 왼쪽 위 남은 기간 꼬리표와 같은 높이·여백으로 오른쪽 위 구석에 맞춥니다.
        RectTransform tag = NewRect("NewBadge", card);
        Place(tag, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -8f), new Vector2(46f, 20f));
        AddImage(tag.gameObject, null, TreasureNewColor, false);
        AddTagBevel(tag);
        RectTransform textRect = NewRect("Text", tag);
        Stretch(textRect, 2f, 0f, 2f, 0f);
        AddText(textRect, "NEW", 13f, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
        tag.gameObject.SetActive(false);
        return tag.gameObject;
    }

    // 색 꼬리표 위에 반투명 볼록 테두리(Bevel)를 겹쳐, 바탕색을 바꿔도 그 색의 밝은 변·어두운 변이 생기게 합니다. 글자보다 먼저 놓습니다.
    private static void AddTagBevel(RectTransform tag)
    {
        RectTransform bevel = NewRect("Bevel", tag);
        Stretch(bevel, 0f, 0f, 0f, 0f);
        AddImage(bevel.gameObject, sprites.BevelOverlay, Color.white, false);
    }

    // ---- 바탕화면 아이콘 ----

    private static RetroDesktopIcon BuildDesktopIcon(
        RectTransform parent,
        string name,
        string label,
        Sprite iconSprite,
        int index,
        RetroWindow targetWindow)
    {
        RectTransform iconRect = NewRect(name, parent);
        Place(iconRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -16f - index * 100f), new Vector2(96f, 88f));
        // 아이콘 칸 전체가 클릭을 받도록 투명 그래픽을 둡니다.
        AddImage(iconRect.gameObject, null, new Color(1f, 1f, 1f, 0f));

        RectTransform picture = NewRect("Picture", iconRect);
        Place(picture, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(48f, 48f));
        Image pictureImage = AddImage(picture.gameObject, iconSprite, Color.white, false);

        RectTransform highlight = NewRect("LabelHighlight", iconRect);
        Place(highlight, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(92f, 24f));
        Image highlightImage = AddImage(highlight.gameObject, null, Navy, false);
        highlightImage.enabled = false;

        RectTransform labelRect = NewRect("Label", iconRect);
        Place(labelRect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 4f), new Vector2(92f, 24f));
        TextMeshProUGUI labelText = AddText(labelRect, label, 14f, Color.white, TextAlignmentOptions.Center);

        RetroDesktopIcon icon = iconRect.gameObject.AddComponent<RetroDesktopIcon>();
        LobbyComputerEditorUtility.SetRef(icon, "targetWindow", targetWindow);
        LobbyComputerEditorUtility.SetRef(icon, "iconImage", pictureImage);
        LobbyComputerEditorUtility.SetRef(icon, "label", labelText);
        LobbyComputerEditorUtility.SetRef(icon, "labelHighlight", highlightImage);
        return icon;
    }

    // ---- 창 ----

    private delegate void PageBuilder(RectTransform content, RetroBrowserFrame browser);

    private static RetroWindow BuildWindowShell(
        RectTransform parent,
        string name,
        string title,
        Sprite icon,
        Vector2 size,
        Vector2 offset,
        out RectTransform body)
    {
        RectTransform windowRect = NewRect(name, parent);
        Place(windowRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), offset, size);
        AddImage(windowRect.gameObject, sprites.Raised, Color.white);

        RectTransform titleBar = NewRect("TitleBar", windowRect);
        Place(titleBar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(-8f, 26f));
        Image titleImage = AddImage(titleBar.gameObject, sprites.TitleGradient, ActiveTitle);

        RectTransform titleIconRect = NewRect("TitleIcon", titleBar);
        Place(titleIconRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(18f, 18f));
        Image titleIcon = AddImage(titleIconRect.gameObject, icon, Color.white, false);

        RectTransform titleTextRect = NewRect("TitleText", titleBar);
        Stretch(titleTextRect, 28f, 0f, 60f, 0f);
        TextMeshProUGUI titleText = AddText(titleTextRect, title, 15f, Color.white, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

        Button minimizeButton = AddButton(titleBar, "MinimizeButton", "_", 14f);
        Place((RectTransform)minimizeButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-30f, 0f), new Vector2(22f, 20f));
        Button closeButton = AddButton(titleBar, "CloseButton", "X", 13f);
        Place((RectTransform)closeButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(22f, 20f));

        body = NewRect("Body", windowRect);
        Stretch(body, 6f, 6f, 6f, 34f);

        RetroWindow window = windowRect.gameObject.AddComponent<RetroWindow>();
        LobbyComputerEditorUtility.SetString(window, "windowTitle", title);
        LobbyComputerEditorUtility.SetRef(window, "windowIcon", icon);
        LobbyComputerEditorUtility.SetRef(window, "titleBar", titleBar);
        LobbyComputerEditorUtility.SetRef(window, "titleBarBackground", titleImage);
        LobbyComputerEditorUtility.SetRef(window, "titleText", titleText);
        LobbyComputerEditorUtility.SetRef(window, "titleIcon", titleIcon);
        LobbyComputerEditorUtility.SetRef(window, "closeButton", closeButton);
        LobbyComputerEditorUtility.SetRef(window, "minimizeButton", minimizeButton);
        LobbyComputerEditorUtility.SetColor(window, "activeTitleColor", ActiveTitle);
        LobbyComputerEditorUtility.SetColor(window, "inactiveTitleColor", InactiveTitle);
        LobbyComputerEditorUtility.SetColor(window, "inactiveTitleTextColor", new Color(0.88f, 0.88f, 0.88f, 1f));

        // 창은 닫힌 상태로 시작합니다. RetroDesktop이 Awake에서 다시 닫힌 상태로 맞춥니다.
        windowRect.gameObject.SetActive(false);
        return window;
    }

    private static RetroWindow BuildBrowserWindow(
        RectTransform parent,
        string name,
        string title,
        Sprite icon,
        string homeAddress,
        Vector2 offset,
        PageBuilder buildPage)
    {
        RetroWindow window = BuildWindowShell(parent, name, title, icon, new Vector2(860f, 620f), offset, out RectTransform body);
        RetroBrowserFrame browser = body.gameObject.AddComponent<RetroBrowserFrame>();

        // 주소창 줄입니다.
        RectTransform toolbar = NewRect("Toolbar", body);
        Place(toolbar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 30f));
        RectTransform addressLabel = NewRect("AddressLabel", toolbar);
        Place(addressLabel, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(44f, 26f));
        AddText(addressLabel, "Address", 14f, TextBlack, TextAlignmentOptions.MidlineLeft);
        RectTransform addressField = NewRect("AddressField", toolbar);
        Stretch(addressField, 48f, 2f, 70f, 2f);
        AddImage(addressField.gameObject, sprites.Field, Color.white);
        RectTransform addressTextRect = NewRect("AddressText", addressField);
        Stretch(addressTextRect, 8f, 0f, 8f, 0f);
        TextMeshProUGUI addressText = AddText(addressTextRect, homeAddress, 14f, TextBlack, TextAlignmentOptions.MidlineLeft);
        Button goButton = AddButton(toolbar, "GoButton", "Go", 13f);
        Place((RectTransform)goButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(64f, 26f));

        // 페이지 영역(흰 바탕)입니다.
        RectTransform content = NewRect("Content", body);
        Stretch(content, 0f, 0f, 0f, 34f);
        AddImage(content.gameObject, sprites.Field, Color.white);

        LobbyComputerEditorUtility.SetRef(browser, "addressText", addressText);
        LobbyComputerEditorUtility.SetString(browser, "homeAddress", homeAddress);

        RectTransform pageRect = NewRect("Page", content);
        Stretch(pageRect, 6f, 6f, 6f, 6f);
        buildPage(pageRect, browser);
        return window;
    }

    private static RetroWindow BuildHelpWindow(RectTransform parent)
    {
        RetroWindow window = BuildWindowShell(parent, "HelpWindow", "ReadMe.txt - Notepad", sprites.IconHelp, HelpWindowSize, HelpWindowOffset, out RectTransform body);
        AddImage(body.gameObject, sprites.Field, Color.white);
        TextMeshProUGUI text = AddText(NewRect("Text", body), HelpText, HelpFontSize, TextBlack, TextAlignmentOptions.TopLeft);
        text.textWrappingMode = TextWrappingModes.Normal;
        // 목표·순서 글자 아래의 조작키 키캡 줄과 ESC 안내는 RetroDesktopPrefabBuilder.ReadMe.cs가 만듭니다.
        BuildHelpBody(body, text);
        return window;
    }

    // ---- 구매 사이트 ----

    private static void BuildShopPage(RectTransform page, RetroBrowserFrame browser)
    {
        ShopSitePage shopPage = page.gameObject.AddComponent<ShopSitePage>();
        BuildSiteHeader(page, "GhostMart", "Prices so low, even ghosts are spooked!", new Color(0.6f, 0f, 0f, 1f));

        RectTransform products = NewRect("Products", page);
        Stretch(products, 0f, 0f, 244f, 70f);
        GridLayoutGroup grid = products.gameObject.AddComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(270f, 168f);
        grid.spacing = new Vector2(8f, 8f);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;
        ShopProductCard cardTemplate = BuildProductCardTemplate(products);

        // 상품이 늘어 카드가 페이지 아래로 넘쳐도 볼 수 있도록 카드 격자를 세로 스크롤 영역으로 감쌉니다.
        WrapProductsInScroll(products);

        // 오른쪽 장바구니 패널(담은 상품 줄·합계·Purchase)을 만들고 ShopSitePage 장바구니 필드를 연결합니다.
        BuildCartSidebar(page, shopPage);

        LobbyComputerEditorUtility.SetRef(shopPage, "productContainer", products);
        LobbyComputerEditorUtility.SetRef(shopPage, "productCardTemplate", cardTemplate);
    }

    /// <summary>
    /// [로비 컴퓨터 구매] 상품 카드 격자(products)를 세로 스크롤 영역(ProductScroll)으로 감쌉니다.
    /// ProductScroll이 격자가 있던 자리(앵커·여백)를 그대로 물려받고, 격자는 Viewport(RectMask2D) 안에서 카드 수만큼 세로로 늘어납니다.
    /// 마우스 휠·드래그와 오른쪽 레트로 스크롤바로 내릴 수 있고, 카드가 페이지 안에 다 들어가면 스크롤바는 숨겨집니다.
    /// ShopSitePage.productContainer는 계속 격자를 가리키므로 카드 생성 코드는 바꾸지 않습니다.
    /// 새로 만들 때(BuildShopPage)와 기존 프리팹에 덧붙일 때(ShopProductScrollInstaller) 함께 씁니다. 호출 전에 PrepareResources가 필요합니다.
    /// Treasure Hunter 의뢰 카드 격자도 같은 스크롤을 쓰며, 그때는 scrollName으로 스크롤 오브젝트 이름(CardScroll)을 바꿉니다.
    /// </summary>
    internal static ScrollRect WrapProductsInScroll(RectTransform products, string scrollName = "ProductScroll")
    {
        const float ScrollbarWidth = 16f;

        RectTransform scroll = NewRect(scrollName, products.parent);
        scroll.SetSiblingIndex(products.GetSiblingIndex());
        scroll.anchorMin = products.anchorMin;
        scroll.anchorMax = products.anchorMax;
        scroll.pivot = products.pivot;
        scroll.anchoredPosition = products.anchoredPosition;
        scroll.sizeDelta = products.sizeDelta;

        // 카드 사이 빈 곳에서도 휠·드래그를 받도록 투명한 이미지를 깔고, 밖으로 나간 카드는 RectMask2D로 잘라 냅니다.
        RectTransform viewport = NewRect("Viewport", scroll);
        Stretch(viewport, 0f, 0f, 0f, 0f);
        viewport.pivot = new Vector2(0f, 1f);
        AddImage(viewport.gameObject, null, new Color(1f, 1f, 1f, 0f));
        viewport.gameObject.AddComponent<RectMask2D>();

        // 격자는 위쪽에 붙여 폭은 Viewport에 맞추고, 높이는 GridLayoutGroup이 계산한 카드 줄 수만큼 늘립니다.
        products.SetParent(viewport, false);
        Place(products, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero);
        ContentSizeFitter fitter = products.GetComponent<ContentSizeFitter>();
        if (fitter == null)
        {
            fitter = products.gameObject.AddComponent<ContentSizeFitter>();
        }

        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 오목한 홈 안에 볼록한 손잡이가 움직이는 레트로 스크롤바입니다.
        // 홈은 원래 색 그대로 두고, 손잡이만 어둡게 물들여 밝은 홈 위에서 잘 보이게 합니다.
        RectTransform bar = NewRect("Scrollbar", scroll);
        Place(bar, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(ScrollbarWidth, 0f));
        AddImage(bar.gameObject, sprites.Sunken, Color.white);
        RectTransform slidingArea = NewRect("SlidingArea", bar);
        Stretch(slidingArea, 0f, 0f, 0f, 0f);
        RectTransform handle = NewRect("Handle", slidingArea);
        Stretch(handle, 0f, 0f, 0f, 0f);
        Image handleImage = AddImage(handle.gameObject, sprites.Raised, new Color(0.75f, 0.75f, 0.75f, 1f));
        Scrollbar scrollbar = bar.gameObject.AddComponent<Scrollbar>();
        scrollbar.handleRect = handle;
        scrollbar.targetGraphic = handleImage;
        scrollbar.direction = Scrollbar.Direction.BottomToTop;

        ScrollRect scrollRect = scroll.gameObject.AddComponent<ScrollRect>();
        scrollRect.content = products;
        scrollRect.viewport = viewport;
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        // 휠 한 칸에 카드 반 줄쯤 내려가게 합니다. 너무 빠르거나 느리면 프리팹의 ProductScroll에서 조절합니다.
        scrollRect.scrollSensitivity = 40f;
        scrollRect.verticalScrollbar = scrollbar;
        // 카드가 다 들어가면 스크롤바를 숨기고 Viewport를 넓히며, 넘치면 스크롤바 폭만큼 Viewport를 줄입니다.
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
        scrollRect.verticalScrollbarSpacing = 4f;
        return scrollRect;
    }

    private static ShopProductCard BuildProductCardTemplate(RectTransform parent)
    {
        RectTransform card = NewRect("ProductCardTemplate", parent);
        AddImage(card.gameObject, sprites.Raised, Color.white);

        // 위치·크기는 ApplyProductCardLayout이 정합니다. 기존 프리팹 카드를 바꾸는 도구와 같은 배치를 쓰기 위해서입니다.
        RectTransform iconRect = NewRect("Icon", card);
        Image icon = AddImage(iconRect.gameObject, null, Color.white, false);

        TextMeshProUGUI nameText = AddText(NewRect("Name", card), "Product", 16f, TextBlack, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        TextMeshProUGUI priceText = AddText(NewRect("Price", card), "$0", 15f, new Color(0.75f, 0f, 0f, 1f), TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        TextMeshProUGUI descriptionText = AddText(NewRect("Description", card), string.Empty, 12f, TextGray, TextAlignmentOptions.TopLeft);
        descriptionText.textWrappingMode = TextWrappingModes.Normal;
        TextMeshProUGUI quantityText = AddText(NewRect("Quantity", card), string.Empty, 14f, TextBlack, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        Button addButton = AddButton(card, "AddButton", "Add", 13f);

        ShopProductCard productCard = card.gameObject.AddComponent<ShopProductCard>();
        LobbyComputerEditorUtility.SetRef(productCard, "iconImage", icon);
        LobbyComputerEditorUtility.SetRef(productCard, "nameText", nameText);
        LobbyComputerEditorUtility.SetRef(productCard, "priceText", priceText);
        LobbyComputerEditorUtility.SetRef(productCard, "descriptionText", descriptionText);
        LobbyComputerEditorUtility.SetRef(productCard, "quantityText", quantityText);
        LobbyComputerEditorUtility.SetRef(productCard, "addButton", addButton);
        ApplyProductCardLayout(productCard);
        card.gameObject.SetActive(false);
        return productCard;
    }

    private static void BuildSiteHeader(RectTransform page, string title, string subtitle, Color titleColor)
    {
        RectTransform header = NewRect("Header", page);
        Place(header, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 62f));
        AddImage(header.gameObject, sprites.Raised, new Color(1f, 0.97f, 0.85f, 1f));
        RectTransform titleRect = NewRect("Title", header);
        Stretch(titleRect, 14f, 22f, 14f, 2f);
        AddText(titleRect, title, 30f, titleColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        RectTransform subtitleRect = NewRect("Subtitle", header);
        Stretch(subtitleRect, 16f, 4f, 14f, 40f);
        AddText(subtitleRect, subtitle, 13f, TextGray, TextAlignmentOptions.MidlineLeft);
    }

    // ---- 작업 표시줄·시작 메뉴·메시지 상자 ----

    private static RetroTaskbar BuildTaskbar(RectTransform desktop)
    {
        RectTransform bar = NewRect("Taskbar", desktop);
        Place(bar, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, TaskbarHeight));
        AddImage(bar.gameObject, sprites.Raised, Color.white);

        Button startButton = AddButton(bar, "StartButton", string.Empty, 15f);
        Place((RectTransform)startButton.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(96f, 32f));
        RectTransform startIcon = NewRect("Logo", startButton.transform);
        Place(startIcon, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(24f, 24f));
        AddImage(startIcon.gameObject, sprites.IconGhost, Color.white, false);
        TMP_Text startLabel = startButton.GetComponentInChildren<TMP_Text>();
        startLabel.text = "Start";
        startLabel.fontStyle = FontStyles.Bold;
        ((RectTransform)startLabel.transform).offsetMin = new Vector2(30f, 0f);

        RectTransform taskButtons = NewRect("TaskButtons", bar);
        Stretch(taskButtons, 108f, 4f, TaskButtonsRightInset, 4f);
        HorizontalLayoutGroup layout = taskButtons.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 4f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        RetroTaskbarButton template = BuildTaskButtonTemplate(taskButtons);

        // 오른쪽 끝 오목 칸에는 시계만 두고, 공동 자금은 그 왼쪽의 잔액 패널에 표시합니다.
        RectTransform tray = NewRect("Tray", bar);
        Place(tray, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(ClockTrayWidth, 32f));
        AddImage(tray.gameObject, sprites.Sunken, Color.white);
        RectTransform clockRect = NewRect("ClockText", tray);
        TextMeshProUGUI clockText = AddText(clockRect, string.Empty, 14f, TextBlack, TextAlignmentOptions.Center);
        FitClockText(clockRect);
        BuildTaskbarBalance(bar, out TextMeshProUGUI balanceLabel, out TextMeshProUGUI fundsText);

        RetroTaskbar taskbar = bar.gameObject.AddComponent<RetroTaskbar>();
        LobbyComputerEditorUtility.SetRef(taskbar, "startButton", startButton);
        LobbyComputerEditorUtility.SetRef(taskbar, "taskButtonContainer", taskButtons);
        LobbyComputerEditorUtility.SetRef(taskbar, "taskButtonTemplate", template);
        LobbyComputerEditorUtility.SetRef(taskbar, "clockText", clockText);
        LobbyComputerEditorUtility.SetRef(taskbar, "fundsText", fundsText);
        LobbyComputerEditorUtility.SetString(taskbar, "fundsFormat", BalanceMoneyFormat);
        LobbyComputerEditorUtility.SetRef(taskbar, "balanceLabel", balanceLabel);
        return taskbar;
    }

    // [잔액] 작업 표시줄 오른쪽 칸 크기입니다. 오른쪽 끝부터 시계 칸, 간격, 잔액 패널 순이고, 열린 창 버튼 줄은 그 왼쪽에서 끝납니다.
    internal const float ClockTrayWidth = 96f;
    private const float BalancePanelWidth = 200f;
    private const float BalancePanelGap = 4f;
    internal const float TaskButtonsRightInset = 4f + ClockTrayWidth + BalancePanelGap + BalancePanelWidth + 8f;

    /// <summary>
    /// [잔액] 시계 글자를 시계 칸에 꽉 채우고 가운데 정렬합니다. 기존 프리팹의 시계 칸을 줄일 때(TaskbarBalanceInstaller)도 씁니다.
    /// </summary>
    internal static void FitClockText(RectTransform clockRect)
    {
        Stretch(clockRect, 6f, 0f, 6f, 0f);
        if (clockRect.TryGetComponent(out TMP_Text clockText))
        {
            clockText.alignment = TextAlignmentOptions.Center;
        }
    }

    /// <summary>
    /// [잔액] 시계 칸 왼쪽에 잔액 패널(BalancePanel)을 만듭니다. 짙은 회색 그라데이션 배경 위에 왼쪽부터 금화 아이콘, 'Balance' 라벨을 두고
    /// 오른쪽 끝에 금액을 크고 굵게 표시합니다. 라벨과 금액 글자는 RetroTaskbar가 채웁니다.
    /// 기존 프리팹에 더하는 도구(TaskbarBalanceInstaller)도 씁니다. PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static RectTransform BuildTaskbarBalance(RectTransform bar, out TextMeshProUGUI label, out TextMeshProUGUI amount)
    {
        RectTransform panel = NewRect("BalancePanel", bar);
        Place(panel, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-(4f + ClockTrayWidth + BalancePanelGap), 0f), new Vector2(BalancePanelWidth, 32f));
        AddImage(panel.gameObject, sprites.BalancePanel, Color.white, false);

        RectTransform coinRect = NewRect("Coin", panel);
        BuildBalanceCoin(coinRect);

        RectTransform labelRect = NewRect("BalanceLabel", panel);
        Place(labelRect, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(34f, 0f), new Vector2(64f, 0f));
        label = AddText(labelRect, "Balance", 12f, new Color(0.86f, 0.86f, 0.86f, 1f), TextAlignmentOptions.MidlineLeft);

        // 금액은 라벨 오른쪽부터 패널 오른쪽 끝까지 쓰고 오른쪽 정렬합니다. 큰 금액은 글자를 줄여 칸 안에 맞춥니다.
        RectTransform amountRect = NewRect("BalanceAmount", panel);
        Stretch(amountRect, 98f, 0f, 10f, 0f);
        amount = AddText(amountRect, "$0", 20f, Color.white, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        amount.enableAutoSizing = true;
        amount.fontSizeMin = 12f;
        amount.fontSizeMax = 20f;
        return panel;
    }

    /// <summary>
    /// [잔액] 잔액 패널의 금화(Coin)를 맞춥니다. 금화 원판(CoinDisc) 그림을 깔고 그 위 가운데에 굵은 갈색 $ 글자(Dollar)를 얹습니다.
    /// 이미 있는 Coin 오브젝트에 다시 불러도 그림·크기만 고치고 $ 글자는 하나만 둡니다(TaskbarBalanceInstaller가 예전 도트 동전을 바꿀 때 씀).
    /// PrepareResources를 먼저 호출해야 합니다.
    /// </summary>
    internal static void BuildBalanceCoin(RectTransform coinRect)
    {
        Place(coinRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(24f, 24f));
        Image disc = coinRect.TryGetComponent(out Image existing) ? existing : AddImage(coinRect.gameObject, null, Color.white, false);
        disc.sprite = sprites.CoinDisc;
        disc.color = Color.white;
        disc.type = Image.Type.Simple;
        disc.preserveAspect = true;
        disc.raycastTarget = false;

        if (coinRect.Find("Dollar") != null)
        {
            return;
        }

        // 원판 면 안쪽에 들어가도록 위아래를 살짝 띄우고, 글자 세로 가운데로 맞춥니다.
        RectTransform dollarRect = NewRect("Dollar", coinRect);
        Stretch(dollarRect, 0f, 1f, 0f, 1f);
        TextMeshProUGUI dollar = AddText(dollarRect, "$", 17f, new Color32(102, 72, 14, 255), TextAlignmentOptions.Center, FontStyles.Bold);
        dollar.overflowMode = TextOverflowModes.Overflow;
    }

    private static RetroTaskbarButton BuildTaskButtonTemplate(RectTransform parent)
    {
        Button button = AddButton(parent, "TaskButtonTemplate", string.Empty, 13f);
        RectTransform rect = (RectTransform)button.transform;
        rect.sizeDelta = new Vector2(170f, 32f);
        RectTransform iconRect = NewRect("Icon", rect);
        Place(iconRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(18f, 18f));
        Image icon = AddImage(iconRect.gameObject, null, Color.white, false);
        TMP_Text label = button.GetComponentInChildren<TMP_Text>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        ((RectTransform)label.transform).offsetMin = new Vector2(28f, 0f);

        RetroTaskbarButton taskButton = button.gameObject.AddComponent<RetroTaskbarButton>();
        LobbyComputerEditorUtility.SetRef(taskButton, "button", button);
        LobbyComputerEditorUtility.SetRef(taskButton, "background", button.targetGraphic);
        LobbyComputerEditorUtility.SetRef(taskButton, "label", label);
        LobbyComputerEditorUtility.SetRef(taskButton, "icon", icon);
        LobbyComputerEditorUtility.SetRef(taskButton, "raisedSprite", sprites.Raised);
        LobbyComputerEditorUtility.SetRef(taskButton, "pressedSprite", sprites.Sunken);
        button.gameObject.SetActive(false);
        return taskButton;
    }

    private static RetroStartMenu BuildStartMenu(
        RectTransform desktop,
        RetroWindow shopWindow,
        RetroWindow helpWindow,
        RetroWindow treasureWindow,
        RetroWindow itemSpawnWindow)
    {
        RectTransform menu = NewRect("StartMenu", desktop);
        // 창 항목 3개(GhostMart, ReadMe, Treasure Hunter) + Add Funds + Spawn Item + 구분선 + 시스템 종료 높이입니다.
        Place(menu, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(2f, TaskbarHeight - 2f), new Vector2(240f, 214f + 2f * StartMenuItemHeight));
        AddImage(menu.gameObject, sprites.Raised, Color.white);

        RectTransform banner = NewRect("Banner", menu);
        Place(banner, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(3f, 0f), new Vector2(30f, -6f));
        AddImage(banner.gameObject, sprites.TitleGradient, new Color(0.25f, 0.25f, 0.45f, 1f), false);
        RectTransform bannerTextRect = NewRect("BannerText", banner);
        Place(bannerTextRect, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 0.5f), new Vector2(0f, 8f), new Vector2(200f, 28f));
        bannerTextRect.localRotation = Quaternion.Euler(0f, 0f, 90f);
        AddText(bannerTextRect, "<b>Ghost</b>OS 98", 18f, Color.white, TextAlignmentOptions.MidlineLeft);

        Button shopButton = BuildMenuItem(menu, "Item_Shop", "GhostMart", sprites.IconShop, 0);
        Button helpButton = BuildMenuItem(menu, "Item_Help", "ReadMe", sprites.IconHelp, 1);
        Button treasureButton = BuildTreasureHunterMenuItem(menu, 2);
        Button addFundsButton = BuildAddFundsMenuItem(menu, 3);
        Button spawnItemButton = BuildSpawnItemMenuItem(menu, 4);
        RectTransform separator = NewRect("Separator", menu);
        Place(separator, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(17f, -4f - 5 * StartMenuItemHeight - 6f), new Vector2(-46f, 2f));
        AddImage(separator.gameObject, null, new Color(0.5f, 0.5f, 0.5f, 1f), false);
        Button shutdownButton = BuildMenuItem(menu, "Item_Shutdown", "Shut Down...", sprites.IconGhost, 5, 14f);

        RetroStartMenu startMenu = menu.gameObject.AddComponent<RetroStartMenu>();
        LobbyComputerEditorUtility.Set(startMenu, "entries", property =>
        {
            Button[] buttons = { shopButton, helpButton, treasureButton, spawnItemButton };
            RetroWindow[] targets = { shopWindow, helpWindow, treasureWindow, itemSpawnWindow };
            property.arraySize = buttons.Length;
            for (int index = 0; index < buttons.Length; index++)
            {
                SerializedProperty entry = property.GetArrayElementAtIndex(index);
                entry.FindPropertyRelative("button").objectReferenceValue = buttons[index];
                entry.FindPropertyRelative("window").objectReferenceValue = targets[index];
            }
        });
        LobbyComputerEditorUtility.SetRef(startMenu, "shutdownButton", shutdownButton);
        LobbyComputerEditorUtility.SetRef(startMenu, "addFundsButton", addFundsButton);
        menu.gameObject.SetActive(false);
        return startMenu;
    }

    private static Button BuildMenuItem(RectTransform menu, string name, string label, Sprite icon, int index, float extraOffset = 0f)
    {
        RectTransform itemRect = NewRect(name, menu);
        Place(itemRect, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(17f, -4f - index * 44f - extraOffset), new Vector2(-42f, 42f));
        Image background = AddImage(itemRect.gameObject, null, Color.white);
        Button button = itemRect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ColorBlock colors = button.colors;
        // 평소에는 투명하고, 마우스를 올리면 옅은 파랑으로 강조합니다.
        colors.normalColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = new Color(0.62f, 0.75f, 1f, 1f);
        colors.pressedColor = new Color(0.45f, 0.6f, 0.95f, 1f);
        colors.selectedColor = new Color(1f, 1f, 1f, 0f);
        button.colors = colors;

        RectTransform iconRect = NewRect("Icon", itemRect);
        Place(iconRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(30f, 30f));
        AddImage(iconRect.gameObject, icon, Color.white, false);
        RectTransform labelRect = NewRect("Label", itemRect);
        Stretch(labelRect, 44f, 0f, 4f, 0f);
        AddText(labelRect, label, 16f, TextBlack, TextAlignmentOptions.MidlineLeft);
        return button;
    }

    private static RetroMessageBox BuildMessageBox(RectTransform desktop)
    {
        RectTransform blocker = NewRect("MessageBox", desktop);
        Stretch(blocker, 0f, 0f, 0f, 0f);
        // 대화상자가 떠 있는 동안 뒤의 창·아이콘을 누르지 못하게 화면 전체를 투명하게 덮습니다.
        AddImage(blocker.gameObject, null, new Color(0f, 0f, 0f, 0.12f));

        RectTransform dialog = NewRect("Dialog", blocker);
        Place(dialog, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 30f), new Vector2(420f, 180f));
        AddImage(dialog.gameObject, sprites.Raised, Color.white);

        RectTransform titleBar = NewRect("TitleBar", dialog);
        Place(titleBar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -4f), new Vector2(-8f, 26f));
        AddImage(titleBar.gameObject, sprites.TitleGradient, ActiveTitle);
        RectTransform titleTextRect = NewRect("TitleText", titleBar);
        Stretch(titleTextRect, 8f, 0f, 34f, 0f);
        TextMeshProUGUI titleText = AddText(titleTextRect, "Notice", 15f, Color.white, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Button closeButton = AddButton(titleBar, "CloseButton", "X", 13f);
        Place((RectTransform)closeButton.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(22f, 20f));

        RectTransform iconRect = NewRect("Icon", dialog);
        Place(iconRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -48f), new Vector2(40f, 40f));
        Image icon = AddImage(iconRect.gameObject, sprites.IconInfo, Color.white, false);

        RectTransform messageRect = NewRect("Message", dialog);
        Stretch(messageRect, 76f, 52f, 16f, 40f);
        TextMeshProUGUI messageText = AddText(messageRect, string.Empty, 15f, TextBlack, TextAlignmentOptions.MidlineLeft);
        messageText.textWrappingMode = TextWrappingModes.Normal;

        Button okButton = AddButton(dialog, "OkButton", "OK", 14f);
        Place((RectTransform)okButton.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(96f, 30f));

        RetroMessageBox messageBox = blocker.gameObject.AddComponent<RetroMessageBox>();
        LobbyComputerEditorUtility.SetRef(messageBox, "titleText", titleText);
        LobbyComputerEditorUtility.SetRef(messageBox, "messageText", messageText);
        LobbyComputerEditorUtility.SetRef(messageBox, "iconImage", icon);
        LobbyComputerEditorUtility.SetRef(messageBox, "infoSprite", sprites.IconInfo);
        LobbyComputerEditorUtility.SetRef(messageBox, "warningSprite", sprites.IconWarning);
        LobbyComputerEditorUtility.SetRef(messageBox, "errorSprite", sprites.IconError);
        LobbyComputerEditorUtility.SetRef(messageBox, "okButton", okButton);
        LobbyComputerEditorUtility.SetRef(messageBox, "closeButton", closeButton);
        blocker.gameObject.SetActive(false);
        return messageBox;
    }

    // ---- uGUI 생성 도우미 ----

    private static RectTransform NewRect(string name, Transform parent)
    {
        GameObject created = new(name, typeof(RectTransform));
        created.transform.SetParent(parent, false);
        return (RectTransform)created.transform;
    }

    private static void Place(
        RectTransform rect,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = sizeDelta;
    }

    // 부모를 꽉 채우고 각 변에서 띄울 거리를 정합니다.
    private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    // 부모 위쪽에서 top만큼 내려온 가로 한 줄입니다.
    private static RectTransform TopRow(RectTransform parent, string name, float top, float height)
    {
        RectTransform row = NewRect(name, parent);
        Place(row, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -top), new Vector2(-20f, height));
        return row;
    }

    // 왼쪽 위 기준으로 놓는 칸입니다.
    private static RectTransform Anchored(RectTransform parent, string name, Vector2 topLeft, Vector2 size)
    {
        RectTransform cell = NewRect(name, parent);
        Place(cell, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeft, size);
        return cell;
    }

    // 표 형태의 열 칸입니다. fromLeft가 true면 left~(오른쪽에서 right) 사이, false면 오른쪽에서 left~right 거리 사이를 씁니다.
    private static RectTransform ColumnCell(RectTransform parent, string name, float left, float right, bool fromLeft)
    {
        RectTransform cell = NewRect(name, parent);
        if (fromLeft)
        {
            Stretch(cell, left, 0f, right, 0f);
        }
        else
        {
            cell.anchorMin = new Vector2(1f, 0f);
            cell.anchorMax = new Vector2(1f, 1f);
            cell.pivot = new Vector2(1f, 0.5f);
            cell.offsetMin = new Vector2(-left, 0f);
            cell.offsetMax = new Vector2(-right, 0f);
        }

        return cell;
    }

    private static Image AddImage(GameObject target, Sprite sprite, Color color, bool raycastTarget = true)
    {
        Image image = target.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = raycastTarget;
        image.type = sprite != null && sprite.border != Vector4.zero
            ? Image.Type.Sliced
            : Image.Type.Simple;
        return image;
    }

    private static TextMeshProUGUI AddText(
        RectTransform rect,
        string text,
        float size,
        Color color,
        TextAlignmentOptions alignment,
        FontStyles style = FontStyles.Normal)
    {
        TextMeshProUGUI tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
        tmp.font = font;
        tmp.text = text;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.fontStyle = style;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        return tmp;
    }

    // 볼록 테두리 버튼입니다. 누르면 오목 테두리로 바뀝니다.
    private static Button AddButton(Transform parent, string name, string label, float fontSize)
    {
        RectTransform rect = NewRect(name, parent);
        Image background = AddImage(rect.gameObject, sprites.Raised, Color.white);
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.transition = Selectable.Transition.SpriteSwap;
        SpriteState state = button.spriteState;
        state.pressedSprite = sprites.Sunken;
        button.spriteState = state;

        RectTransform labelRect = NewRect("Label", rect);
        Stretch(labelRect, 2f, 0f, 2f, 0f);
        AddText(labelRect, label, fontSize, TextBlack, TextAlignmentOptions.Center);
        return button;
    }
}

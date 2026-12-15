using System.Collections.Generic;

/// <summary>
/// [설정 창·언어 선택] SettingsLanguageSetupTool이 번역 표(GameLocalizationProvider)에 처음 채우는 문구 목록입니다.
/// 영어 원문을 그대로 번역 키(Term)로 쓰고, 같은 영어가 쓰임에 따라 다르게 번역돼야 하면 영어와 다른 키를 씁니다
/// (코드에서는 GameText.Get(키, 영어)로 읽습니다).
/// 도구는 표에 없는 키만 만들고 비어 있는 언어 칸만 채우므로, 이 목록을 바꿔도 이미 있는 번역은 덮어쓰지 않습니다.
/// 실제 문구 수정은 Assets/Resources/Localization/GameLocalizationProvider 번역 표에서 합니다.
/// </summary>
internal static class SettingsLanguageSeeds
{
    /// <summary>
    /// 번역 표 한 줄입니다. 번역 키, 영어 칸, 한국어 칸 순서입니다.
    /// </summary>
    internal readonly struct Seed
    {
        public readonly string Term;
        public readonly string English;
        public readonly string Korean;

        public Seed(string term, string english, string korean)
        {
            Term = term;
            English = english;
            Korean = korean;
        }
    }

    // 영어 원문을 키로 쓰는 줄입니다.
    private static Seed Text(string english, string korean)
    {
        return new Seed(english, english, korean);
    }

    // 같은 영어가 다른 뜻으로도 쓰여 영어와 다른 키를 쓰는 줄입니다.
    private static Seed Keyed(string term, string english, string korean)
    {
        return new Seed(term, english, korean);
    }

    // ---- 메인 메뉴(Tools/Settings Language/2) ----
    private static readonly Seed[] MainMenu =
    {
        // 메인 메뉴 첫 화면
        Text("SINGLE PLAY", "싱글 플레이"),
        Text("MULTI PLAY", "멀티 플레이"),
        Text("SETTINGS", "설정"),
        Text("QUIT", "게임 종료"),
        // 멀티플레이·방 만들기·방 목록 화면
        Text("Host", "방 만들기"),
        Text("Join", "방 참가"),
        Text("Public", "공개"),
        Text("Private", "비공개"),
        Text("ROOM SETTINGS", "방 설정"),
        Text("Enter Room Name", "방 이름 입력"),
        Text("Enter Password", "비밀번호 입력"),
        Text("Create", "만들기"),
        Text("Join Public Room", "공개 방 참가"),
        // 비밀번호 입력·세션 종료 안내 모달
        Text("Password", "비밀번호"),
        Text("CANCEL", "취소"),
        Text("CONFIRM", "확인"),
        Text("The host has left the room.", "호스트가 방을 나갔습니다."),
        Text("Connection to the room was lost.", "방과의 연결이 끊어졌습니다."),
        // [재접속] 메인 메뉴 세션 종료 안내의 재접속 상태와 '다시 참가' 버튼
        Text("Reconnecting to the room...", "방에 다시 접속하는 중입니다..."),
        Text("Could not reconnect to the room.", "방에 다시 접속하지 못했습니다."),
        Text("REJOIN", "다시 참가"),
        // 설정 창
        Text("Language", "언어"),
    };

    // ---- 로비 씬·로비 UI 프리팹의 고정 글자(Tools/Settings Language/3) ----
    private static readonly Seed[] LobbyScreens =
    {
        // 로비 월드 표지판·지도 선택
        Text("Delivery", "배송"),
        Text("SELL", "판매"),
        Text("Mansion", "저택"),
        // 로비 컴퓨터 바탕화면·시작 메뉴·작업 표시줄
        Text("<b>Ghost</b>OS 98", "<b>Ghost</b>OS 98"),
        Text("Start", "시작"),
        Text("Shut Down...", "시스템 종료..."),
        // ReadMe는 한국어에서도 번역하지 않습니다.
        Text("ReadMe", "ReadMe"),
        Text("ReadMe.txt", "ReadMe.txt"),
        Text("GhostMart", "고스트마트"),
        Text("Treasure Hunter", "트레저 헌터"),
        Text("OK", "확인"),
        // 시작 메뉴 개발자 항목·Spawn Item 창(제목은 RetroWindow가 같은 키로 번역)
        // ReadMe.txt 창 조작키 제목과 맨 아래 ESC 안내(RetroDesktopPrefabBuilder.ReadMe)
        Text("MOVEMENT", "이동"),
        Text("CONTROLS", "조작"),
        Text("ESC: close window · again: leave computer", "ESC: 창 닫기 · 한 번 더: 컴퓨터 나가기"),
        Text("Add Funds", "자금 추가"),
        Text("Spawn Item", "아이템 생성"),
        Text("Spawn All", "전체 생성"),
        // 로비 컴퓨터 브라우저·구매 사이트
        Text("Address", "주소"),
        Text("Go", "이동"),
        Text("Prices so low, even ghosts are spooked!", "유령도 깜짝 놀랄 최저가!"),
        Text("Add", "담기"),
        Text("Remove", "빼기"),
        Text("Cart", "장바구니"),
        Text("Checkout", "결제하기"),
        Text("Clear", "비우기"),
        // 구매 사이트 장바구니 패널(Tools/Lobby Computer/8)
        Text("Remove all", "모두 빼기"),
        Text("Total", "합계"),
        Text("Purchase", "결제하기"),
        // 로비 컴퓨터 의뢰 사이트
        Text("Real clients. Real rewards.", "진짜 의뢰인, 확실한 보수"),
        // HUD(GamePlayUI) 가방·의뢰 창·일시정지 메뉴
        Text("Backpack", "가방"),
        Text("Request", "의뢰"),
        Text("No requests yet", "아직 의뢰가 없습니다"),
        Text("Return To Game", "게임으로 돌아가기"),
        Text("Settings", "설정"),
        Text("Leave", "나가기"),
    };

    // ---- 로비 컴퓨터 코드 문구(RetroWindow·RetroBrowserFrame·RetroTaskbar·구매·의뢰 사이트) ----
    private static readonly Seed[] LobbyComputerMessages =
    {
        // 창 제목(RetroWindow.windowTitle)
        Text("GhostMart - Ghost Explorer", "고스트마트 - Ghost Explorer"),
        Text("Treasure Hunter - Ghost Explorer", "트레저 헌터 - Ghost Explorer"),
        Text("ReadMe.txt - Notepad", "ReadMe.txt - 메모장"),
        // 작업 표시줄 시계: {0} 시, {1} 분, {2} 오전·오후
        Text("AM", "오전"),
        Text("PM", "오후"),
        Text("{0}:{1:00} {2}", "{2} {0}:{1:00}"),
        // [잔액] 작업 표시줄 잔액 패널 라벨(RetroTaskbar.balanceLabel)
        Text("Balance", "잔액"),
        // 구매 사이트
        Text("Cart {0}  ·  Total {1}", "장바구니 {0}  ·  합계 {1}"),
        // 장바구니 패널 제목: {0} 담은 총 개수
        Text("Cart {0}", "장바구니 {0}"),
        Text("Payment complete!\nThe truck will drop your items at the delivery point.", "결제 완료!\n트럭이 배송 지점에 물건을 내려놓습니다."),
        // 의뢰 사이트·미션 창
        Text("No requests posted.", "올라온 의뢰가 없습니다."),
        Text("Connecting to the server...", "서버에 연결하는 중..."),
        Text("Awaiting Delivery", "납품 대기"),
        Text("New Requests", "새 의뢰"),
        Text("Delivered", "납품 완료"),
        // 의뢰 카드 새 의뢰 배지(NewBadge). 배지 글자는 한국어에서도 NEW로 둡니다.
        Text("NEW", "NEW"),
        // Spawn Item 창 묶음 제목(ItemSpawnPage)
        Text("Usable Items", "사용 아이템"),
        Text("Weapons", "무기"),
        Text("Sellable Items", "팔 수 있는 아이템"),
        Text("Other", "기타"),
    };

    // ---- 로비 구매·판매·의뢰 결과 메시지(LobbyMarketMessages) ----
    private static readonly Seed[] MarketMessages =
    {
        Text("Done.", "완료했습니다."),
        Text("Not connected to the server.", "서버에 연결되어 있지 않습니다."),
        Text("Could not find your player.", "플레이어를 찾지 못했습니다."),
        Text("Your cart has an unavailable product.", "장바구니에 살 수 없는 상품이 있습니다."),
        Text("Not enough money.", "돈이 부족합니다."),
        Text("Your hands are full.", "손이 가득 찼습니다."),
        Text("This product is misconfigured.", "상품 설정이 잘못되었습니다."),
        Text("Could not prepare the product.", "상품을 준비하지 못했습니다."),
        Text("You are not holding anything.", "손에 든 것이 없습니다."),
        Text("This item cannot be sold.", "이 아이템은 팔 수 없습니다."),
        Text("Could not collect the item.", "아이템을 회수하지 못했습니다."),
        Text("The server could not process the request.", "서버가 요청을 처리하지 못했습니다."),
        Text("Unknown destination.", "알 수 없는 목적지입니다."),
        Text("There is nothing to sell.", "팔 물건이 없습니다."),
        Text("A sale is already in progress.", "이미 판매가 진행 중입니다."),
        Text("Your cart is empty.", "장바구니가 비어 있습니다."),
        Text("Too many items in one order.", "한 번에 주문할 수 있는 수량을 넘었습니다."),
        Text("Too many deliveries on the way. Try again after the truck comes by.", "배송 중인 주문이 너무 많습니다. 트럭이 다녀간 뒤 다시 시도하세요."),
        Text("You are too far from the computer.", "컴퓨터에서 너무 멀리 있습니다."),
        Text("No items on the packing table.", "포장대에 아이템이 없습니다."),
        Text("Packing is already in progress.", "이미 포장 중입니다."),
        Text("Could not create the sale package.", "판매 상자를 만들지 못했습니다."),
        Text("An unknown error occurred.", "알 수 없는 오류가 발생했습니다."),
    };

    // ---- HUD 상호작용 동작(InteractionPromptRow)·알림(InteractionPromptUI)·조작 안내(ControlHintRow)·판매 연출 ----
    private static readonly Seed[] HudTexts =
    {
        // 상호작용 동작: 로비 버튼·컴퓨터·배송 상자
        Text("Interact", "상호작용"),
        Text("Buy", "구매"),
        Text("Sell", "판매"),
        Text("Pack", "포장"),
        Text("Open Map", "지도 열기"),
        Text("Ready", "준비"),
        Text("Use", "사용"),
        // [섬광탄] 손에 들었을 때 좌클릭 조작 안내(FlashbangItemDefinition.controlHints)
        Text("Throw", "던지기"),
        // [음료] 손에 들었을 때 좌클릭 조작 안내(DrinkItemDefinition.controlHints)
        Text("Drink", "마시기"),
        // 상호작용 동작: 문·가구·조명·영역 전환
        Text("Open", "열기"),
        Text("Close", "닫기"),
        Text("Unlock", "잠금 해제"),
        Text("Locked", "잠김"),
        Text("Light", "불 켜기"),
        Text("Extinguish", "불 끄기"),
        Text("Enter", "들어가기"),
        // 상호작용 동작: 차량
        Text("Board", "탑승"),
        Text("Exit", "내리기"),
        Text("Depart", "출발"),
        Text("Depart ({0} left behind)", "출발 ({0}명 남음)"),
        // [차량 경적] 운전석에 앉았을 때 좌클릭 조작 안내(ControlGuideUI.vehicleHornHint)
        Text("Horn", "경적"),
        // 상호작용 동작: 아이템·가방
        Text("Pick Up", "줍기"),
        Text("Hands Full", "손이 가득 참"),
        Text("Store", "넣기"),
        Text("Backpack Full", "가방이 가득 참"),
        Text("Put In Backpack", "가방에 넣기"),
        Text("Can't Store", "넣을 수 없음"),
        // 조작 안내·키 표시(Previous·Next는 InGame 관전 화면이 같은 ControlHintRow로 표시)
        Text("Drop", "내려놓기"),
        Text("Open Backpack", "가방 열기"),
        Text("Previous", "이전"),
        Text("Next", "다음"),
        // ReadMe.txt 창 키캡 줄 동작 이름(RetroDesktopPrefabBuilder.ReadMe)
        Text("Move", "이동"),
        Text("Sprint", "달리기"),
        Text("Jump", "점프"),
        Text("Crouch", "웅크리기"),
        Text("Use Item", "아이템 사용"),
        Text("Menu", "메뉴"),
        Text("Unbound", "미지정"),
        // 알림: 출발 조건
        Text("Everyone must board", "모두 탑승해야 합니다"),
        Text("Choose a destination first", "먼저 목적지를 고르세요"),
        // 구매 가격 표시
        Text("{0:N0}$[BUY]", "{0:N0}$[구매]"),
    };

    // ---- 아이템 이름(ItemDefinition.displayName)·분류·상품 설명 ----
    private static readonly Seed[] Items =
    {
        // 생김새만 다른 묶음 아이템은 분류 이름을 아이템 이름으로 씁니다. 대상을 찾지 못한 의뢰 이름.
        Text("Book", "책"),
        Text("Gem", "보석"),
        Text("Cosmetics", "화장품"),
        Text("Wine", "와인"),
        Text("Spice Jar", "양념병"),
        Text("Cutlery", "식기"),
        Text("Item", "아이템"),
        Text("Unknown item", "알 수 없는 아이템"),
        // 장비·도구
        Text("Flashlight", "손전등"),
        Text("Baseball Bat", "야구 방망이"),
        Text("Flashbang", "섬광탄"),
        Text("Energy Drink", "에너지 드링크"),
        Text("Compass", "나침반"),
        Text("Sword", "검"),
        Text("Key", "열쇠"),
        Text("Sale Package", "판매 상자"),
        // 귀중품
        Text("Crown", "왕관"),
        Text("Diamond", "다이아몬드"),
        Text("Ring", "반지"),
        Text("Telescope", "망원경"),
        // Wineglass_01(dungeon_wineglass_01)은 왕관·반지와 같은 황금 세트의 금 술잔입니다.
        Text("Golden Goblet", "황금 잔"),
        Text("Mantel Clock", "탁상시계"),
        // Cloth_03(prop_cloth_03)은 모델·아이콘이 천이 아니라 실크해트입니다.
        Text("Top Hat", "모자"),
        Text("Telephone", "전화기"),
        // Decor_23(prop_decor_23)은 뭉툭한 검은 병이라 와인과 이름을 나눕니다.
        Text("Rum Bottle", "럼주"),
        Text("Coffee Pot", "커피포트"),
        Text("Kettle", "주전자"),
        Text("Frying Pan", "프라이팬"),
        Text("Silver Goblet", "은 잔"),
        Text("Mug", "머그컵"),
        Text("Teacup", "찻잔"),
        Text("Plate", "접시"),
        Text("Bowl", "그릇"),
        Text("Teapot", "찻주전자"),
        Text("Alarm Clock", "알람 시계"),
        Text("Speaker", "스피커"),
        // InkSet(town_ink_set)은 깃펜이 꽂힌 잉크병입니다.
        Text("Inkwell", "잉크병"),
        Text("Hairbrush", "빗"),
        Text("Puzzle Cube", "큐브"),
        Text("Teddy Bear", "곰 인형"),
        Text("Rocking Horse", "흔들목마"),
        Text("Rubber Duck", "고무 오리"),
        Text("Horned Helmet", "뿔 투구"),
        Text("Binoculars", "쌍안경"),
        Text("Fountain Pen", "만년필"),
        // Gramophone_02(prop_gramophone_02)는 모델·아이콘이 LP판이라 레코드 플레이어가 아닌 LP판 이름을 씁니다.
        Text("LP Record", "LP판"),
        Text("Record Player", "레코드 플레이어"),
        Text("Music Box", "오르골"),
        // 조각상(Decor_21·GargoyleStatue·GoddessStatue·HorseStatue)
        Text("Plaster Bust", "석고상"),
        Text("Gargoyle Statue", "가고일 석상"),
        Text("Angel Statue", "천사 석상"),
        Text("Horse Statue", "말 석상"),
        // 구매 사이트 상품 설명(LobbySessionCatalog)
        Text("A must-have in the dark.", "어둠 속 필수품."),
        Text("A reliable swing. Bring one to the mansion.", "믿음직한 한 방. 저택에 갈 때 하나 챙기세요."),
        Text("Blinds monsters for a few seconds.", "몬스터를 몇 초 동안 기절시킵니다."),
        Text("Run faster and longer for a while.", "잠시 동안 더 빠르고 오래 달립니다."),
        Text("Points to the nearest requested item.", "가장 가까운 의뢰 아이템을 가리킵니다."),
    };

    /// <summary>
    /// 번역 표에 채울 모든 줄입니다.
    /// </summary>
    public static IEnumerable<Seed> All
    {
        get
        {
            foreach (Seed[] group in new[] { MainMenu, LobbyScreens, LobbyComputerMessages, MarketMessages, HudTexts, Items })
            {
                foreach (Seed seed in group)
                {
                    yield return seed;
                }
            }
        }
    }

    /// <summary>
    /// 원문을 번역 키로 쓰기 어려운 여러 줄 글자의 번역 키입니다. 키는 프리팹·씬 안의 오브젝트 경로(맨 위 오브젝트부터)입니다.
    /// 영어 칸에는 도구가 그 글자의 실제 내용을 그대로 넣고, 한국어 칸에는 여기 적은 문구를 넣습니다.
    /// </summary>
    public static readonly Dictionary<string, (string Term, string Korean)> PathTerms = new()
    {
        {
            "LobbyComputerScreen/Desktop/Windows/HelpWindow/Body/Text",
            (
                "Computer ReadMe Guide",
                "<size=24><color=#000080><b>목표</b></color></size>  저택에서 귀중품을 가져와 팔기\n\n" +
                "1. 고스트마트에서 장비 사기\n" +
                "2. 다 같이 차 타고 저택으로\n" +
                "3. 귀중품 챙겨 차로 돌아오기\n" +
                "4. 판매 구역에 아이템을 올려놓고 판매 버튼을 눌러 판매"
            )
        },
    };

    /// <summary>
    /// 번역과 언어별 폰트를 붙이지 않고 한국어에서도 영어 원문·원래 폰트로 두는 글자입니다. 키는 PathTerms와 같은 오브젝트 경로입니다.
    /// </summary>
    public static readonly HashSet<string> FixedEnglishPaths = new()
    {
        // 로비 컴퓨터 구매·의뢰 사이트 로고
        "LobbyComputerScreen/Desktop/Windows/ShopWindow/Body/Content/Page/Header/Title",
        "LobbyComputerScreen/Desktop/Windows/TreasureHunterWindow/Body/Content/Page/Header/Title",
    };
}

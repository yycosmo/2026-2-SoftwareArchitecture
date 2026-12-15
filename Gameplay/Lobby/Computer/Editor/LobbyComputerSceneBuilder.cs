using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// [로비 컴퓨터] 열린 로비 씬에 컴퓨터(책상·모니터·화면·줌 시점), 포장대, 발송 구역, 배송 지점을 한 번에 배치하고
/// LobbyComputerUI를 만들어 LobbyManager에 연결합니다. 씬 뷰 중심 근처 바닥에 놓으므로 배치 후 원하는 자리로 옮깁니다.
/// 판매 설정(SalePlateSaleSettings)과 +금액 텍스트는 씬의 기존 발송 구역에서 가져와 재사용합니다.
/// 실행은 Undo로 되돌릴 수 있으며, 저장은 사용자가 씬을 저장할 때 반영됩니다.
/// </summary>
public static class LobbyComputerSceneBuilder
{
    // 수직 시야각 68도 카메라로 높이 0.384m 화면이 꽉 차는 거리(약 0.285m)에 여유를 더한 값입니다.
    private const float FocusDistance = 0.3f;

    [MenuItem(LobbyComputerEditorUtility.MenuRoot + "3. 열린 로비 씬에 컴퓨터·포장대·발송 구역·배송 지점 배치")]
    public static void BuildFromMenu()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.name.Contains("Lobby") &&
            !EditorUtility.DisplayDialog(
                "로비 컴퓨터",
                $"지금 열린 씬은 '{scene.name}'입니다. 로비 씬이 아니어도 배치할까요?",
                "배치",
                "취소"))
        {
            return;
        }

        GameObject screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(RetroDesktopPrefabBuilder.PrefabPath);
        if (screenPrefab == null)
        {
            screenPrefab = RetroDesktopPrefabBuilder.Build();
        }

        if (screenPrefab == null)
        {
            Debug.LogError("[LobbyComputer] 모니터 화면 프리팹을 준비하지 못해 배치를 멈춥니다.");
            return;
        }

        TMP_FontAsset font = LobbyComputerEditorUtility.LoadScreenFont();
        Material wood = LobbyComputerEditorUtility.GetOrCreateLitMaterial("Wood", new Color(0.45f, 0.3f, 0.18f, 1f));
        Material beige = LobbyComputerEditorUtility.GetOrCreateLitMaterial("ComputerBeige", new Color(0.86f, 0.83f, 0.74f, 1f));
        Material dark = LobbyComputerEditorUtility.GetOrCreateLitMaterial("ComputerDark", new Color(0.12f, 0.12f, 0.12f, 1f));
        Material red = LobbyComputerEditorUtility.GetOrCreateLitMaterial("PackButtonRed", new Color(0.8f, 0.1f, 0.1f, 1f));

        FindExistingSaleSetup(
            out SalePlateSaleSettings saleSettings,
            out TMP_Text floatingTemplate);

        GameObject area = new("LobbyComputerArea");
        area.transform.position = FindPlacementPoint();
        Undo.RegisterCreatedObjectUndo(area, "로비 컴퓨터 배치");

        LobbyComputerTerminal terminal = BuildComputer(area.transform, screenPrefab, wood, beige, dark);
        BuildPackingTable(area.transform, wood, red, saleSettings, font);
        BuildShippingZone(area.transform, wood, saleSettings, floatingTemplate, font);
        BuildDeliveryPoint(area.transform, font);
        LobbyComputerUI computerUI = EnsureComputerUI();
        ConnectLobbyManager(computerUI);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = area;
        SceneView.lastActiveSceneView?.FrameSelected();
        Debug.Log(
            "[LobbyComputer] 컴퓨터·포장대·발송 구역·배송 지점을 배치했습니다. 원하는 자리로 옮긴 뒤 씬을 저장하세요. " +
            "화면이 잘리거나 너무 작게 보이면 Computer/Monitor/FocusViewPoint의 Z 위치를 조절합니다.",
            terminal);
    }

    // 씬 뷰 중심 아래 바닥을 찾고, 못 찾으면 씬 뷰 중심을 그대로 씁니다.
    private static Vector3 FindPlacementPoint()
    {
        Vector3 pivot = SceneView.lastActiveSceneView != null
            ? SceneView.lastActiveSceneView.pivot
            : Vector3.zero;
        return Physics.Raycast(pivot + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 100f, ~0, QueryTriggerInteraction.Ignore)
            ? hit.point
            : pivot;
    }

    // ---- 컴퓨터 ----

    private static LobbyComputerTerminal BuildComputer(
        Transform area,
        GameObject screenPrefab,
        Material wood,
        Material beige,
        Material dark)
    {
        GameObject computer = LobbyComputerEditorUtility.CreateEmpty("Computer", area, Vector3.zero);
        LobbyComputerEditorUtility.CreateBox("Desk", computer.transform, new Vector3(0f, 0.375f, 0f), new Vector3(1.4f, 0.75f, 0.7f), wood, true);
        LobbyComputerEditorUtility.CreateBox("Keyboard", computer.transform, new Vector3(0f, 0.762f, -0.2f), new Vector3(0.45f, 0.025f, 0.15f), beige, false);

        // 모니터 앞면은 -Z 방향입니다. 플레이어는 -Z 쪽에서 +Z를 바라보며 화면을 봅니다.
        GameObject monitor = LobbyComputerEditorUtility.CreateEmpty("Monitor", computer.transform, new Vector3(0f, 0.75f, 0.1f));
        LobbyComputerEditorUtility.CreateBox("Stand", monitor.transform, new Vector3(0f, 0.015f, 0f), new Vector3(0.24f, 0.03f, 0.22f), beige, false);
        LobbyComputerEditorUtility.CreateBox("Neck", monitor.transform, new Vector3(0f, 0.06f, 0f), new Vector3(0.08f, 0.07f, 0.08f), beige, false);
        LobbyComputerEditorUtility.CreateBox("Body", monitor.transform, new Vector3(0f, 0.33f, 0f), new Vector3(0.62f, 0.48f, 0.45f), beige, false);
        // 화면 둘레의 검은 테두리입니다. 본체 앞면(-0.225)과 화면 Canvas(-0.227) 사이에 두어 겹쳐 깜빡이지 않게 합니다.
        LobbyComputerEditorUtility.CreateBox("ScreenBack", monitor.transform, new Vector3(0f, 0.33f, -0.2258f), new Vector3(0.54f, 0.41f, 0.001f), dark, false);

        // 상호작용 판정과 물리 충돌을 Interactable 레이어 BoxCollider 하나로 처리합니다.
        BoxCollider monitorCollider = monitor.AddComponent<BoxCollider>();
        monitorCollider.center = new Vector3(0f, 0.29f, 0f);
        monitorCollider.size = new Vector3(0.62f, 0.58f, 0.45f);
        monitor.layer = LayerMask.NameToLayer("Interactable");

        GameObject screen = (GameObject)PrefabUtility.InstantiatePrefab(screenPrefab, monitor.transform);
        screen.name = "Screen";
        screen.transform.localPosition = new Vector3(0f, 0.33f, -0.227f);
        screen.transform.localRotation = Quaternion.identity;
        screen.transform.localScale = Vector3.one * RetroDesktopPrefabBuilder.ScreenWorldScale;

        GameObject focusPoint = LobbyComputerEditorUtility.CreateEmpty("FocusViewPoint", monitor.transform, new Vector3(0f, 0.33f, -0.227f - FocusDistance));

        LobbyComputerTerminal terminal = monitor.AddComponent<LobbyComputerTerminal>();
        LobbyComputerEditorUtility.SetRef(terminal, "interactionCollider", monitorCollider);
        LobbyComputerEditorUtility.SetRef(terminal, "focusViewPoint", focusPoint.transform);
        LobbyComputerEditorUtility.SetRef(terminal, "screenCanvas", screen.GetComponent<Canvas>());
        LobbyComputerEditorUtility.SetRef(terminal, "screenRaycaster", screen.GetComponent<GraphicRaycaster>());
        LobbyComputerEditorUtility.SetRef(terminal, "desktop", screen.GetComponentInChildren<RetroDesktop>(true));
        return terminal;
    }

    // ---- 포장대 ----

    private static void BuildPackingTable(
        Transform area,
        Material wood,
        Material red,
        SalePlateSaleSettings saleSettings,
        TMP_FontAsset font)
    {
        GameObject table = LobbyComputerEditorUtility.CreateEmpty("PackingTable", area, new Vector3(2.2f, 0f, 0f));
        LobbyComputerEditorUtility.CreateBox("Table", table.transform, new Vector3(0f, 0.4f, 0f), new Vector3(1.2f, 0.8f, 0.7f), wood, true);

        SalePlateValueZone zone = BuildValueZone(
            "PackingZone",
            table.transform,
            new Vector3(-0.15f, 0.8f, 0f),
            new Vector3(0.85f, 1f, 0.65f),
            SalePlateItemFilter.UnpackedValuables,
            saleSettings);
        PackingTableFeedback feedback = zone.gameObject.AddComponent<PackingTableFeedback>();
        LobbyComputerEditorUtility.SetRef(feedback, "valueZone", zone);
        LobbyComputerEditorUtility.SetRef(feedback, "settings", LobbyComputerEditorUtility.FindFirstAsset<LobbyMarketSettings>());

        GameObject button = LobbyComputerEditorUtility.CreateBox("PackButton", table.transform, new Vector3(0.45f, 0.84f, -0.15f), new Vector3(0.16f, 0.08f, 0.16f), red, true);
        button.layer = LayerMask.NameToLayer("Interactable");
        LobbyWorldButton worldButton = button.AddComponent<LobbyWorldButton>();
        LobbyComputerEditorUtility.SetRef(worldButton, "interactionCollider", button.GetComponent<Collider>());
        LobbyComputerEditorUtility.SetInt(worldButton, "action", (int)LobbyWorldButtonAction.PackItems);
        LobbyComputerEditorUtility.SetInt(worldButton, "activationMode", (int)LobbyWorldButtonActivationMode.Hold);
        LobbyComputerEditorUtility.SetRef(worldButton, "saleZone", zone);

        CreateLabel(table.transform, "Packing Table\n<size=60%>Place items and hold the red button</size>", new Vector3(0f, 1.7f, 0f), font);
    }

    // ---- 발송 구역 ----

    private static void BuildShippingZone(
        Transform area,
        Material wood,
        SalePlateSaleSettings saleSettings,
        TMP_Text floatingTemplate,
        TMP_FontAsset font)
    {
        GameObject shipping = LobbyComputerEditorUtility.CreateEmpty("ShippingZone", area, new Vector3(4.4f, 0f, 0f));
        LobbyComputerEditorUtility.CreateBox("Pallet", shipping.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1.4f, 0.12f, 1.4f), wood, true);
        SalePlateValueZone zone = BuildValueZone(
            "ShippingDropZone",
            shipping.transform,
            new Vector3(0f, 0.12f, 0f),
            new Vector3(1.4f, 1f, 1.4f),
            SalePlateItemFilter.SalePackagesOnly,
            saleSettings);
        ShippingDropZone dropZone = zone.gameObject.AddComponent<ShippingDropZone>();
        LobbyComputerEditorUtility.SetInt(dropZone, "zoneId", 0);
        SalePlateSaleFeedback feedback = zone.gameObject.AddComponent<SalePlateSaleFeedback>();
        LobbyComputerEditorUtility.SetRef(feedback, "valueZone", zone);
        LobbyComputerEditorUtility.SetRef(feedback, "floatingValueTemplate", floatingTemplate);

        CreateLabel(shipping.transform, "Shipping Zone\n<size=60%>Press the button to call the truck</size>", new Vector3(0f, 1.7f, 0f), font);
    }

    // ---- 배송 지점 ----

    private static void BuildDeliveryPoint(Transform area, TMP_FontAsset font)
    {
        GameObject point = LobbyComputerEditorUtility.CreateEmpty("DeliveryDropPoint", area, new Vector3(6.4f, 0f, 0f));
        point.AddComponent<DeliveryDropPoint>();
        CreateLabel(point.transform, "Delivery Point\n<size=60%>Purchased boxes arrive here</size>", new Vector3(0f, 1.5f, 0f), font);
    }

    // 판매대 영역 구성(Trigger BoxCollider + SalePlateValueZone)을 만듭니다. 연출 컴포넌트는 영역마다 따로 붙입니다.
    // 시선 판정을 가리지 않도록 Ignore Raycast 레이어에 둡니다.
    private static SalePlateValueZone BuildValueZone(
        string name,
        Transform parent,
        Vector3 localPosition,
        Vector3 size,
        SalePlateItemFilter filter,
        SalePlateSaleSettings saleSettings)
    {
        GameObject zoneObject = LobbyComputerEditorUtility.CreateEmpty(name, parent, localPosition);
        zoneObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        BoxCollider trigger = zoneObject.AddComponent<BoxCollider>();
        trigger.isTrigger = true;
        trigger.center = new Vector3(0f, size.y * 0.5f, 0f);
        trigger.size = size;

        SalePlateValueZone zone = zoneObject.AddComponent<SalePlateValueZone>();
        LobbyComputerEditorUtility.Set(zone, "itemLayers", property => property.intValue = LayerMask.GetMask("WorldItem"));
        LobbyComputerEditorUtility.SetRef(zone, "settings", saleSettings);
        LobbyComputerEditorUtility.SetInt(zone, "itemFilter", (int)filter);
        return zone;
    }

    private static void CreateLabel(Transform parent, string text, Vector3 localPosition, TMP_FontAsset font)
    {
        GameObject label = LobbyComputerEditorUtility.CreateEmpty("Label", parent, localPosition);
        TextMeshPro tmp = label.AddComponent<TextMeshPro>();
        tmp.font = font;
        tmp.text = text;
        tmp.fontSize = 2.4f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.rectTransform.sizeDelta = new Vector2(3f, 1f);
        // 표지판은 플레이어가 서는 -Z 쪽에서 읽히도록 둡니다.
        label.transform.localRotation = Quaternion.identity;
    }

    // ---- 씬 연결 ----

    // 씬의 발송 구역 연출(SalePlateSaleFeedback)에서 판매 설정과 +금액 텍스트를 찾아 재사용합니다.
    private static void FindExistingSaleSetup(
        out SalePlateSaleSettings saleSettings,
        out TMP_Text floatingTemplate)
    {
        saleSettings = null;
        floatingTemplate = null;
        foreach (SalePlateSaleFeedback feedback in Object.FindObjectsByType<SalePlateSaleFeedback>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            SerializedObject serializedFeedback = new(feedback);
            if (serializedFeedback.FindProperty("valueZone").objectReferenceValue is not SalePlateValueZone zone)
            {
                continue;
            }

            saleSettings = zone.Settings;
            floatingTemplate = serializedFeedback.FindProperty("floatingValueTemplate").objectReferenceValue as TMP_Text;
            break;
        }

        if (saleSettings == null)
        {
            saleSettings = LobbyComputerEditorUtility.FindFirstAsset<SalePlateSaleSettings>();
        }

        if (saleSettings == null)
        {
            Debug.LogWarning("[LobbyComputer] 판매 설정(SalePlateSaleSettings)을 찾지 못했습니다. 포장대·발송 구역의 SalePlateValueZone에 직접 연결하세요.");
        }
    }

    private static LobbyComputerUI EnsureComputerUI()
    {
        LobbyComputerUI existing = Object.FindFirstObjectByType<LobbyComputerUI>(FindObjectsInactive.Include);
        if (existing != null)
        {
            return existing;
        }

        // 일반 플레이 UI(playerUI) 아래에 두면 사망 시 함께 꺼지므로 씬 루트에 만듭니다.
        GameObject uiObject = new("LobbyComputerUI");
        Undo.RegisterCreatedObjectUndo(uiObject, "로비 컴퓨터 UI 생성");
        return uiObject.AddComponent<LobbyComputerUI>();
    }

    private static void ConnectLobbyManager(LobbyComputerUI computerUI)
    {
        LobbyManager manager = Object.FindFirstObjectByType<LobbyManager>(FindObjectsInactive.Include);
        if (manager == null)
        {
            Debug.LogWarning("[LobbyComputer] 씬에서 LobbyManager를 찾지 못했습니다. LobbyManager의 Computer UI에 LobbyComputerUI를 직접 연결하세요.");
            return;
        }

        Undo.RecordObject(manager, "로비 컴퓨터 UI 연결");
        LobbyComputerEditorUtility.SetRef(manager, "computerUI", computerUI);
        EditorUtility.SetDirty(manager);
    }
}

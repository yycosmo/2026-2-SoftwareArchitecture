using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// [로비 컴퓨터] 옛날 윈도우풍 테두리(볼록·오목 9-slice), 제목 표시줄 그라데이션, 16x16 픽셀 아이콘을 코드로 그려
/// Assets/ArtUI/LobbyComputer에 PNG 스프라이트로 저장합니다. 이미 있는 파일은 다시 그리지 않아 손으로 고친 그림을 지킵니다.
/// </summary>
public static class RetroSpriteFactory
{
    public sealed class RetroSprites
    {
        public Sprite Raised;
        public Sprite Sunken;
        public Sprite Field;
        public Sprite TitleGradient;
        public Sprite IconShop;
        public Sprite IconHelp;
        public Sprite IconGhost;
        public Sprite IconInfo;
        public Sprite IconWarning;
        public Sprite IconError;
        // [의뢰] Treasure Hunter 사이트 아이콘(보물 상자)입니다.
        public Sprite IconTreasure;
        // 시작 메뉴 개발자 항목(Add Funds, Spawn Item) 아이콘(마법 지팡이)입니다.
        public Sprite IconDebug;
        // [잔액] 작업 표시줄 잔액 패널의 금화 원판(짙은 금색 테두리 + 밝은 금색 면)입니다. 가운데 $는 글자로 얹습니다.
        public Sprite CoinDisc;
        // [잔액] 작업 표시줄 잔액 패널 배경(위가 밝고 아래가 어두운 짙은 회색, 1px 테두리, 9-slice)입니다.
        public Sprite BalancePanel;
        // [의뢰] 색 꼬리표 위에 겹쳐 입체 테두리를 만드는 반투명 테두리(왼쪽 위 흰빛, 오른쪽 아래 그림자, 가운데 투명, 9-slice)입니다.
        public Sprite BevelOverlay;
    }

    private static readonly Color32 White = new(255, 255, 255, 255);
    private static readonly Color32 Light = new(223, 223, 223, 255);
    private static readonly Color32 Face = new(192, 192, 192, 255);
    private static readonly Color32 Shadow = new(128, 128, 128, 255);
    private static readonly Color32 Black = new(0, 0, 0, 255);

    // 아이콘 문자표의 글자별 색입니다. '.'은 투명입니다.
    private static readonly Dictionary<char, Color32> IconPalette = new()
    {
        { 'k', new Color32(0, 0, 0, 255) },
        { 'w', new Color32(255, 255, 255, 255) },
        { 'g', new Color32(192, 192, 192, 255) },
        { 'd', new Color32(128, 128, 128, 255) },
        { 'n', new Color32(0, 0, 128, 255) },
        { 'b', new Color32(0, 0, 255, 255) },
        { 'y', new Color32(255, 255, 0, 255) },
        { 'r', new Color32(255, 0, 0, 255) },
        { 'o', new Color32(192, 128, 64, 255) },
        { 'O', new Color32(128, 64, 0, 255) },
        { 't', new Color32(0, 128, 128, 255) },
        { 'G', new Color32(0, 128, 0, 255) }
    };

    private static readonly string[] ShopIcon =
    {
        "................",
        "kkk.............",
        "..k.............",
        "..kkkkkkkkkkkkk.",
        "..krrrrrrrrrrrk.",
        "..krwrrwrrwrrk..",
        "...krrrrrrrrrk..",
        "...krwrrwrrwk...",
        "....krrrrrrrk...",
        "....kkkkkkkkk...",
        "....k...........",
        "....kkkkkkkkkk..",
        ".....kk....kk...",
        "....kddk..kddk..",
        ".....kk....kk...",
        "................"
    };

    private static readonly string[] HelpIcon =
    {
        "................",
        "..kkkkkkkkkk....",
        "..kwwwwwwwwkk...",
        "..kwnnnnnnwkwk..",
        "..kwwwwwwwwkkkk.",
        "..kwnnnnnnnwwk..",
        "..kwwwwwwwwwwk..",
        "..kwnnnnnnnnwk..",
        "..kwwwwwwwwwwk..",
        "..kwnnnnnwwwwk..",
        "..kwwwwwwwwwwk..",
        "..kwnnnnnnnnwk..",
        "..kwwwwwwwwwwk..",
        "..kkkkkkkkkkkk..",
        "................",
        "................"
    };

    private static readonly string[] GhostIcon =
    {
        "................",
        ".....kkkkkk.....",
        "....kwwwwwwk....",
        "...kwwwwwwwwk...",
        "..kwwkkwwkkwwk..",
        "..kwwkkwwkkwwk..",
        "..kwwwwwwwwwwk..",
        "..kwwwwkkwwwwk..",
        "..kwwwwwwwwwwk..",
        "..kwwwwwwwwwwk..",
        "..kwwwwwwwwwwk..",
        "..kwwwwwwwwwwk..",
        "..kwkwwkkwwkwk..",
        "..kk.kk..kk.kk..",
        "................",
        "................"
    };

    // [의뢰] Treasure Hunter 사이트 아이콘입니다. 금화가 넘치는 보물 상자를 그립니다.
    private static readonly string[] TreasureIcon =
    {
        "................",
        "......y..y......",
        "...y.yky.y..y...",
        "..kkkkkkkkkkkk..",
        ".kOOOOOOOOOOOOk.",
        ".kOooooooooooOk.",
        ".kOooooooooooOk.",
        ".kyyyyyyyyyyyyk.",
        ".kkkkkkyykkkkkk.",
        ".kOoooky.koooOk.",
        ".kOooookkooooOk.",
        ".kOooooooooooOk.",
        ".kyyyyyyyyyyyyk.",
        ".kOooooooooooOk.",
        ".kkkkkkkkkkkkkk.",
        "................"
    };

    // 시작 메뉴 개발자 항목 아이콘입니다. 치트를 뜻하는 마법 지팡이(남색 막대 끝의 노란 반짝임)를 그립니다.
    private static readonly string[] DebugIcon =
    {
        "...........k....",
        "..........kwk...",
        "..........kwk...",
        "........kkwywkk.",
        ".......kwwyyywwk",
        "........kkwyykk.",
        "........k.kwk...",
        ".......kwkkwk...",
        "......knk..k....",
        ".....knk........",
        "....knk.........",
        "...knk..........",
        "..knk...........",
        ".knk............",
        "..k.............",
        "................"
    };

    private static readonly string[] InfoIcon =
    {
        ".....kkkkkk.....",
        "...kkbbbbbbkk...",
        "..kbbbbwwbbbbk..",
        ".kbbbbbwwbbbbbk.",
        ".kbbbbbbbbbbbbk.",
        "kbbbbbwwwbbbbbbk",
        "kbbbbbbwwbbbbbbk",
        "kbbbbbbwwbbbbbbk",
        "kbbbbbbwwbbbbbbk",
        "kbbbbbbwwbbbbbbk",
        ".kbbbbwwwwbbbbk.",
        ".kbbbbbbbbbbbbk.",
        "..kbbbbbbbbbbk..",
        "...kkbbbbbbkk...",
        ".....kkkkkk.....",
        "................"
    };

    private static readonly string[] WarningIcon =
    {
        ".......kk.......",
        "......kyyk......",
        "......kyyk......",
        ".....kyyyyk.....",
        ".....kykkyk.....",
        "....kyykkyyk....",
        "....kyykkyyk....",
        "...kyyykkyyyk...",
        "...kyyykkyyyk...",
        "..kyyyykkyyyyk..",
        "..kyyyyyyyyyyk..",
        ".kyyyyykkyyyyyk.",
        ".kyyyyykkyyyyyk.",
        "kyyyyyyyyyyyyyyk",
        "kkkkkkkkkkkkkkkk",
        "................"
    };

    private static readonly string[] ErrorIcon =
    {
        ".....kkkkkk.....",
        "...kkrrrrrrkk...",
        "..krrrrrrrrrrk..",
        ".krrwwrrrrwwrrk.",
        ".krrrwwrrwwrrrk.",
        "krrrrrwwwwrrrrrk",
        "krrrrrrwwrrrrrrk",
        "krrrrrrwwrrrrrrk",
        "krrrrrwwwwrrrrrk",
        "krrrrwwrrwwrrrrk",
        ".krrwwrrrrwwrrk.",
        ".krrrrrrrrrrrrk.",
        "..krrrrrrrrrrk..",
        "...kkrrrrrrkk...",
        ".....kkkkkk.....",
        "................"
    };

    /// <summary>
    /// 모든 스프라이트를 준비해 돌려줍니다. 없는 파일만 새로 그립니다.
    /// </summary>
    public static RetroSprites EnsureSprites()
    {
        LobbyComputerEditorUtility.EnsureFolder(LobbyComputerEditorUtility.ArtFolder);
        return new RetroSprites
        {
            Raised = EnsureBevel("Retro_Raised", raised: true, Face),
            Sunken = EnsureBevel("Retro_Sunken", raised: false, Face),
            Field = EnsureBevel("Retro_Field", raised: false, White),
            TitleGradient = EnsureTitleGradient("Retro_TitleGradient"),
            IconShop = EnsureIcon("Retro_Icon_Shop", ShopIcon),
            IconHelp = EnsureIcon("Retro_Icon_Help", HelpIcon),
            IconGhost = EnsureIcon("Retro_Icon_Ghost", GhostIcon),
            IconInfo = EnsureIcon("Retro_Icon_Info", InfoIcon),
            IconWarning = EnsureIcon("Retro_Icon_Warning", WarningIcon),
            IconError = EnsureIcon("Retro_Icon_Error", ErrorIcon),
            IconTreasure = EnsureIcon("Retro_Icon_Treasure", TreasureIcon),
            IconDebug = EnsureIcon("Retro_Icon_Debug", DebugIcon),
            CoinDisc = EnsureCoinDisc("Retro_CoinDisc"),
            BalancePanel = EnsureBalancePanel("Retro_BalancePanel"),
            BevelOverlay = EnsureBevelOverlay("Retro_BevelOverlay")
        };
    }

    // [잔액] 64x64 금화 원판입니다. 바깥 고리는 짙은 금색, 안쪽 면은 밝은 금색이고, 가장자리와 고리 경계는 1px 안에서 부드럽게 섞어
    // 작게 줄여 써도 계단 없이 둥글게 보이게 합니다. 가운데 $는 TaskbarBalance 생성 코드가 굵은 글자로 얹습니다.
    private static Sprite EnsureCoinDisc(string fileName)
    {
        const int size = 64;
        const float outerRadius = 31f;
        const float faceRadius = 25.5f;
        Color32 ring = new(138, 104, 28, 255);
        Color32 face = new(238, 190, 66, 255);
        Vector2 center = new((size - 1) * 0.5f, (size - 1) * 0.5f);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), center);
                // 고리와 면 사이는 경계 앞뒤 0.5px에서 섞고, 원판 바깥 경계는 투명도로 부드럽게 깎습니다.
                float faceWeight = Mathf.Clamp01(faceRadius + 0.5f - distance);
                Color32 color = Color32.Lerp(ring, face, faceWeight);
                color.a = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(outerRadius + 0.5f - distance));
                pixels[y * size + x] = color;
            }
        }

        return EnsureSprite(fileName, size, size, pixels, Vector4.zero, FilterMode.Bilinear);
    }

    // [잔액] 4x32 회색 패널입니다. 바깥 1px은 밝은 회색(#8C8C8C) 테두리이고, 안쪽은 위 #7A7A7A에서 아래 #3C3C3C로 내려가는 선형 그라데이션입니다.
    // 9-slice 테두리 1px로 늘려 쓰므로 가로로는 색이 그대로 늘어나고 세로 그라데이션은 유지됩니다.
    private static Sprite EnsureBalancePanel(string fileName)
    {
        const int width = 4;
        const int height = 32;
        Color32 border = new(0x8C, 0x8C, 0x8C, 255);
        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            // 텍스처 y=0이 아래쪽이므로 y가 클수록 밝게 칠합니다(아래 0x3C → 위 0x7A).
            byte value = (byte)Mathf.RoundToInt(Mathf.Lerp(0x3C, 0x7A, y / (float)(height - 1)));
            for (int x = 0; x < width; x++)
            {
                bool isEdge = x == 0 || x == width - 1 || y == 0 || y == height - 1;
                pixels[y * width + x] = isEdge ? border : new Color32(value, value, value, 255);
            }
        }

        return EnsureSprite(fileName, width, height, pixels, new Vector4(1f, 1f, 1f, 1f));
    }

    // 8x8 테두리 그림입니다. 바깥 두 줄이 빛(왼쪽 위)과 그림자(오른쪽 아래)이고, 9-slice 테두리 2픽셀로 늘려 씁니다.
    private static Sprite EnsureBevel(string fileName, bool raised, Color32 fill)
    {
        const int size = 8;
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int ring = Mathf.Min(Mathf.Min(x, y), Mathf.Min(size - 1 - x, size - 1 - y));
                // 텍스처 y=0이 아래쪽입니다. 아래·오른쪽 변이 위·왼쪽 변보다 우선해 모서리를 그림자로 칠합니다.
                bool isBottomOrRight = y == ring || x == size - 1 - ring;
                Color32 color = fill;
                if (ring == 0)
                {
                    color = raised
                        ? (isBottomOrRight ? Black : White)
                        : (isBottomOrRight ? White : Shadow);
                }
                else if (ring == 1)
                {
                    color = raised
                        ? (isBottomOrRight ? Shadow : Light)
                        : (isBottomOrRight ? Light : Black);
                }

                pixels[y * size + x] = color;
            }
        }

        return EnsureSprite(fileName, size, size, pixels, new Vector4(2f, 2f, 2f, 2f));
    }

    // 8x8 반투명 테두리입니다. EnsureBevel의 볼록 테두리와 같은 모양이지만 색 대신 흰빛·그림자를 반투명으로 칠해,
    // 어떤 색 위에 겹쳐도 그 색의 밝은 변·어두운 변이 됩니다. 가운데는 투명하고 9-slice 테두리 2픽셀로 늘려 씁니다.
    private static Sprite EnsureBevelOverlay(string fileName)
    {
        const int size = 8;
        Color32 outerLight = new(255, 255, 255, 200);
        Color32 innerLight = new(255, 255, 255, 100);
        Color32 outerShadow = new(0, 0, 0, 200);
        Color32 innerShadow = new(0, 0, 0, 90);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int ring = Mathf.Min(Mathf.Min(x, y), Mathf.Min(size - 1 - x, size - 1 - y));
                bool isBottomOrRight = y == ring || x == size - 1 - ring;
                pixels[y * size + x] = ring switch
                {
                    0 => isBottomOrRight ? outerShadow : outerLight,
                    1 => isBottomOrRight ? innerShadow : innerLight,
                    _ => new Color32(0, 0, 0, 0)
                };
            }
        }

        return EnsureSprite(fileName, size, size, pixels, new Vector4(2f, 2f, 2f, 2f));
    }

    // 왼쪽이 어둡고 오른쪽이 밝은 회색조 그라데이션입니다. RetroWindow가 제목 표시줄 색을 곱해 Win98풍 그라데이션이 됩니다.
    private static Sprite EnsureTitleGradient(string fileName)
    {
        const int width = 64;
        const int height = 4;
        Color32[] pixels = new Color32[width * height];
        for (int x = 0; x < width; x++)
        {
            byte value = (byte)Mathf.RoundToInt(Mathf.Lerp(90f, 255f, x / (float)(width - 1)));
            for (int y = 0; y < height; y++)
            {
                pixels[y * width + x] = new Color32(value, value, value, 255);
            }
        }

        return EnsureSprite(fileName, width, height, pixels, Vector4.zero, FilterMode.Bilinear);
    }

    private static Sprite EnsureIcon(string fileName, string[] rows)
    {
        const int size = 16;
        Color32[] pixels = new Color32[size * size];
        for (int row = 0; row < size; row++)
        {
            string line = row < rows.Length ? rows[row] : string.Empty;
            for (int x = 0; x < size; x++)
            {
                char key = x < line.Length ? line[x] : '.';
                Color32 color = IconPalette.TryGetValue(key, out Color32 paletteColor)
                    ? paletteColor
                    : new Color32(0, 0, 0, 0);
                // 문자표 첫 줄이 그림의 위쪽이므로 텍스처 y를 뒤집어 씁니다.
                pixels[(size - 1 - row) * size + x] = color;
            }
        }

        return EnsureSprite(fileName, size, size, pixels, Vector4.zero);
    }

    private static Sprite EnsureSprite(
        string fileName,
        int width,
        int height,
        Color32[] pixels,
        Vector4 border,
        FilterMode filterMode = FilterMode.Point)
    {
        string path = $"{LobbyComputerEditorUtility.ArtFolder}/{fileName}.png";
        if (!File.Exists(path))
        {
            Texture2D texture = new(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels32(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            // 처음 만들 때만 스프라이트 가져오기 설정을 맞춥니다. 이후 사용자가 바꾼 설정은 덮어쓰지 않습니다.
            if (AssetImporter.GetAtPath(path) is TextureImporter importer)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.filterMode = filterMode;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.spriteBorder = border;
                importer.SaveAndReimport();
            }
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}

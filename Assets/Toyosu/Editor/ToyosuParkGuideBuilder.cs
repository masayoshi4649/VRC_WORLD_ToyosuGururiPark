using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;

/// <summary>豊洲公園から有明方面を向いたとき、遊歩道の左手に六つの水辺案内所を設けます。</summary>
internal static class ToyosuParkGuideBuilder
{
    internal const string RootName = "海沿いの水辺案内所";
    internal const string DataPath = "Survey/水辺案内図.json";
    const string Directory = "Assets/Toyosu/園内案内/";
    const float Width = 1024f, Height = 562f, PhysicalWidth = 2.04f;
    static readonly Color32 Ink = new Color32(30, 59, 61, 255), Sea = new Color32(33, 84, 82, 255),
        Paper = new Color32(247, 246, 233, 255), Muted = new Color32(70, 96, 90, 255),
        Border = new Color32(186, 202, 185, 255), Selected = new Color32(212, 228, 210, 255),
        Brass = new Color32(223, 185, 112, 255);
    static readonly string[] TravelEvents = { "GoToyosuPark", "GoHarumiBridge", "GoToyosuBridge", "GoMarket", "GoTerrace", "GoFujimi" };

    /// <summary>
    /// 地図の東・北距を平面ベクトルに変換します。
    /// 引数 p（JToken）は座標対です。返り値（Vector2）は東・北の順のメートルです。
    /// </summary>
    static Vector2 Pair(JToken p) => new Vector2((float)p[0], (float)p[1]);

    /// <summary>
    /// 下段遊歩道の表示・物理床のうち案内所の位置を支持する面を選びます。
    /// 引数 p（Vector3）は水平位置です。返り値（Vector3）は実際の路面です。
    /// </summary>
    internal static Vector3 Road(Vector3 p)
    {
        var hits = Physics.RaycastAll(new Vector3(p.x, 7.1f, p.z), Vector3.down, 7.1f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        foreach (var hit in hits.OrderBy(h => h.distance))
        {
            string label = hit.collider.name;
            bool ground = label.StartsWith("北東護岸の地表・", StringComparison.Ordinal) ||
                label == "富士見橋手前までの実測地盤" || label == "先端の両翼と護岸を結ぶ歩行面" ||
                label == "赤枠内の歩行面";
            if (ground && hit.normal.y >= .80f) return hit.point;
        }
        throw new InvalidDataException("案内所を支持する下段遊歩道がありません。" + p);
    }

    // ----------------------------------------

    /// <summary>
    /// 実測外周と図面を接続し、各地点に操作面・集計表示・安全な到着点を作ります。
    /// 引数 world（Transform）は地形生成済みの園内原点です。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform world)
    {
        JObject data = JObject.Parse(File.ReadAllText(DataPath));
        var sites = (JArray)data["案内所"];
        if (sites.Count != TravelEvents.Length) throw new InvalidDataException("図面と転移先数が違います。");
        Font font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Toyosu/操作盤/操作盤用ゴシック.ttf");
        var chart = AssetDatabase.LoadAssetAtPath<Texture2D>(Directory + "護岸と集計区画.png");
        var dot = AssetDatabase.LoadAssetAtPath<Texture2D>(Directory + "現在地.png");
        if (!font || !chart || !dot) throw new FileNotFoundException("案内図、現在地印、または案内用書体を確認してください。");
        var root = new GameObject(RootName);
        root.transform.SetParent(world, false);
        var guide = root.AddUdonSharpComponent<ToyosuParkGuide>();
        guide.mapRight = Pair(data["横軸"]);
        guide.mapUp = Pair(data["縦軸"]);
        guide.mapScale = (float)data["縮尺"];
        guide.mapLeft = (float)data["左端"];
        guide.mapTop = (float)data["上端"];
        int count = sites.Count;
        guide.landings = new Transform[count];
        guide.markers = new RectTransform[count];
        guide.boardFaces = new Canvas[count];
        guide.floatingSigns = new Transform[count];
        guide.floatingCounts = new Text[count];
        guide.boardCounts = new Text[count * count];
        guide.mapCounts = new Text[count * count];
        guide.bounds = new Vector4[count];
        guide.polygonEnds = new int[count];
        var points = new List<Vector2>();
        Transform prototype = null;
        Physics.SyncTransforms();
        for (int i = 0; i < count; i++)
        {
            var region = sites[i]["枠"].Select(Pair).ToArray();
            points.AddRange(region);
            guide.polygonEnds[i] = points.Count;
            guide.bounds[i] = new Vector4(region.Min(p => p.x), region.Min(p => p.y), region.Max(p => p.x), region.Max(p => p.y));
            Vector2 pos = Pair(sites[i]["案内板"]), rightBank = Pair(sites[i]["陸側"]);
            Vector3 inward = new Vector3(rightBank.x, 0, rightBank.y).normalized;
            Vector3 foot = Road(new Vector3(pos.x, 0, pos.y));
            var anchor = new GameObject("水辺案内所・" + (string)sites[i]["名称"]).transform;
            anchor.SetParent(root.transform, false);
            anchor.SetPositionAndRotation(foot, Quaternion.LookRotation(inward));
            var landing = new GameObject("園路の到着点").transform;
            landing.SetParent(anchor, false);
            landing.position = Road(foot - inward * 1.85f) + Vector3.up * .055f;
            guide.landings[i] = landing;
            if (!prototype) prototype = Stand(anchor);
            else UnityEngine.Object.Instantiate(prototype, anchor, false);
            Sign(anchor, font, chart, dot, data, sites, i, guide);
        }
        guide.polygonPoints = points.ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(guide);
    }

    /// <summary>
    /// 鋼製の両脚・枠・足元の固定金具を、全案内所に共用できる現寸の部材にまとめます。
    /// 引数 anchor（Transform）は地面の設置点です。返り値（Transform）は組み立てた案内板の筐体です。
    /// </summary>
    static Transform Stand(Transform anchor)
    {
        var kit = new GameObject("案内板の架台").transform;
        kit.SetParent(anchor, false);
        var steel = new Material(Shader.Find("Standard")) { color = new Color(.11f, .19f, .19f) };
        steel.SetFloat("_Metallic", .45f);
        steel.SetFloat("_Glossiness", .36f);
        steel.EnableKeyword("_EMISSION");
        steel.SetColor("_EmissionColor", new Color(.012f, .022f, .021f));
        var mesh = new ToyosuMesh();
        mesh.Box(Vector3.up * 1.32f, Vector3.right * 1.045f, Vector3.up * .584f, Vector3.forward * .049f);
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 basePoint = Vector3.right * side * .76f;
            mesh.Box(basePoint + Vector3.forward * .038f + Vector3.up * .40f,
                Vector3.right * .045f, Vector3.up * .43f, Vector3.forward * .052f);
            mesh.Box(basePoint + Vector3.up * .018f, Vector3.right * .095f, Vector3.up * .021f, Vector3.forward * .086f);
        }
        mesh.Save(kit, "水辺案内板の脚と鋼枠", ToyosuWorld.Store(steel, "水辺案内板の青緑の鋼枠"), true);
        return kit;
    }

    // ----------------------------------------

    /// <summary>
    /// 実寸に対して一定の解像度を持つ案内用キャンバスを用意します。
    /// 引数 parent（Transform）、name（string）、size（Vector2）、position（Vector3）、width（float）、operable（bool）は親・名前・画素寸法・原点・実幅・操作の有無です。
    /// 返り値（RectTransform）は描画面です。
    /// </summary>
    static RectTransform CanvasAt(Transform parent, string name, Vector2 size, Vector3 position, float width, bool operable)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.localPosition = position;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * (width / size.x);
        go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
        if (operable)
        {
            go.AddComponent<GraphicRaycaster>();
            go.AddComponent<VRCUiShape>();
            var hit = go.GetComponent<BoxCollider>();
            if (!hit) hit = go.AddComponent<BoxCollider>();
            hit.isTrigger = true;
            hit.size = new Vector3(size.x, size.y, 1);
            hit.center = Vector3.forward * .5f;
        }
        return rect;
    }

    /// <summary>
    /// 枠色、文字と現在地印を共通化し、対象区画だけ見分けられる案内面にします。
    /// 引数 anchor（Transform）、font（Font）、chart・dot（Texture2D）、data（JObject）、sites（JArray）、index（int）、guide（ToyosuParkGuide）は設置点・書体・図・現在地印・作図設定・区画・地点番号・運転装置です。
    /// 返り値はありません（void）。
    /// </summary>
    static void Sign(Transform anchor, Font font, Texture2D chart, Texture2D dot, JObject data, JArray sites,
        int index, ToyosuParkGuide guide)
    {
        var face = CanvasAt(anchor, "現在地と行き先", new Vector2(Width, Height), new Vector3(0, 1.32f, -.051f), PhysicalWidth, true);
        guide.boardFaces[index] = face.GetComponent<Canvas>();
        Background(face, "象牙色の地", 0, 0, Width, Height, Paper);
        Background(face, "見出しの帯", 0, 0, Width, 86, Ink);
        Background(face, "見出しの縁", 0, 0, 8, 86, Brass);
        Caption(face, font, "豊洲ぐるり公園", 27, 7, 260, 23, 17, Selected);
        Caption(face, font, "水辺案内図", 24, 27, 520, 53, 38, Paper);
        Caption(face, font, "この案内所", 692, 9, 270, 24, 16, Selected);
        Caption(face, font, (index + 1) + "　" + (string)sites[index]["名称"], 690, 32, 310, 43, 29, Paper);
        var map = ToyosuShowPanel.Area(face, "実測した歩行域と六区画", 24, 119, (float)data["幅"], (float)data["高さ"]);
        var image = map.gameObject.AddComponent<RawImage>();
        image.texture = chart;
        image.raycastTarget = false;
        Caption(face, font, "歩ける区間　約2.30 km", 24, 87, 530, 32, 20, Ink);
        Caption(face, font, "行き先を選んで移動", 689, 87, 310, 33, 22, Ink);
        var target = UdonSharpEditorUtility.GetBackingUdonBehaviour(guide);
        for (int row = 0; row < sites.Count; row++)
        {
            Vector2 pin = Pair(sites[row]["地図番号"]);
            Background(map, "枠内人数の地", pin.x + 11, pin.y - 8, 32, 16, Paper);
            var amount = Caption(map, font, "0人", pin.x + 11, pin.y - 9, 32, 18, 12, Ink);
            amount.alignment = TextAnchor.MiddleCenter;
            guide.mapCounts[index * sites.Count + row] = amount;
            Row(face, font, target, sites, row, index, guide);
        }
        var marker = ToyosuShowPanel.Area(map, "あなたの現在地", 0, 0, 13, 13);
        marker.pivot = new Vector2(.5f, .5f);
        var mark = marker.gameObject.AddComponent<RawImage>();
        mark.texture = dot;
        mark.raycastTarget = false;
        Vector2 board = Pair(sites[index]["案内板"]);
        marker.anchoredPosition = new Vector2((Vector2.Dot(board, guide.mapRight) - guide.mapLeft) * guide.mapScale,
            (Vector2.Dot(board, guide.mapUp) - guide.mapTop) * guide.mapScale);
        guide.markers[index] = marker;
        var key = ToyosuShowPanel.Area(face, "現在地印の凡例", 24, 515, 18, 18).gameObject.AddComponent<RawImage>();
        key.texture = dot;
        key.raycastTarget = false;
        Caption(face, font, "現在地　　色の枠内にいる人数を表示", 48, 507, 610, 31, 18, Ink);
        Caption(face, font, "地図　国土地理院ベクトルタイルを加工", 24, 537, 620, 19, 12, Muted);

        // ----------------------------------------
        var floating = CanvasAt(anchor, "区画の浮遊人数表示", new Vector2(270, 77), new Vector3(0, 2.20f, -.045f), .92f, false);
        Background(floating, "人数札の地", 0, 0, 270, 77, Ink);
        Background(floating, "人数札の縁", 0, 0, 5, 77, Brass);
        var name = Caption(floating, font, (index + 1) + "　" + (string)sites[index]["名称"], 8, 3, 254, 31, 20, Selected);
        name.alignment = TextAnchor.MiddleCenter;
        var total = Caption(floating, font, "このエリアに 0 人", 8, 30, 254, 42, 28, Paper);
        total.alignment = TextAnchor.MiddleCenter;
        guide.floatingCounts[index] = total;
        guide.floatingSigns[index] = floating;
    }

    /// <summary>
    /// 図の番号と同じ行き先・人数・移動操作を一行に配置します。
    /// 引数 face（Transform）、font（Font）、target（UdonBehaviour）、sites（JArray）、row・index（int）、guide（ToyosuParkGuide）は画面・書体・操作先・区画・行・現地点・装置です。
    /// 返り値はありません（void）。
    /// </summary>
    static void Row(Transform face, Font font, UdonBehaviour target, JArray sites, int row, int index, ToyosuParkGuide guide)
    {
        string name = (string)sites[row]["名称"];
        bool here = row == index;
        var plate = ToyosuShowPanel.Surface(face, "転移・" + name, 689, 125 + row * 65, 310, 58,
            here ? Selected : new Color32(231, 236, 222, 255));
        var inside = plate.rectTransform;
        Background(inside, "行の下線", 0, 56, 310, 2, Border);
        var button = plate.gameObject.AddComponent<Button>();
        button.targetGraphic = plate;
        button.interactable = !here;
        var colors = button.colors;
        colors.disabledColor = Color.white;
        colors.highlightedColor = new Color(.80f, .94f, .88f);
        colors.pressedColor = new Color(.55f, .80f, .75f);
        button.colors = colors;
        var navigation = button.navigation;
        navigation.mode = Navigation.Mode.None;
        button.navigation = navigation;
        ToyosuShowPanel.Wire(button, target, TravelEvents[row]);
        var nr = Background(inside, "区画番号の地", 8, 13, 29, 30, Sea);
        var n = Caption(nr.rectTransform, font, (row + 1).ToString(), 0, -1, 29, 31, 21, Paper);
        n.alignment = TextAnchor.MiddleCenter;
        Caption(inside, font, name, 46, 5, 171, 47, 23, Ink);
        var text = Caption(inside, font, "0人", 209, 4, 57, 48, 22, Sea);
        text.alignment = TextAnchor.MiddleRight;
        guide.boardCounts[index * sites.Count + row] = text;
        var direction = Caption(inside, font, here ? "ここ" : "→", 268, 4, 38, 48, here ? 15 : 22, Muted);
        direction.alignment = TextAnchor.MiddleCenter;
    }

    /// <summary>
    /// 入力を遮らない図面の色面を配置します。
    /// 引数 parent（Transform）、name（string）、x・y・w・h（float）、color（Color）は親・名称・左上矩形・色です。返り値（Image）は色面です。
    /// </summary>
    static Image Background(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var item = ToyosuShowPanel.Surface(parent, name, x, y, w, h, color);
        item.raycastTarget = false;
        return item;
    }

    /// <summary>
    /// 見出しや人数の文字を一行で描く枠を作ります。
    /// 引数 parent（Transform）、font（Font）、value（string）、x・y・w・h（float）、size（int）、color（Color）は親・書体・内容・矩形・文字寸法・色です。返り値（Text）は文字要素です。
    /// </summary>
    static Text Caption(Transform parent, Font font, string value, float x, float y, float w, float h, int size, Color color)
    {
        var label = ToyosuShowPanel.Label(parent, font, value, x, y, w, h, size, color);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        return label;
    }
}

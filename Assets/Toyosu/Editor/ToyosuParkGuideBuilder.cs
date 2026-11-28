using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>呼び出した人の前にだけ表示する、水辺の実測区画・人数・現在地の案内図を作ります。</summary>
internal static class ToyosuParkGuideBuilder
{
    internal const string RootName = "個人用の水辺案内図";
    internal const string DataPath = "Survey/水辺案内図.json";
    const string Directory = "Assets/Toyosu/園内案内/";
    internal const float Width = 1024f, Height = 562f, PhysicalWidth = 1.12f;

    /// <summary>
    /// 数値二つの図面座標を読み込みます。
    /// 引数 p（JToken）は数値の組。返り値（Vector2）は入力順の座標です。
    /// </summary>
    static Vector2 Pair(JToken p) => new Vector2((float)p[0], (float)p[1]);

    /// <summary>
    /// 図面の東・北距をUnityの地表位置に直します。
    /// 引数 p（JToken）は水平座標。返り値（Vector3）は高さゼロの平面位置です。
    /// </summary>
    static Vector3 World(JToken p) => new Vector3((float)p[0], 0, (float)p[1]);

    /// <summary>
    /// 下段遊歩道の表示・物理床のうち各区画の着地点を支持する面を選びます。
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
        throw new InvalidDataException("転移先を支持する下段遊歩道がありません。" + p);
    }

    // ----------------------------------------

    /// <summary>
    /// 新規取得した環境や旧版のキャッシュでも、シーンから参照する地図とテントの実行用プログラムを保存します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    internal static void PreparePrograms()
    {
        UdonSharpCompilerV1.CompileSync();
        foreach (Type type in new[]{typeof(ToyosuParkGuide),typeof(ToyosuGuideMapArea),typeof(ToyosuGuidePairWitness),typeof(ToyosuTentRooms)})
        {
            UdonSharpProgramAsset source = UdonSharpEditorUtility.GetUdonSharpProgramAsset(type);
            var binary = source ? source.GetSerializedUdonProgramAsset() : null;
            if (!binary || binary.RetrieveProgram()==null) throw new InvalidDataException("実行用プログラムを準備できません。"+type.Name);
            EditorUtility.SetDirty(binary);
            AssetDatabase.SaveAssetIfDirty(binary);
            AssetDatabase.SaveAssetIfDirty(source);
        }
    }

    /// <summary>
    /// 園内一枚の地図で、各区画の歩行境界・入力面・人数と安全な移動先を結びます。
    /// 引数 world（Transform）は地形・テント設備のあるシーンの地理原点。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform world)
    {
        PreparePrograms();
        JObject data = JObject.Parse(File.ReadAllText(DataPath));
        var panels = (JArray)data["図"];
        var zones = (JArray)data["区画"];
        var tentRooms = world.GetComponentInChildren<ToyosuTentRooms>(true);
        if (!tentRooms || tentRooms.rooms.Length != 2 || panels.Count != 1 || zones.Count <= tentRooms.rooms.Length)
            throw new InvalidDataException("案内図の区画またはテント設備が用意できていません。");
        Font font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Toyosu/操作盤/操作盤用ゴシック.ttf");
        var chart = AssetDatabase.LoadAssetAtPath<Texture2D>(Directory + "護岸と集計区画.png");
        var dot = AssetDatabase.LoadAssetAtPath<Texture2D>(Directory + "現在地.png");
        if (!font || !chart || !dot) throw new FileNotFoundException("案内図、現在地印、または案内用書体がありません。");
        var root = new GameObject(RootName);
        root.transform.SetParent(world, false);
        var guide = root.AddUdonSharpComponent<ToyosuParkGuide>();
        guide.tentRooms = tentRooms;
        guide.tentEntrances = tentRooms.lockExits;
        guide.landings = new Transform[zones.Count];
        guide.mapCounts = new Text[zones.Count];
        guide.mapAreas = new ToyosuGuideMapArea[zones.Count];
        JToken panel = panels[0], rect = panel["矩形"];
        Vector2 x = Pair(panel["横軸"]), y = Pair(panel["縦軸"]);
        guide.mapAxes = new Vector4(x.x,x.y,y.x,y.y);
        guide.mapView = new Vector4((float)panel["左端"],(float)panel["上端"],(float)panel["縮尺"],0);
        guide.mapRect = new Vector4((float)rect[0],(float)rect[1],(float)rect[2],(float)rect[3]);

        // ----------------------------------------
        Physics.SyncTransforms();
        int outdoor = zones.Count - tentRooms.rooms.Length;
        guide.bounds = new Vector4[outdoor];
        guide.polygonEnds = new int[outdoor];
        var points = new List<Vector2>();
        var surfaces = new Mesh[zones.Count];
        for (int i = 0; i < zones.Count; i++)
        {
            JToken zone = zones[i];
            Vector3 target = World(zone["到着点"]);
            Vector3 inward = World(zone["陸側"]).normalized;
            if (i < outdoor)
            {
                Vector2[] ring = zone["枠"].Select(Pair).ToArray();
                points.AddRange(ring);
                guide.polygonEnds[i] = points.Count;
                guide.bounds[i] = new Vector4(ring.Min(p=>p.x),ring.Min(p=>p.y),ring.Max(p=>p.x),ring.Max(p=>p.y));
                target = Road(target) + Vector3.up * .055f;
            }
            else
            {
                var room = ToyosuTentRoom.Get(i - outdoor);
                target.y = room.Root.position.y + .05f;
            }
            var landing = new GameObject("区画の到着点 " + (i+1).ToString("00")).transform;
            landing.SetParent(root.transform, false);
            landing.SetPositionAndRotation(target, Quaternion.LookRotation(inward));
            guide.landings[i] = landing;
            surfaces[i] = TouchMesh(zone["押下面"], i);
        }
        guide.polygonPoints = points.ToArray();
        var board = new GameObject("呼び出した地図").transform;
        board.SetParent(root.transform,false);
        guide.boardRoot = board;
        Sign(board, font, chart, dot, zones, surfaces, guide);
        CreateHint(root.transform,font,guide);
        board.gameObject.SetActive(false);
        UdonSharpEditorUtility.CopyProxyToUdon(guide);
    }

    /// <summary>
    /// 三角形分割した図の形状から、隣の区画やテントの穴を押したときに反応しない入力面を作ります。
    /// 引数 faces（JToken）は左上基準の三角形列、zone（int）は区画番号。返り値（Mesh）は個人地図の実寸の操作面です。
    /// </summary>
    static Mesh TouchMesh(JToken faces, int zone)
    {
        var vertices = new List<Vector3>();
        var indices = new List<int>();
        foreach (var face in faces)
        {
            var triangle = face["点"].Select(Pair).ToArray();
            if (triangle.Length != 3) throw new InvalidDataException("案内図の操作面を三角形に分けてください。");
            int a = vertices.Count;
            foreach (var p in triangle)
                vertices.Add(new Vector3(p.x - Width*.5f, Height*.5f - p.y, 0) * (PhysicalWidth/Width));
            Vector3 normal = Vector3.Cross(vertices[a+1]-vertices[a], vertices[a+2]-vertices[a]);
            if (Mathf.Abs(normal.z) < 1e-10f) continue;
            indices.Add(a);
            indices.Add(normal.z < 0 ? a+1 : a+2);
            indices.Add(normal.z < 0 ? a+2 : a+1);
        }
        var mesh = new Mesh();
        mesh.SetVertices(vertices);
        mesh.SetTriangles(indices,0);
        mesh.RecalculateBounds();
        return ToyosuWorld.Store(mesh, "案内図で押せる区画" + (zone+1).ToString("00"));
    }

    // ----------------------------------------

    /// <summary>
    /// 園路、テントと人数表示に重なる入力面を、VRのコントローラーとデスクトップの照準に公開します。
    /// 引数 anchor（Transform）は設置点、font（Font）は数字の書体、chart・dot（Texture2D）は地図・現在地印、
    /// zones（JArray）は図面、surfaces（Mesh[]）は入力面、guide（ToyosuParkGuide）は集計装置です。返り値はありません。
    /// </summary>
    static void Sign(Transform anchor, Font font, Texture2D chart, Texture2D dot, JArray zones, Mesh[] surfaces,
        ToyosuParkGuide guide)
    {
        var faceObject = new GameObject("実測案内図",typeof(RectTransform),typeof(Canvas));
        var face = (RectTransform)faceObject.transform;
        face.SetParent(anchor,false);
        face.localPosition = Vector3.zero;
        face.sizeDelta = new Vector2(Width,Height);
        face.localScale = Vector3.one * (PhysicalWidth/Width);
        var canvas = faceObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        faceObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2;
        guide.boardFace = canvas;
        var map = ToyosuShowPanel.Area(face,"地図",0,0,Width,Height);
        var drawing = map.gameObject.AddComponent<RawImage>();
        drawing.texture = chart;
        drawing.raycastTarget = false;
        for (int i = 0; i < zones.Count; i++)
        {
            Vector2 center = Pair(zones[i]["人数位置"]);
            var number = ToyosuShowPanel.Label(map,font,"0人",center.x-31f,center.y-16f,62,32,24,new Color32(10,31,35,255));
            number.alignment = TextAnchor.MiddleCenter;
            number.fontStyle = FontStyle.Bold;
            number.horizontalOverflow = HorizontalWrapMode.Overflow;
            var surround = number.gameObject.AddComponent<Outline>();
            surround.effectColor = new Color(1f,.99f,.93f,.90f);
            surround.effectDistance = new Vector2(1.3f,-1.3f);
            guide.mapCounts[i] = number;
            var patch = new GameObject("地図上の区画 " + (i+1).ToString("00"));
            patch.transform.SetParent(anchor,false);
            patch.transform.localPosition = Vector3.zero;
            patch.layer = LayerMask.NameToLayer("Walkthrough");
            patch.AddComponent<MeshCollider>().sharedMesh = surfaces[i];
            var area = patch.AddUdonSharpComponent<ToyosuGuideMapArea>();
            area.guide = guide;
            area.area = i;
            UdonSharpEditorUtility.CopyProxyToUdon(area);
            var udon = UdonSharpEditorUtility.GetBackingUdonBehaviour(area);
            udon.interactText = "移動";
            udon.proximity = 2.5f;
            guide.mapAreas[i] = area;
        }
        guide.marker = MakeMarker(map,dot,"現在地",21f);

        // ----------------------------------------
        var tab = ToyosuShowPanel.Surface(face,"閉じるボタンの地",Width-46,0,46,36,new Color32(43,65,68,255));
        tab.raycastTarget = false;
        var cross = ToyosuShowPanel.Label(tab.rectTransform,font,"×",0,-1f,46,36,29,Color.white);
        cross.alignment = TextAnchor.MiddleCenter;
        var close = new GameObject("地図を閉じる");
        close.transform.SetParent(anchor,false);
        close.transform.localPosition = new Vector3((Width*.5f-23)*PhysicalWidth/Width,
            (Height*.5f-18)*PhysicalWidth/Width,-.008f);
        close.layer = LayerMask.NameToLayer("Walkthrough");
        close.AddComponent<BoxCollider>().size = new Vector3(46*PhysicalWidth/Width,36*PhysicalWidth/Width,.005f);
        guide.closeButton = close.AddUdonSharpComponent<ToyosuGuideMapArea>();
        guide.closeButton.area = -1;
        guide.closeButton.guide = guide;
        UdonSharpEditorUtility.CopyProxyToUdon(guide.closeButton);
        var closer = UdonSharpEditorUtility.GetBackingUdonBehaviour(guide.closeButton);
        closer.interactText = "閉じる";
        closer.proximity = 2.5f;
    }

    /// <summary>
    /// ピンの先端が実際の現在地座標を指すよう、地図の上に透明画像を置きます。
    /// 引数 map（RectTransform）は親、icon（Texture2D）はピン、label（string）は名、width（float）は幅です。返り値は位置を更新するRectTransformです。
    /// </summary>
    static RectTransform MakeMarker(RectTransform map,Texture2D icon,string label,float width)
    {
        var marker=ToyosuShowPanel.Area(map,label,0,0,width,width*1.25f);
        marker.pivot=new Vector2(.5f,0f);
        var drawing=marker.gameObject.AddComponent<RawImage>();
        drawing.texture=icon;
        drawing.raycastTarget=false;
        marker.anchoredPosition=Vector2.zero;
        marker.SetAsFirstSibling();
        return marker;
    }

    /// <summary>
    /// 初回だけ目線の少し下に出る、操作方法一行の説明を作ります。
    /// 引数 parent（Transform）はワールドの案内装置、font（Font）は説明の書体、
    /// guide（ToyosuParkGuide）は表示タイミングを制御する装置。返り値はありません。
    /// </summary>
    static void CreateHint(Transform parent, Font font, ToyosuParkGuide guide)
    {
        var holder = new GameObject("最初の操作ヒント").transform;
        holder.SetParent(parent,false);
        var item = new GameObject("操作の表示",typeof(RectTransform),typeof(Canvas),typeof(CanvasGroup));
        var face = (RectTransform)item.transform;
        face.SetParent(holder,false);
        face.localScale = Vector3.one*.0011f;
        face.sizeDelta = new Vector2(360,48);
        item.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        item.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2;
        var band = ToyosuShowPanel.Surface(face,"半透明の地",0,0,360,48,new Color(.055f,.09f,.10f,.85f));
        band.raycastTarget = false;
        var label = ToyosuShowPanel.Label(face,font,"E　地図を呼び出す",4,0,352,48,21,Color.white);
        label.alignment = TextAnchor.MiddleCenter;
        guide.hintRoot = holder;
        guide.hintText = label;
        guide.hintFade = item.GetComponent<CanvasGroup>();
        holder.gameObject.SetActive(false);
    }
}

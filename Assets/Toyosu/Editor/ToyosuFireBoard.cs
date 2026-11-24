using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;
using static ToyosuShowPanel;

/// <summary>花火を切り替える銘板を組み立てます。</summary>
internal static class ToyosuFireBoard
{
    static readonly Color Pearl = new Color32(225, 244, 241, 255);

    /// <summary>
    /// 青磁色に光る菊花を彫った銘板に共通スイッチを配線します。
    /// 引数 canvas（RectTransform）は鉄板の表面、font（Font）は本文書体、root（Transform）は公園原点です。
    /// 返り値はありません（void）。
    /// </summary>
    internal static void Build(RectTransform canvas, Font font, Transform root)
    {
        Engraving(canvas, "夜紺の菊花と水紋", 0, 0, 1080, 456, -1);
        var mincho = AssetDatabase.LoadAssetAtPath<Font>("Assets/Toyosu/操作盤/花火銘板の明朝.ttf");
        var title = Label(canvas, mincho ? mincho : font, "花火", 352, 63, 340, 172, 104, Pearl);
        title.verticalOverflow = VerticalWrapMode.Overflow;
        var sw = Hit(canvas, FireName, 713, 83, 302, 250);
        var lit = Engraving(sw.transform, "点灯時のつまみ", 27, 14, 248, 113, 1);
        var off = Engraving(sw.transform, "消灯時のつまみ", 27, 14, 248, 113, 0);
        lit.SetActive(false);
        var state = Label(sw.transform, font, "OFF", 0, 135, 302, 67, 43, Pearl);
        state.alignment = TextAnchor.MiddleCenter;
        var show = ToyosuFireworks.Build(root, sw.gameObject);
        show.switchLabel = state;
        show.switchOn = lit;
        show.switchOff = off;
        UdonSharpEditorUtility.CopyProxyToUdon(show);
        Wire(sw, UdonSharpEditorUtility.GetBackingUdonBehaviour(show), nameof(ToyosuFireworkShow.ToggleFromPanel));
    }

    // ----------------------------------------
    /// <summary>
    /// 鉄板の菊花模様またはトグルを単一の印刷面として取り付けます。
    /// 引数 parent（Transform）は親、name（string）は名称、x・y・w・h（float）は矩形、state（int）は意匠指定です。
    /// 返り値（GameObject）は切替可能な表示面です。
    /// </summary>
    static GameObject Engraving(Transform parent, string name, float x, float y, float w, float h, int state)
    {
        var face = Area(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
        var material = new Material(Shader.Find("Toyosu/花火盤の彫刻"));
        material.SetFloat("_Switch", state);
        face.material = ToyosuWorld.Store(material, name);
        face.raycastTarget = false;
        return face.gameObject;
    }

    /// <summary>
    /// 色付きの点灯状態と独立した押下領域を作ります。
    /// 引数 parent（Transform）は親、name（string）は名称、x・y・w・h（float）は矩形です。
    /// 返り値（Button）はVRポインターとデスクトップ両方に応じるボタンです。
    /// </summary>
    static Button Hit(Transform parent, string name, float x, float y, float w, float h)
    {
        var face = Surface(parent, name, x, y, w, h, Color.white);
        var b = face.gameObject.AddComponent<Button>();
        b.targetGraphic = face;
        var colors = b.colors;
        colors.normalColor = new Color(0,0,0,0);
        colors.highlightedColor = new Color(.37f,.76f,.84f,.15f);
        colors.selectedColor = colors.highlightedColor;
        colors.pressedColor = new Color(.43f,.86f,.90f,.25f);
        b.colors = colors;
        face.canvasRenderer.SetColor(colors.normalColor);
        b.navigation = new Navigation { mode = Navigation.Mode.None };
        return b;
    }
}

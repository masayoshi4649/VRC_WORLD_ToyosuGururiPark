using System;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;
using VRC.SDK3.Components;
using VRC.Udon;

/// <summary>上段広場の隣り合う斜め柵に、動画と花火の専用鋼板を掛けます。</summary>
internal static class ToyosuShowPanel
{
    internal const string RailName = "南西の斜め柵・海上上映操作盤";
    internal const string FireRailName = "南西の斜め柵・花火スイッチ盤";
    internal const string FireName = "花火スイッチ";
    const string FontPath = "Assets/Toyosu/操作盤/操作盤用ゴシック.ttf";
    const float CanvasWidth = 1080;
    const float CanvasHeight = 456;

    /// <summary>
    /// 測量された隣り合う支柱の間に鋼板、固定金具と操作面の基準点を配置します。
    /// 引数 root（Transform）は公園原点、p・q（Vector3）は支柱脚の世界座標、fire（bool）は花火側の指定です。返り値はありません（void）。
    /// </summary>
    internal static void MarkSpan(Transform root, Vector3 p, Vector3 q, bool fire)
    {
        var anchor = new GameObject(fire ? FireRailName : RailName).transform;
        anchor.SetParent(root, false);
        var land = Vector3.Cross((q - p).normalized, Vector3.up);
        anchor.SetPositionAndRotation((p + q) * .5f + Vector3.up * .49f, Quaternion.LookRotation(-land));
        float width = Vector3.Distance(p, q) - .07f;
        float height = width * CanvasHeight / CanvasWidth;
        var body = new ToyosuMesh();
        body.Box(Vector3.zero, Vector3.right * (width / 2), Vector3.up * (height / 2), Vector3.forward * .018f);
        foreach (int side in new[] { -1, 1 })
        {
            body.Box(Vector3.right * side * (width / 2 + .013f), Vector3.right * .035f, Vector3.up * .30f, Vector3.forward * .027f);
        }
        body.Save(anchor, "斜め柵の焼付塗装鋼板", Metal("操作盤の青墨色の鋼板", new Color(.17f,.21f,.23f),.48f));
        var fasteners = new ToyosuMesh();
        foreach (int x in new[] { -1, 1 })
            foreach (int y in new[] { -1, 1 })
            {
                var at = new Vector3(x * (width / 2 - .026f), y * (height / 2 - .026f), -.019f);
                fasteners.Box(at, Vector3.right*.009f, Vector3.up*.009f, Vector3.forward*.006f);
            }
        fasteners.Save(anchor, "鉄板の四隅の留め金", Metal("操作盤のステンレス", new Color(.51f,.53f,.54f),.62f));

        // ----------------------------------------
        var canvas = new GameObject("柵の操作面",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster),typeof(VRCUiShape));
        var rect = (RectTransform)canvas.transform;
        rect.SetParent(anchor,false);
        rect.localPosition = Vector3.back * .023f;
        rect.sizeDelta = new Vector2(CanvasWidth,CanvasHeight);
        rect.localScale = Vector3.one * (width / CanvasWidth);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        var collider = canvas.GetComponent<BoxCollider>();
        if (!collider) collider = canvas.AddComponent<BoxCollider>();
        collider.size = new Vector3(CanvasWidth, CanvasHeight, 1);
        collider.center = Vector3.forward * .5f;
        collider.isTrigger = true;
        canvas.layer = root.gameObject.layer;
    }

    /// <summary>
    /// 金属の仕上げを編集可能な材質として保存します。
    /// 引数 name（string）は材質名、color（Color）は塗色、metal（float）は金属性。返り値は保存したMaterialです。
    /// </summary>
    static Material Metal(string name, Color color, float metal)
    {
        var m = new Material(Shader.Find("Standard")) { color = color };
        m.SetFloat("_Metallic",metal);
        m.SetFloat("_Glossiness",.42f);
        return ToyosuWorld.Store(m,name);
    }

    // ----------------------------------------

    /// <summary>
    /// 二つの柵にそれぞれの操作面を取り付け、動画・花火・出典表示を接続します。
    /// 引数 root（Transform）は公園原点です。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform root)
    {
        var film = root.Find(RailName);
        var fire = root.Find(FireRailName);
        var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        if (!film || !fire || !font) throw new InvalidOperationException("柵の操作盤または日本語書体を読み込めません。");
        var videoCanvas = (RectTransform)film.GetComponentInChildren<Canvas>().transform;
        var fireCanvas = (RectTransform)fire.GetComponentInChildren<Canvas>().transform;
        ToyosuPlayerPanel.Build(videoCanvas, font, root, ToyosuDroneStage.Build(root));
        ToyosuFireBoard.Build(fireCanvas, font, root);

        // ----------------------------------------
        var readable = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat");
        if (readable)
            foreach (var canvas in new[] { videoCanvas, fireCanvas })
                foreach (var element in canvas.GetComponentsInChildren<Graphic>(true))
                    if (element.material == element.defaultMaterial && !(element is Text))
                        element.material = readable;
    }
    /// <summary>
    /// ボタンの標準選択イベントからUdonの公開操作を呼ぶようシーンに保存します。
    /// 引数 button（Button）は入力先、target（UdonBehaviour）は実行先、method（string）はイベント名。返り値はありません（void）。
    /// </summary>
    internal static void Wire(Button button,UdonBehaviour target,string method)
    {
        UnityEventTools.AddStringPersistentListener(button.onClick,target.SendCustomEvent,method);
    }

    // ----------------------------------------

    /// <summary>
    /// 左上から測った座標にUI要素の矩形を作ります。
    /// 引数 parent（Transform）は親、name（string）は名前、x・y・w・h（float）は矩形。返り値はRectTransformです。
    /// </summary>
    internal static RectTransform Area(Transform parent,string name,float x,float y,float w,float h)
    {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
        rect.SetParent(parent,false);
        rect.gameObject.layer=parent.gameObject.layer;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(x,-y);
        rect.sizeDelta=new Vector2(w,h);
        return rect;
    }

    /// <summary>
    /// 指定矩形に単色面を配置します。
    /// 引数 parent（Transform）、name（string）、位置寸法x・y・w・h（float）、塗色（Color）。返り値はImageです。
    /// </summary>
    internal static Image Surface(Transform parent,string name,float x,float y,float w,float h,Color color)
    {
        var image=Area(parent,name,x,y,w,h).gameObject.AddComponent<Image>();
        image.color=color;
        return image;
    }

    /// <summary>
    /// 指定矩形に日本語の表示を配置します。
    /// 引数 parent（Transform）、font（Font）、caption（string）、位置寸法x・y・w・h（float）、size（int）、文字色（Color）。返り値はTextです。
    /// </summary>
    internal static Text Label(Transform parent,Font font,string caption,float x,float y,float w,float h,int size,Color color)
    {
        var text=Area(parent,caption,x,y,w,h).gameObject.AddComponent<Text>();
        text.font=font;
        text.fontSize=size;
        text.text=caption;
        text.color=color;
        text.alignment=TextAnchor.MiddleLeft;
        text.supportRichText=false;
        text.horizontalOverflow=HorizontalWrapMode.Wrap;
        text.verticalOverflow=VerticalWrapMode.Truncate;
        text.raycastTarget=false;
        return text;
    }
}

using System;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;
using VRC.SDK3.Components;
using VRC.Udon;

/// <summary>上段広場の西向きの柵、花火用の柵とテント内に操作面を取り付けます。</summary>
internal static class ToyosuShowPanel
{
    internal const string RailName = "上段西側の柵・海上上映操作盤";
    internal const string InputRailName = "上段西側の柵・動画URL入力";
    internal const string ToolsName = "南西の斜め柵・Ｖペン";
    internal const string SparklerRailName = "南西の斜め柵・ススキ花火";
    internal const string FireRailName = "南西の斜め柵・花火スイッチ盤";
    internal const string FireName = "花火スイッチ";
    const string FontPath = "Assets/Toyosu/操作盤/操作盤用ゴシック.ttf";
    const float CanvasWidth = 1080;
    const float CanvasHeight = 456;

    /// <summary>
    /// 測量された隣り合う支柱の間に鋼板、固定金具と操作面の基準点を配置します。
    /// 引数 root（Transform）は公園原点、p・q（Vector3）は支柱脚の世界座標、name（string）は盤名です。返り値はvoidです。
    /// </summary>
    internal static void MarkSpan(Transform root, Vector3 p, Vector3 q, string name)
    {
        var anchor = new GameObject(name).transform;
        anchor.SetParent(root, false);
        var land = Vector3.Cross((q - p).normalized, Vector3.up);
        var center=(p + q) * .5f + Vector3.up * .49f;
        anchor.SetPositionAndRotation(center+land*(name==FireRailName ? 0f : .059f), Quaternion.LookRotation(-land));
        float width = Vector3.Distance(p, q) - .07f;
        bool rack=name==ToolsName || name==SparklerRailName;
        if (!rack) Mount(anchor,width,true);
        if (name==FireRailName) return;

        // 鋼板を既設の柵柱へ締め付けます。正面はすべて広場側です。
        var clips=new ToyosuMesh();
        foreach (int side in new[]{-1,1})
            foreach (float height in new[]{-.28f,.28f})
            {
                var at=new Vector3(side*(width/2+.035f),height,.06f);
                clips.Box(at,Vector3.right*.051f,Vector3.up*.022f,Vector3.forward*.043f);
                clips.Box(at+Vector3.back*.04f,Vector3.right*.085f,Vector3.up*.018f,Vector3.forward*.014f);
            }
        clips.Save(anchor,rack ? "南西の柵柱を抱く金具" : "上段西側の柵柱を抱く金具",Metal("操作盤のステンレス",new Color(.51f,.53f,.54f),.62f));
    }

    /// <summary>
    /// 柵やテント内のアンカーへ金属盤・操作面を取り付けます。
    /// 引数 anchor（Transform）は中心、width（float）は幅、clamps（bool）は支柱金具の有無。返り値はRectTransformです。
    /// </summary>
    static RectTransform Mount(Transform anchor,float width,bool clamps)
    {
        float height = width * CanvasHeight / CanvasWidth;
        var body = new ToyosuMesh();
        body.Box(Vector3.zero, Vector3.right * (width / 2), Vector3.up * (height / 2), Vector3.forward * .018f);
        if (clamps) foreach (int side in new[] { -1, 1 })
        {
            body.Box(Vector3.right * side * (width / 2 + .013f), Vector3.right * .035f, Vector3.up * .30f, Vector3.forward * .027f);
        }
        string part=clamps ? (anchor.name==FireRailName ? "斜め柵の" : "上段西側の柵の") : "室内操作盤の";
        body.Save(anchor,part+"焼付塗装鋼板",Metal("操作盤の青墨色の鋼板",new Color(.17f,.21f,.23f),.48f));
        var fasteners = new ToyosuMesh();
        foreach (int x in new[] { -1, 1 })
            foreach (int y in new[] { -1, 1 })
            {
                var at = new Vector3(x * (width / 2 - .026f), y * (height / 2 - .026f), -.019f);
                fasteners.Box(at, Vector3.right*.009f, Vector3.up*.009f, Vector3.forward*.006f);
            }
        fasteners.Save(anchor,anchor.name==FireRailName ? "鉄板の四隅の留め金" : part+"四隅の留め金",Metal("操作盤のステンレス",new Color(.51f,.53f,.54f),.62f));

        // ----------------------------------------
        return CanvasFace(anchor,"柵の操作面",width,CanvasHeight,Vector3.back*.023f);
    }

    /// <summary>
    /// 広場側から操作する世界空間のキャンバスを実寸に合わせます。
    /// 引数 anchor（Transform）は親、name（string）は名称、width（float）は実幅、height（float）は画素高、
    /// position（Vector3）は親に対する中心です。返り値は操作面（RectTransform）です。
    /// </summary>
    static RectTransform CanvasFace(Transform anchor,string name,float width,float height,Vector3 position)
    {
        var canvas = new GameObject(name,typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster),typeof(VRCUiShape));
        var rect = (RectTransform)canvas.transform;
        rect.SetParent(anchor,false);
        rect.localPosition = position;
        rect.sizeDelta = new Vector2(CanvasWidth,height);
        rect.localScale = Vector3.one * (width / CanvasWidth);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        var collider = canvas.GetComponent<BoxCollider>();
        if (!collider) collider = canvas.AddComponent<BoxCollider>();
        collider.size = new Vector3(CanvasWidth, height, 1);
        collider.center = Vector3.forward * .5f;
        collider.isTrigger = true;
        canvas.layer = anchor.gameObject.layer;
        return rect;
    }

    /// <summary>
    /// プレイリスト盤の右手に、開いた本人が操作する浮遊表示を用意します。
    /// 引数 anchor（Transform）は固定盤の取り付け点、outdoor（bool）は屋外用寸法の指定です。返り値は浮遊面（RectTransform）です。
    /// </summary>
    static RectTransform FloatingList(Transform anchor,bool outdoor)
    {
        var position=outdoor ? new Vector3(2.22f,1.06f,-.94f) : new Vector3(1.55f,.25f,-.43f);
        var list=CanvasFace(anchor,"個人用の浮遊プレイリスト",outdoor ? 2.24f : 1.66f,770,position);
        list.localRotation=Quaternion.Euler(0,12,0);
        list.gameObject.AddComponent<CanvasGroup>();
        return list;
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
    /// 柵に掛けた二枚の並びと歩行経路、花火スイッチの左右にある道具の操作距離を照合します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    internal static void VerifyWestAccess()
    {
        Physics.SyncTransforms();
        var floor=GameObject.Find("赤枠内の歩行面").GetComponent<MeshCollider>();
        var left=GameObject.Find(RailName).transform;
        var middle=GameObject.Find(InputRailName).transform;
        var firstStep=left.InverseTransformPoint(middle.position);
        if (firstStep.x<1.7f || firstStep.x>2.3f || Mathf.Abs(firstStep.z)>.03f || Mathf.Abs(firstStep.y)>.03f)
            throw new InvalidOperationException("西側の柵で再生操作とプレイリストが隣り合っていません。");
        foreach (var name in new[]{RailName,InputRailName})
        {
            var board=GameObject.Find(name).transform;
            var shape=board.GetComponentInChildren<VRCUiShape>();
            var face=shape.GetComponent<BoxCollider>();
            foreach (float across in new[]{-.9f,0f,.9f})
            {
                var stand=board.position+board.right*across-board.forward*.79f;
                var entry=new Vector3(8.7f,stand.y,-12.7f);
                for (int i=0;i<=48;i++)
                {
                    var p=Vector3.Lerp(entry,stand,i/48f);
                    if (ToyosuTerrace.Clearance(p)<.30f || !floor.Raycast(new Ray(p,Vector3.down),out var hit,1.5f)
                        || Mathf.Abs(hit.point.y-5.42f)>.15f)
                        throw new InvalidOperationException(name+"へ歩ける舗装が途切れています。座標 "+p);
                }
                foreach (float height in new[]{1.2f,1.65f})
                foreach (float y in new[]{-.32f,.32f})
                {
                    var eye=stand+Vector3.up*(height-.49f);
                    var target=shape.transform.position+board.right*across+Vector3.up*y;
                    var sight=target-eye;
                    if (!Physics.Raycast(eye,sight,out var hit,sight.magnitude+.02f,~0,QueryTriggerInteraction.Collide) || hit.collider!=face)
                        throw new InvalidOperationException(name+"の操作面に届きません。座標 "+target+"、最初の障害物 "+hit.collider);
                }
            }
        }
        // ----------------------------------------
        var fire=GameObject.Find(FireRailName).transform;
        foreach (var name in new[]{SparklerRailName,ToolsName})
        {
            var rack=GameObject.Find(name).transform;
            float side=name==ToolsName ? 1f : -1f;
            var offset=fire.InverseTransformPoint(rack.position);
            if (Mathf.Abs(offset.x-side*3.67f)>.12f || Mathf.Abs(offset.z)>.1f || Mathf.Abs(offset.y)>.02f)
                throw new InvalidOperationException(name+"が花火スイッチから指定の二つ隣にありません。");
            var stand=rack.position-rack.forward*.79f;
            if (ToyosuTerrace.Clearance(stand)<.30f || !floor.Raycast(new Ray(stand,Vector3.down),out var foot,1.5f) ||
                Mathf.Abs(foot.point.y-5.42f)>.15f) throw new InvalidOperationException(name+"の前に歩ける足場がありません。");
            int tools=0;
            foreach (var target in rack.GetComponentsInChildren<Collider>())
            {
                if (!target.GetComponent<VRC.SDKBase.VRC_Pickup>() && !target.GetComponent<ToyosuPenEraser>() && !target.GetComponent<ToyosuPenRecall>()) continue;
                var center=target.bounds.center;
                var eye=center-rack.forward*.72f;
                eye.y=6.62f;
                var sight=center-eye;
                if (!Physics.Raycast(eye,sight,out var hit,sight.magnitude+.02f,~0,QueryTriggerInteraction.Collide) || hit.collider!=target)
                    throw new InvalidOperationException(name+"の道具・操作に届きません。対象 "+target.name+"、障害物 "+hit.collider);
                tools++;
            }
            if (tools!=(name==ToolsName ? 10 : 2)) throw new InvalidOperationException(name+"の道具と操作の数が違います。実数 "+tools);
        }
        Debug.Log("西側の上映操作二面の24本の視線と、花火スイッチ左右二つ隣の道具・消去・返却12か所への到達を確認しました。");
    }

    /// <summary>
    /// 屋外とテントの操作面を取り付け、上映・花火を接続します。
    /// 引数 root（Transform）は公園原点です。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform root)
    {
        var film = root.Find(RailName);
        var entry=root.Find(InputRailName);
        var fire = root.Find(FireRailName);
        var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        if (!film || !entry || !fire || !font) throw new InvalidOperationException("柵の操作盤または日本語書体を読み込めません。");
        var videoCanvas = (RectTransform)film.GetComponentInChildren<Canvas>().transform;
        var fireCanvas = (RectTransform)fire.GetComponentInChildren<Canvas>().transform;
        var entryCanvas=(RectTransform)entry.GetComponentInChildren<Canvas>().transform;
        var listCanvas=FloatingList(entry,true);
        VerifyOrder(film,entry);
        var outdoor=ToyosuPlayerPanel.Build(videoCanvas,entryCanvas,listCanvas,font,root,ToyosuDroneStage.Build(root),0);
        ToyosuFireBoard.Build(fireCanvas, font, root);

        // ----------------------------------------
        outdoor.loadGate=outdoor;
        ToyosuDroneStage.Configure(outdoor);
        UdonSharpEditorUtility.CopyProxyToUdon(outdoor);
        for (int i=0;i<2;i++)
        {
            var room=ToyosuTentRoom.Get(i);
            var deck=BuildTent(room.Root,i+1,room.PlayerPanel,room.InputPanel,room.Screen);
            deck.loadGate=outdoor;
            UdonSharpEditorUtility.CopyProxyToUdon(deck);
        }
        Sharpen(videoCanvas,entryCanvas,fireCanvas);
    }

    /// <summary>
    /// テント固有のAVPro画面と操作盤・選曲盤を作ります。
    /// 引数 parent（Transform）は室親、roomId（int）は部屋番号、playerAnchor・inputAnchor（Transform）は板中心、screen（MeshRenderer）は画面です。
    /// 返り値（ToyosuVideoController）は室専用の同期装置です。
    /// </summary>
    internal static ToyosuVideoController BuildTent(Transform parent,int roomId,Transform playerAnchor,Transform inputAnchor,MeshRenderer screen)
    {
        VerifyOrder(playerAnchor,inputAnchor);
        var player=Mount(playerAnchor,1.24f,false);
        var entry=Mount(inputAnchor,1.24f,false);
        var list=FloatingList(inputAnchor,false);
        var mat=new Material(Shader.Find("豊洲/テントの上映幕"));
        var bounds=screen.GetComponent<MeshFilter>().sharedMesh.bounds.size;
        var scale=screen.transform.lossyScale;
        mat.SetFloat("_ScreenAspect",Mathf.Abs(bounds.x*scale.x)/Mathf.Max(.0001f,Mathf.Abs(bounds.y*scale.y)));
        screen.sharedMaterial=ToyosuWorld.Store(mat,"テント"+roomId+"の独立した映像");
        var font=AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        var deck=ToyosuPlayerPanel.Build(player,entry,list,font,parent,screen,roomId);
        Sharpen(player,entry);
        return deck;
    }

    /// <summary>
    /// 正面から見た実座標でプレイリスト盤が再生操作の右手にあることを確かめます。
    /// 引数 first・second（Transform）は両盤の中心です。返り値はvoidです。
    /// </summary>
    static void VerifyOrder(Transform first,Transform second)
    {
        Vector3 right=first.right;
        if (Vector3.Dot(second.position-first.position,right)<1f || Vector3.Dot(second.forward,first.forward)<.95f)
            throw new InvalidOperationException(first.name+"を正面から見た二枚の左右または向きが一致しません。");
    }

    /// <summary>
    /// ＶＲでボタンを読みやすくする標準材質を適用します。
    /// 引数 canvases（RectTransform[]）は対象の表示面です。返り値はvoidです。
    /// </summary>
    static void Sharpen(params RectTransform[] canvases)
    {
        var readable = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat");
        if (readable)
            foreach (var canvas in canvases)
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

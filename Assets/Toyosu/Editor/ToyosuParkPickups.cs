using System;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.SDK3.Components;
using Object = UnityEngine.Object;

/// <summary>広場と各テントに同期ペンを、広場には手持ちのススキ花火も配置します。</summary>
internal static class ToyosuParkPickups
{
    const string PenPrefab = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/SimplePenSystem.prefab";
    const string SignFont = "Assets/Toyosu/操作盤/操作盤用ゴシック.ttf";

    /// <summary>
    /// 屋外と二室に各三色をそろえ、屋外だけにススキ花火の二つの掛け具を加えます。
    /// 引数 root（Transform）は公園の親です。返り値はvoidです。
    /// </summary>
    internal static void Build(Transform root)
    {
        var outside=root.Find(ToyosuShowPanel.ToolsName);
        var torches=root.Find(ToyosuShowPanel.SparklerRailName);
        var font=AssetDatabase.LoadAssetAtPath<Font>(SignFont);
        var sample=AssetDatabase.LoadAssetAtPath<GameObject>(PenPrefab);
        if (!outside || !torches || outside==torches || !sample || !font)
            throw new InvalidOperationException("屋外の二つの取付位置・同期ペン・日本語書体を取得できません。");
        var panel=Finish("道具掛けの青墨",new Color32(39,53,60,255),false);
        var metal=Finish("道具台の藍鉄",new Color32(73,94,99,255),false);
        var button=Finish("道具掛けの操作面",new Color32(60,85,95,255),false);
        var brass=Finish("ススキ花火の山吹色の巻紙",new Color32(204,154,69,255),false);
        var light=Finish("ススキ花火の金色の火口",new Color(1,.74f,.26f),true);
        string[] names={"赤","緑","青"};

        for (int area=0;area<3;area++)
        {
            var mount=area==0 ? outside : ToyosuTentRoom.Get(area-1).Furniture;
            float width=area==0 ? 1.72f : 1.42f;
            Rack(mount,"色ペンの掛け板",width,panel,metal,area==0);
            var controller=new GameObject("この場所の筆跡").transform;
            controller.SetParent(mount,false);
            var board=controller.gameObject.AddUdonSharpComponent<ToyosuInkBoard>();
            board.area=area; board.pens=new ToyosuDrawingPen[3];
            Sign(mount,"Ｖペン",new Vector3(area==0 ? -.54f : -.40f,.326f,-.018f),font);
            var clear=Plate(mount,"この板の３色を消去",new Vector3(width/2-.37f,.326f,-.032f),.64f,button,font);
            BindEraser(clear,board,-1,"この場所の３色の筆跡を消す");
            for (int slot=0;slot<3;slot++)
            {
                float x=(slot-1)*(area==0 ? .53f : .44f);
                var tint=InkMaterial(names[slot]+"のＶペン",slot,false);
                var ink=InkMaterial(names[slot]+"の保存インク",slot,true);
                var system=Object.Instantiate(sample,mount);
                system.name=names[slot]+"のＶペンと筆跡";
                system.transform.localRotation=Quaternion.identity;
                var grip=system.GetComponentInChildren<VRCPickup>(true);
                // 板を上から見下ろしたときも、掛けたペンが下段ボタンの照準を遮らないようにします。
                float hookX=x-.073f;
                system.transform.localPosition=new Vector3(hookX,.016f,-.092f)-grip.transform.localPosition;
                grip.InteractionText="Ｖペンを持つ"; grip.UseText=names[slot]+"で描く";
                grip.GetComponent<MeshRenderer>().sharedMaterial=tint;
                board.pens[slot]=ConnectPen(grip,system.transform,board,slot,ink,tint);
                Hook(mount,hookX,metal,.035f);
                Sign(mount,names[slot],new Vector3(x,.246f,-.018f),font);
                board.pens[slot].fullNotice=LimitNotice(mount,new Vector3(x,.195f,-.018f),font);
                UdonSharpEditorUtility.CopyProxyToUdon(board.pens[slot]);
                var erase=Plate(mount,"筆跡を消す",new Vector3(x,-.208f,-.030f),.29f,button,font);
                BindEraser(erase,board,slot,names[slot]+"の筆跡を消す");
                var recall=Plate(mount,"ペンを戻す",new Vector3(x,-.329f,-.030f),.29f,button,font);
                var back=recall.AddUdonSharpComponent<ToyosuPenRecall>();
                back.pen=grip.GetComponent<VRCObjectSync>(); back.grip=grip;
                UdonSharpEditorUtility.CopyProxyToUdon(back);
                var udon=UdonSharpEditorUtility.GetBackingUdonBehaviour(back);
                udon.interactText=names[slot]+"のペンを掛け具に戻す"; udon.proximity=2f;
            }
            UdonSharpEditorUtility.CopyProxyToUdon(board);
        }

        // ----------------------------------------
        Rack(torches,"ススキ花火の掛け板",1.72f,panel,metal,true);
        Sign(torches,"ススキ花火",new Vector3(0,.307f,-.018f),font);
        foreach (float x in new[]{-.34f,.34f})
        {
            Hook(torches,x,metal,.026f);
            Sparkler(torches,new Vector3(x,.012f,-.092f),brass,light);
        }
    }

    /// <summary>
    /// 道具板と四隅の鋲を組み、屋外では板の幅に合う裏金で柵柱の締め金具につなぎます。
    /// 引数 mount（Transform）は取付点、name（string）は板名、width（float）は幅、panel・metal（Material）は表面材、rail（bool）は柵取付です。返り値はvoidです。
    /// </summary>
    static void Rack(Transform mount,string name,float width,Material panel,Material metal,bool rail)
    {
        Part(mount,name,PrimitiveType.Cube,Vector3.zero,new Vector3(width,.88f,.025f),panel,true);
        foreach(float side in new[]{-1f,1f})
        {
            foreach(float height in new[]{-.408f,.408f})
                Part(mount,"留め鋲",PrimitiveType.Sphere,new Vector3(side*(width/2-.035f),height,-.020f),new Vector3(.017f,.017f,.011f),metal);
            if(!rail) continue;
            foreach(float height in new[]{-.28f,.28f})
            {
                Part(mount,"支柱の締め金具と道具板をつなぐ裏金",PrimitiveType.Cube,new Vector3(side*(width/2-.02f),height,.022f),new Vector3(.16f,.040f,.021f),metal);
                Part(mount,"裏金の留めボルト",PrimitiveType.Sphere,new Vector3(side*(width/2-.075f),height,-.016f),new Vector3(.023f,.023f,.011f),metal);
            }
        }
    }

    /// <summary>
    /// 軸の両側を受けるＵ字金具を壁から手前に張り出して作ります。
    /// 引数 mount（Transform）は板、x・gap（float）は横位置と内幅の半分、metal（Material）は金具です。返り値はvoidです。
    /// </summary>
    static void Hook(Transform mount,float x,Material metal,float gap)
    {
        foreach (float side in new[]{-gap,gap})
        {
            Part(mount,"掛け具の腕",PrimitiveType.Cube,new Vector3(x+side,-.008f,-.065f),new Vector3(.014f,.016f,.105f),metal);
            Part(mount,"掛け具の返し",PrimitiveType.Cube,new Vector3(x+side,.010f,-.113f),new Vector3(.014f,.05f,.014f),metal);
        }
    }

    /// <summary>
    /// 筆跡操作を行う押し板と日本語の表示を付けます。
    /// 引数 mount（Transform）、label（string）、at（Vector3）、width（float）、material（Material）、font（Font）。返り値はボタンのGameObjectです。
    /// </summary>
    static GameObject Plate(Transform mount,string label,Vector3 at,float width,Material material,Font font)
    {
        var face=Part(mount,label+"のボタン",PrimitiveType.Cube,at,new Vector3(width,.096f,.023f),material,true);
        Sign(mount,label,at+Vector3.back*.014f,font);
        return face;
    }

    /// <summary>
    /// 満杯時だけ操作方法を知らせる空の表示を取り付けます。
    /// 引数 mount（Transform）は板、at（Vector3）は取付点、font（Font）は書体です。返り値はTextです。
    /// </summary>
    static Text LimitNotice(Transform mount,Vector3 at,Font font)
    {
        var canvas=new GameObject("満杯時の案内",typeof(RectTransform),typeof(Canvas));
        canvas.transform.SetParent(mount,false);
        canvas.transform.localPosition=at; canvas.transform.localScale=Vector3.one*.001f;
        ((RectTransform)canvas.transform).sizeDelta=new Vector2(305,44);
        canvas.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
        var label=new GameObject("手動消去の案内",typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(canvas.transform,false); label.rectTransform.sizeDelta=new Vector2(305,44);
        label.font=font; label.fontSize=27; label.text="";
        label.alignment=TextAnchor.MiddleCenter; label.raycastTarget=false;
        label.color=new Color32(205,220,222,255);
        return label;
    }

    /// <summary>
    /// 押し板を特定の色または同じ場所の全色へ接続します。
    /// 引数 face（GameObject）、board（ToyosuInkBoard）、slot（int）、caption（string）。返り値はvoidです。
    /// </summary>
    static void BindEraser(GameObject face,ToyosuInkBoard board,int slot,string caption)
    {
        var eraser=face.AddUdonSharpComponent<ToyosuPenEraser>();
        eraser.board=board;eraser.slot=slot;
        UdonSharpEditorUtility.CopyProxyToUdon(eraser);
        var udon=UdonSharpEditorUtility.GetBackingUdonBehaviour(eraser);
        udon.interactText=caption;udon.proximity=2f;
    }

    // ----------------------------------------
    /// <summary>
    /// ペン先と各筆跡の世代を同じ掛け板に結び、各色を実際の描画材質へ反映します。
    /// 引数 grip（VRCPickup）は握り、system（Transform）は筆跡の親、board（ToyosuInkBoard）は掛け板、slot（int）は色番号です。
    /// 引数 ink・body（Material）は保存する線とペン軸の材質です。返り値はToyosuDrawingPenです。
    /// </summary>
    static ToyosuDrawingPen ConnectPen(VRCPickup grip,Transform system,ToyosuInkBoard board,int slot,Material ink,Material body)
    {
        var source=grip.GetComponent<VRC.Udon.UdonBehaviour>();
        var tip=grip.transform.Find("Tip");
        var holder=system.Find("Lines");
        var sample=holder.GetComponentsInChildren<LineRenderer>(true);
        if (!source || !tip || sample.Length==0) throw new InvalidOperationException("ＳＤＫのペンと筆跡を取得できません。");
        Object.DestroyImmediate(source);
        var pen=grip.gameObject.AddUdonSharpComponent<ToyosuDrawingPen>();
        pen.board=board; pen.slot=slot; pen.penTip=tip;
        var scratch=new GameObject("筆先の手元表示");
        scratch.transform.SetParent(system,false);
        pen.preview=scratch.AddComponent<LineRenderer>();
        EditorUtility.CopySerialized(sample[0],pen.preview);
        pen.preview.sharedMaterial=body; pen.preview.positionCount=0;
        pen.preview.useWorldSpace=true; pen.preview.textureMode=LineTextureMode.Tile;
        pen.preview.startColor=pen.preview.endColor=Color.white;
        foreach (var line in sample) Object.DestroyImmediate(line.gameObject);
        pen.transmitters=new ToyosuInkStroke[32];
        for (int i=0;i<pen.transmitters.Length;i++)
        {
            var page=new GameObject("共有インク "+(i+1).ToString("00"),typeof(MeshFilter),typeof(MeshRenderer));
            page.transform.SetParent(holder,false);
            var output=page.GetComponent<MeshRenderer>(); output.sharedMaterial=ink;
            output.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off; output.receiveShadows=false;
            var writer=page.AddUdonSharpComponent<ToyosuInkStroke>();
            writer.board=board; writer.slot=slot; writer.filter=page.GetComponent<MeshFilter>();
            UdonSharpEditorUtility.CopyProxyToUdon(writer); pen.transmitters[i]=writer;
        }
        UdonSharpEditorUtility.CopyProxyToUdon(pen);
        return pen;
    }

    /// <summary>
    /// ペン軸と筆跡に、固定主成分と同一の距離関数を持つ材質を割り当てます。
    /// 引数 name（string）は材質名、channel（int）はＲ・Ｇ・Ｂの番号、ribbon（bool）は線幅展開の指定です。返り値はMaterialです。
    /// </summary>
    static Material InkMaterial(string name,int channel,bool ribbon)
    {
        var material=new Material(Shader.Find("豊洲/三原色のインク"));
        material.SetFloat("_Channel",channel); material.SetFloat("_Ribbon",ribbon ? 1f : 0f);
        return ToyosuWorld.Store(material,name);
    }

    // ----------------------------------------

    /// <summary>
    /// 巻紙の筒と竹色の持ち手、金色の噴流と重力でしだれる穂先を作ります。
    /// 引数 shelf（Transform）は掛け板、at（Vector3）は掛け金の位置、paper・light（Material）は持ち手と火の色です。
    /// 返り値はありません（void）。
    /// </summary>
    static void Sparkler(Transform shelf, Vector3 at, Material paper, Material light)
    {
        var obj = new GameObject("手持ちのススキ花火");
        obj.transform.SetParent(shelf,false);
        obj.transform.localPosition = at;
        var collider = obj.AddComponent<CapsuleCollider>();
        collider.height=.35f;collider.radius=.021f;collider.center=Vector3.up*.015f;
        var body=obj.AddComponent<Rigidbody>();body.mass=.025f;body.isKinematic=true;body.useGravity=false;
        var grip=obj.AddComponent<VRCPickup>();grip.AutoHold=VRC_Pickup.AutoHoldMode.Yes;
        grip.InteractionText="ススキ花火を持つ";grip.UseText="点火する";grip.proximity=1.5f;
        var movement=obj.AddComponent<VRCObjectSync>();
        var gripAnchor=new GameObject("筒を少し上向きに構える握り").transform;
        gripAnchor.SetParent(obj.transform,false);gripAnchor.localPosition=Vector3.down*.068f;
        gripAnchor.localRotation=Quaternion.Euler(-64f,0f,0f);
        grip.orientation=VRC_Pickup.PickupOrientation.Grip;grip.ExactGrip=gripAnchor;
        var wood=Finish("ススキ花火の竹色の握り",new Color32(165,127,81,255),false);
        var dark=Finish("ススキ花火の藍色の帯",new Color32(46,66,69,255),false);
        var cream=Finish("ススキ花火の生成りの紙帯",new Color32(231,208,143,255),false);
        Part(obj.transform,"竹色の握り",PrimitiveType.Cylinder,Vector3.down*.079f,new Vector3(.012f,.087f,.012f),wood);
        Part(obj.transform,"山吹色の紙筒",PrimitiveType.Cylinder,Vector3.up*.086f,new Vector3(.024f,.100f,.024f),paper);
        foreach(float y in new[]{-.008f,.012f,.142f,.172f})
            Part(obj.transform,"筒の細い藍帯",PrimitiveType.Cylinder,Vector3.up*y,new Vector3(.0249f,.002f,.0249f),dark);
        Part(obj.transform,"生成りの巻き終わり",PrimitiveType.Cylinder,Vector3.up*.183f,new Vector3(.025f,.004f,.025f),cream);
        Part(obj.transform,"筒先の暗い内側",PrimitiveType.Cylinder,Vector3.up*.187f,new Vector3(.0185f,.001f,.0185f),dark);
        var ember=Part(obj.transform,"噴き出し口の光",PrimitiveType.Sphere,Vector3.up*.195f,Vector3.one*.008f,light);
        ember.SetActive(false);
        var tip=new GameObject("穂に広がる金の筋").transform;
        tip.SetParent(obj.transform,false);tip.localPosition=ember.transform.localPosition;
        tip.localRotation=Quaternion.Euler(-90f,0f,0f);

        // ----------------------------------------
        var sparks=tip.gameObject.AddComponent<ParticleSystem>();
        sparks.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        var main=sparks.main;
        main.playOnAwake=false;main.loop=true;main.maxParticles=240;
        main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;
        main.simulationSpace=ParticleSystemSimulationSpace.World;
        main.startLifetime=new ParticleSystem.MinMaxCurve(.22f,.56f);
        main.startSpeed=new ParticleSystem.MinMaxCurve(2.45f,4.70f);
        main.startSize=new ParticleSystem.MinMaxCurve(.008f,.016f);
        main.startColor=new ParticleSystem.MinMaxGradient(new Color(1,.72f,.28f),new Color(1,.97f,.75f));
        main.gravityModifier=.74f;
        var emission=sparks.emission;emission.rateOverTime=0;
        var shape=sparks.shape;shape.shapeType=ParticleSystemShapeType.Cone;shape.angle=17f;shape.radius=.0065f;
        var fade=sparks.colorOverLifetime;fade.enabled=true;
        var gradient=new Gradient();
        gradient.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(new Color(1,.81f,.48f),.58f),new GradientColorKey(new Color(1,.52f,.16f),1)},
            new[]{new GradientAlphaKey(1,0),new GradientAlphaKey(1,.32f),new GradientAlphaKey(0,1)});
        fade.color=gradient;
        var renderer=tip.GetComponent<ParticleSystemRenderer>();renderer.renderMode=ParticleSystemRenderMode.Stretch;
        renderer.velocityScale=.042f;renderer.lengthScale=2f;
        var sparkShader=Shader.Find("豊洲/ススキの火花");
        if(!sparkShader)throw new InvalidOperationException("ススキ花火に用いる金色の発光材が見つかりません。");
        renderer.sharedMaterial=ToyosuWorld.Store(new Material(sparkShader),"ススキ花火の金筋");
        var trail=sparks.trails;trail.enabled=true;trail.ratio=.49f;trail.lifetime=.095f;
        trail.worldSpace=true;trail.minVertexDistance=.033f;trail.dieWithParticles=true;
        trail.widthOverTrail=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.Linear(0,.62f,1,0f));
        renderer.trailMaterial=renderer.sharedMaterial;
        var core=UnityEngine.Object.Instantiate(sparks,tip.position,tip.rotation,tip);
        core.name="火口から白金色に立つ噴流の芯";
        var coreMain=core.main;coreMain.maxParticles=90;
        coreMain.startLifetime=new ParticleSystem.MinMaxCurve(.12f,.245f);
        coreMain.startSpeed=new ParticleSystem.MinMaxCurve(2.8f,4.1f);
        coreMain.startSize=new ParticleSystem.MinMaxCurve(.012f,.020f);
        coreMain.startColor=new ParticleSystem.MinMaxGradient(new Color(1,.94f,.72f),Color.white);
        var coreShape=core.shape;coreShape.angle=8f;
        var coreTrail=core.trails;coreTrail.ratio=.85f;coreTrail.lifetime=.14f;
        var cinders=UnityEngine.Object.Instantiate(core,tip.position,tip.rotation,tip);
        cinders.name="金色の穂先から垂れる火の粉";
        var cinderMain=cinders.main;cinderMain.maxParticles=125;
        cinderMain.startSpeed=new ParticleSystem.MinMaxCurve(1.9f,3.65f);
        cinderMain.startLifetime=new ParticleSystem.MinMaxCurve(.68f,1.03f);
        cinderMain.startSize=new ParticleSystem.MinMaxCurve(.0065f,.012f);
        cinderMain.gravityModifier=1.12f;
        cinderMain.startColor=new ParticleSystem.MinMaxGradient(new Color(1,.55f,.12f),new Color(1,.87f,.48f));
        var cinderShape=cinders.shape;cinderShape.angle=29f;
        var droop=cinders.trails;droop.ratio=.78f;droop.lifetime=.15f;

        // ----------------------------------------
        var fixedPoint=new GameObject(at.x<.6f?"左のススキ花火の点火状態":"右のススキ花火の点火状態");
        fixedPoint.transform.SetParent(shelf,false);
        var state=fixedPoint.AddUdonSharpComponent<ToyosuSparklerState>();
        UdonSharpEditorUtility.CopyProxyToUdon(state);
        var effect=obj.AddUdonSharpComponent<ToyosuHandSparkler>();
        effect.state=state;
        effect.core=core;
        effect.sparks = sparks;
        effect.cinders = cinders;
        effect.ember = ember.transform;
        effect.grip = grip;
        effect.movement = movement;
        UdonSharpEditorUtility.CopyProxyToUdon(effect);
    }

    // ----------------------------------------
    /// <summary>
    /// 本番の筒と二層の粒子を複製し、金色の穂が開いて下向きに返る瞬間を撮影します。
    /// 引数は屋外板（Transform）、視点と注視点を受け取る撮影処理（System.Action&lt;Vector3,Vector3&gt;）。返り値はありません。
    /// </summary>
    internal static void PreviewSparks(Transform board,System.Action<Vector3,Vector3> capture)
    {
        var source=board.GetComponentInChildren<ToyosuHandSparkler>();
        var copy=Object.Instantiate(source.gameObject);copy.hideFlags=HideFlags.HideAndDontSave;
        try
        {
            var torch=copy.GetComponent<ToyosuHandSparkler>();
            var at=board.position-board.forward*1.35f+board.right*1.62f+Vector3.up*.54f;
            var up=(Vector3.up*.81f-board.right*.46f+board.forward*.38f).normalized;
            copy.transform.SetPositionAndRotation(at,Quaternion.FromToRotation(Vector3.up,up));
            torch.ember.gameObject.SetActive(true);torch.ember.localScale=Vector3.one*.021f;
            torch.sparks.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            torch.sparks.randomSeed=2837;torch.cinders.randomSeed=571;torch.core.randomSeed=971;
            torch.sparks.Play(true);
            for(int i=0;i<54;i++)
            {
                torch.sparks.Emit(i%2==0?4:5);torch.cinders.Emit(2);torch.core.Emit(i%2==0?4:3);
                torch.sparks.Simulate(.02f,true,false,false);
            }
            capture(at-board.forward*1.72f-board.right*.58f-Vector3.up*.10f,at+up*.59f);
        }
        finally {Object.DestroyImmediate(copy);}
    }

    // ----------------------------------------

    /// <summary>
    /// 指定色の部材を作り、同名の生成材質を更新します。
    /// 引数 name（string）は名前、color（Color）は色、glow（bool）は自発光です。返り値は材質（Material）です。
    /// </summary>
    static Material Finish(string name, Color color, bool glow)
    {
        var material = new Material(Shader.Find(glow ? "Unlit/Color" : "Standard")) { color = color };
        return ToyosuWorld.Store(material,name);
    }

    /// <summary>
    /// 道具と台の部材をローカル座標に置きます。
    /// 引数 parent（Transform）、name（string）、shape（PrimitiveType）、at・size（Vector3）、material（Material）、collision（bool）は親、名前、形、位置、寸法、材質、衝突の指定です。返り値は部材（GameObject）です。
    /// </summary>
    static GameObject Part(Transform parent, string name, PrimitiveType shape, Vector3 at, Vector3 size, Material material, bool collision = false)
    {
        var obj = GameObject.CreatePrimitive(shape);
        obj.name = name;
        obj.transform.SetParent(parent,false);
        obj.transform.localPosition = at;
        obj.transform.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = material;
        if (!collision) Object.DestroyImmediate(obj.GetComponent<Collider>());
        return obj;
    }

    /// <summary>
    /// 壁に遮られるワールド空間の文字面に、道具の名前と操作を記します。
    /// 引数 shelf（Transform）は板、caption（string）は表示、at（Vector3）は座標、font（Font）は書体です。返り値はvoidです。
    /// </summary>
    static void Sign(Transform shelf,string caption,Vector3 at,Font font)
    {
        const float pixel=.0007f;
        var surface=shelf.Find("道具掛けの文字面");
        if(!surface)
        {
            var canvas=new GameObject("道具掛けの文字面",typeof(RectTransform),typeof(Canvas));
            surface=canvas.transform; surface.SetParent(shelf,false); surface.localScale=Vector3.one*pixel;
            ((RectTransform)surface).sizeDelta=new Vector2(2800,1250);
            canvas.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
        }
        var label=new GameObject(caption,typeof(RectTransform),typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(surface,false); label.transform.localPosition=at/pixel;
        label.rectTransform.sizeDelta=new Vector2(1150,100);
        label.font=font; label.text=caption; label.fontSize=58; label.alignment=TextAnchor.MiddleCenter;
        label.color=new Color32(236,224,191,255); label.raycastTarget=false;
    }
}

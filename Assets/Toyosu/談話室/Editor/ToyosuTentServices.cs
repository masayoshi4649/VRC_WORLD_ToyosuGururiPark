using System;
using System.Collections.Generic;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.Udon;
using static ToyosuShowPanel;
using Object=UnityEngine.Object;

/// <summary>テントの既設アンカーに室内名簿、入退室の音、個人用の鏡と各上映の接続を作ります。</summary>
internal static class ToyosuTentServices
{
    const string Directory="Assets/Toyosu/談話室/";
    const string MirrorAsset="Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCMirror.prefab";
    static readonly Color32 Ink=new Color32(20,36,43,255), Paper=new Color32(230,238,231,255),
        Muted=new Color32(171,192,187,255), Accent=new Color32(155,219,196,255),
        Line=new Color32(69,91,91,255), Face=new Color32(43,65,69,255);

    /// <summary>
    /// 屋外・室1・室2の順にある上映装置を、二つの室の操作と接続します。
    /// 引数 worldRoot（Transform）は園内、videos（ToyosuVideoController[]）は3台。返り値はvoidです。
    /// </summary>
    internal static void Build(Transform worldRoot,ToyosuVideoController[] videos)
    {
        if(videos.Length!=3) throw new InvalidOperationException("テントには屋外と室内の上映装置が3台必要です。");
        var host=new GameObject("二室の音声と入退室");
        host.transform.SetParent(worldRoot,false);
        var service=host.AddUdonSharpComponent<ToyosuTentRooms>();
        service.rooms=new BoxCollider[2]; service.mirrors=new GameObject[2]; service.bells=new AudioSource[2];
        service.lockGates=new BoxCollider[2];service.lockExits=new Transform[2];service.lockLabels=new Text[2];service.lockSigns=new GameObject[2];
        service.fabric=new Material[2]; service.fabricLabels=new Text[2];
        service.videos=new UdonBehaviour[3];
        for(int i=0;i<3;i++) service.videos[i]=UdonSharpEditorUtility.GetBackingUdonBehaviour(videos[i]);
        service.totals=new Text[2]; service.notices=new Text[2]; service.names=new Text[16];
        service.pageNumbers=new Text[2]; service.previous=new Button[2]; service.next=new Button[2];
        service.mirrorLabels=new Text[2]; service.videoLabels=new Text[2]; service.bellLabels=new Text[2];
        service.enterBell=AssetDatabase.LoadAssetAtPath<AudioClip>(Directory+"入室の二音.wav");
        service.leaveBell=AssetDatabase.LoadAssetAtPath<AudioClip>(Directory+"退室の二音.wav");
        var font=AssetDatabase.LoadAssetAtPath<Font>(Directory+"名簿用ゴシック.ttf");
        var mirror=AssetDatabase.LoadAssetAtPath<GameObject>(MirrorAsset);
        if(!font || !mirror || !service.enterBell || !service.leaveBell)
            throw new InvalidOperationException("室内の鏡、名簿用の書体または入退室音が読み込めません。");
        var materials=new List<Material>();
        var meshes=new List<Renderer>(); var canvases=new List<Canvas>(); var hits=new List<Collider>();
        service.meshEnds=new int[2]; service.canvasEnds=new int[2]; service.hitEnds=new int[2];
        for(int r=0;r<2;r++)
        {
            var anchor=ToyosuTentRoom.Get(r);
            service.rooms[r]=anchor.Interior;
            service.fabric[r]=anchor.Fabric;
            var gate=new GameObject("施錠時の入口").transform;gate.SetParent(anchor.Root,false);
            gate.localPosition=new Vector3(0,1.55f,-4.00f);
            service.lockGates[r]=gate.gameObject.AddComponent<BoxCollider>();
            service.lockGates[r].size=new Vector3(2.81f,3.22f,.12f);
            service.lockGates[r].enabled=false;
            var landing=new GameObject("施錠時の園路の戻り先").transform;landing.SetParent(anchor.Root,false);
            landing.localPosition=new Vector3(0,-.082f,-5.38f);service.lockExits[r]=landing;
            var sign=new GameObject("入口の施錠表示",typeof(RectTransform),typeof(Canvas));
            var signFace=(RectTransform)sign.transform;signFace.SetParent(anchor.Root,false);
            signFace.localPosition=new Vector3(1.72f,1.52f,-4.07f);signFace.localScale=Vector3.one*.0014f;signFace.sizeDelta=new Vector2(250,100);
            sign.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
            Surface(signFace,"表示の地",0,0,250,100,Ink).raycastTarget=false;
            var closed=Label(signFace,font,"施錠中",0,0,250,100,48,new Color32(248,182,143,255));
            closed.alignment=TextAnchor.MiddleCenter;closed.raycastTarget=false;
            service.lockSigns[r]=sign;sign.SetActive(false);
            var threshold=anchor.Interior.gameObject.AddUdonSharpComponent<ToyosuTentThreshold>();
            threshold.rooms=service;
            UdonSharpEditorUtility.CopyProxyToUdon(threshold);
            service.mirrors[r]=Object.Instantiate(mirror,anchor.Mirror);
            var glass=service.mirrors[r];
            glass.name="操作壁全面の鏡";
            glass.transform.localPosition=Vector3.forward*.012f;
            glass.transform.localRotation=Quaternion.Euler(0,180,0);
            glass.transform.localScale=Vector3.one;
            glass.GetComponent<MeshFilter>().sharedMesh=MirrorShape(r);
            foreach(var collider in glass.GetComponents<Collider>()) Object.DestroyImmediate(collider);
            var reflection=glass.GetComponent<VRC.SDKBase.VRC_MirrorReflection>();
            var sor=new SerializedObject(reflection);
            sor.FindProperty("m_ReflectLayers").intValue=LayerMask.GetMask("Default","Environment","Player","MirrorReflection","Pickup","Walkthrough");
            sor.ApplyModifiedPropertiesWithoutUndo();
            glass.SetActive(false);
            var bell=new GameObject("この部屋の入退室音");
            bell.transform.SetParent(anchor.Bell,false);
            var audio=bell.AddComponent<AudioSource>();
            audio.playOnAwake=false; audio.spatialBlend=0; audio.volume=.48f;
            service.bells[r]=audio;
            Panel(anchor.Controls,font,r,service);
            materials.AddRange(anchor.Surfaces());
            var displays=new List<Transform>{anchor.Controls,anchor.PlayerPanel,anchor.InputPanel};
            if(!anchor.Furniture.GetComponentInChildren<ToyosuInkBoard>(true))
                throw new InvalidOperationException("室内のペン掛けが建築されていません。");
            foreach(Transform child in anchor.Furniture)
                if(!child.GetComponentInChildren<VRC.SDKBase.VRC_Pickup>(true) && !child.GetComponent<ToyosuInkBoard>())
                    displays.Add(child);
            foreach(var display in displays)
            {
                meshes.AddRange(display.GetComponentsInChildren<Renderer>(true).Where(item=>item.enabled));
                canvases.AddRange(display.GetComponentsInChildren<Canvas>(true).Where(item=>item.enabled));
                hits.AddRange(display.GetComponentsInChildren<Collider>(true).Where(item=>item.enabled));
            }
            service.meshEnds[r]=meshes.Count; service.canvasEnds[r]=canvases.Count; service.hitEnds[r]=hits.Count;
        }
        service.roomSurfaces=materials.ToArray(); service.displayMeshes=meshes.ToArray();
        service.displayCanvases=canvases.ToArray(); service.displayHits=hits.ToArray();
        for(int r=0;r<2;r++) service.DisplayRoom(r,false,false);
        UdonSharpEditorUtility.CopyProxyToUdon(service);
        EditorUtility.SetDirty(service);
    }

    // ----------------------------------------

    /// <summary>
    /// SDK鏡を向かい合う壁の実寸に合わせ、床から軒下まで覆います。
    /// 引数 room（int）は0から始まる室番号。返り値（Mesh）はSDKの正面であるローカル負Zを向く鏡面です。
    /// </summary>
    static Mesh MirrorShape(int room)
    {
        const float halfWidth=3.995f;
        float bottom=.035f-1.59f, eave=3.16f-1.59f;
        var corners=new System.Collections.Generic.List<Vector3> {
            new Vector3(-halfWidth,bottom,0),new Vector3(-halfWidth,eave,0),
            new Vector3(halfWidth,eave,0),new Vector3(halfWidth,bottom,0)
        };
        var uv=new Vector2[corners.Count];
        for(int i=0;i<corners.Count;i++) uv[i]=new Vector2((corners[i].x+halfWidth)/(halfWidth*2),(corners[i].y-bottom)/(eave-bottom));
        var mesh=new Mesh();
        mesh.SetVertices(corners); mesh.uv=uv;
        mesh.triangles=new[]{0,1,2,0,2,3};
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return ToyosuWorld.Store(mesh,"テント"+(room+1)+"の全面鏡");
    }

    // ----------------------------------------

    /// <summary>
    /// 在室名簿八人分、ページ送り、個人の設定と通知を室内壁へ取り付けます。
    /// 引数 anchor（Transform）は壁位置、font（Font）は書体、r（int）は室番号、s（ToyosuTentRooms）は制御です。返り値はvoidです。
    /// </summary>
    static void Panel(Transform anchor,Font font,int r,ToyosuTentRooms s)
    {
        var go=new GameObject("在室者と室内設定",typeof(RectTransform),typeof(Canvas),typeof(GraphicRaycaster),typeof(VRCUiShape));
        var root=(RectTransform)go.transform;
        root.SetParent(anchor,false); root.localRotation=Quaternion.Euler(0,180,0); root.localPosition=Vector3.forward*.013f;
        root.sizeDelta=new Vector2(1240,900); root.localScale=Vector3.one*.00125f;
        go.GetComponent<Canvas>().renderMode=RenderMode.WorldSpace;
        var hit=go.GetComponent<BoxCollider>();
        if(!hit) hit=go.AddComponent<BoxCollider>();
        hit.isTrigger=true; hit.size=new Vector3(1240,900,1); hit.center=Vector3.forward*.5f;
        var receiver=UdonSharpEditorUtility.GetBackingUdonBehaviour(s);
        Surface(root,"壁付けの表示面",0,0,1240,900,Ink).raycastTarget=false;
        Label(root,font,"テント "+(r+1),49,28,680,93,63,Paper).fontStyle=FontStyle.Bold;
        s.totals[r]=Label(root,font,"0人",783,38,405,74,53,Accent);
        s.totals[r].alignment=TextAnchor.MiddleRight;
        Surface(root,"区切り",49,132,1142,3,Line).raycastTarget=false;
        Label(root,font,"在室者",49,148,560,70,40,Accent);
        Label(root,font,"室内設定",759,148,425,70,40,Accent);
        Surface(root,"名簿の区切り",718,163,2,560,Line).raycastTarget=false;
        for(int n=0;n<8;n++)
        {
            var text=Label(root,font,n==0 ? "現在、在室者はいません" : "",49,227+n*61,632,55,38,Paper);
            text.name="在室者 "+(n+1); text.resizeTextForBestFit=true; text.resizeTextMinSize=17; text.resizeTextMaxSize=38;
            text.horizontalOverflow=HorizontalWrapMode.Wrap;
            s.names[r*8+n]=text;
        }
        s.mirrorLabels[r]=Switch(root,font,receiver,"鏡",234,"オフ",nameof(ToyosuTentRooms.ToggleMirror));
        s.videoLabels[r]=Switch(root,font,receiver,"動画",356,"オン",nameof(ToyosuTentRooms.ToggleVideo));
        s.bellLabels[r]=Switch(root,font,receiver,"入退室音",478,"オン",nameof(ToyosuTentRooms.ToggleBell));
        s.fabricLabels[r]=Switch(root,font,receiver,"室内の幕",600,"不透過",nameof(ToyosuTentRooms.ToggleFabric));
        s.lockLabels[r]=Switch(root,font,receiver,"入室ロック",703,"解錠中",nameof(ToyosuTentRooms.ToggleLock));
        s.previous[r]=PageButton(root,font,60,"前へ",receiver,nameof(ToyosuTentRooms.PreviousPage));
        s.next[r]=PageButton(root,font,418,"次へ",receiver,nameof(ToyosuTentRooms.NextPage));
        s.pageNumbers[r]=Label(root,font,"1 / 1",221,718,181,60,32,Muted);
        s.pageNumbers[r].alignment=TextAnchor.MiddleCenter;
        Surface(root,"通知の区切り",49,802,1142,2,Line).raycastTarget=false;
        s.notices[r]=Label(root,font,"",49,817,1142,65,39,Accent);
        s.notices[r].resizeTextForBestFit=true; s.notices[r].resizeTextMinSize=20; s.notices[r].resizeTextMaxSize=39;
        var aa=AssetDatabase.LoadAssetAtPath<Material>("Packages/com.vrchat.worlds/Editor/VRCSDK/SDK3/VRCSuperSampledUIMaterial.mat");
        if(aa) foreach(var image in go.GetComponentsInChildren<Image>(true)) image.material=aa;
    }

    /// <summary>
    /// 個人の表示や音の設定を切り替えるボタンを描画します。
    /// 引数 root（Transform）、font（Font）、receiver（UdonBehaviour）、title（string）、y（float）、initial・method（string）。返り値は状態欄のTextです。
    /// </summary>
    static Text Switch(Transform root,Font font,UdonBehaviour receiver,string title,float y,string initial,string method)
    {
        var face=Surface(root,title,758,y,429,95,Face);
        var button=face.gameObject.AddComponent<Button>(); button.targetGraphic=face;
        Label(face.transform,font,title,21,0,260,95,40,Paper);
        var state=Label(face.transform,font,initial,279,0,129,95,34,Accent);
        state.alignment=TextAnchor.MiddleRight;
        Wire(button,receiver,method);
        return state;
    }

    /// <summary>
    /// 名簿ページを切り替えるボタンを描画します。
    /// 引数 root（Transform）、font（Font）、x（float）、title（string）、receiver（UdonBehaviour）、method（string）。返り値はButtonです。
    /// </summary>
    static Button PageButton(Transform root,Font font,float x,string title,UdonBehaviour receiver,string method)
    {
        var face=Surface(root,title,x,713,150,67,Face);
        var button=face.gameObject.AddComponent<Button>(); button.targetGraphic=face;
        Label(face.transform,font,title,0,0,150,67,30,Paper).alignment=TextAnchor.MiddleCenter;
        Wire(button,receiver,method);
        return button;
    }
}

using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using Object=UnityEngine.Object;

/// <summary>保存済みワールドの実際の帆布、設備壁、SDK鏡を同じ視点で比較撮影します。</summary>
internal static class ToyosuTentAppearanceProof
{
    const int Width=1120, Height=700;

    /// <summary>
    /// 各室を初期・透過・全面鏡の順に撮影し、屋根・側壁・外壁・常設の壁の画素差を確認します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Toyosu/豊洲ぐるり公園.unity",OpenSceneMode.Single);
        var service=Object.FindObjectOfType<ToyosuTentRooms>();
        if(!service || service.fabric==null || service.fabric.Length!=2 || service.fabric[0]==service.fabric[1])
            throw new InvalidDataException("保存済みのシーンには各テント専用の幕が必要です。");
        Directory.CreateDirectory("Build/テントの室内設定");
        var camera=new GameObject("室内外の検図用カメラ").AddComponent<Camera>();
        var target=new RenderTexture(Width,Height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB) {antiAliasing=2};
        var previous=RenderTexture.active;
        try
        {
            camera.enabled=false; camera.clearFlags=CameraClearFlags.Skybox;
            camera.nearClipPlane=.04f; camera.farClipPlane=14000; camera.fieldOfView=62;
            camera.allowHDR=false; camera.targetTexture=target; target.Create();
            for(int r=0;r<2;r++) Inspect(camera,ToyosuTentRoom.Get(r),service,r);
        }
        finally
        {
            camera.targetTexture=null; RenderTexture.active=previous;
            Object.DestroyImmediate(camera.gameObject); target.Release(); Object.DestroyImmediate(target);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 室内からの屋根・幕と室外の同一箇所を描画し、両側の描き分けと鏡の実反射を確認します。
    /// 引数 camera（Camera）は撮影機、a（Anchors）は室の設備、s（ToyosuTentRooms）は操作盤、r（int）は室番号です。返り値はvoidです。
    /// </summary>
    static void Inspect(Camera camera,ToyosuTentRoom.Anchors a,ToyosuTentRooms s,int r)
    {
        var cloth=s.fabric[r];
        var glass=s.mirrors[r];
        float before=cloth.GetFloat("_OpenInside");
        bool mirrorWasActive=glass.activeSelf;
        string prefix="テント"+(r+1)+"・";
        try
        {
            if(ShaderUtil.ShaderHasError(cloth.shader) || before!=0 || mirrorWasActive ||
               a.Root.Find("外から見える談話テントの側幕").GetComponent<Renderer>().sharedMaterial!=cloth)
                throw new InvalidDataException(prefix+"保存時の屋根・側壁・鏡の初期状態が違います。");
            glass.SetActive(false);
            float side=r==0 ? 1f : -1f;
            foreach(var mount in new[]{a.Mirror,a.Controls,a.PlayerPanel,a.InputPanel,a.Furniture})
                if(mount.localPosition.x*side<5.85f) throw new InvalidDataException(prefix+"設備が隣室に面した側壁から外れています。");
            if(r==0 && a.Video.localPosition.x<5.85f || r==1 && a.Video.localPosition.z<3.85f)
                throw new InvalidDataException(prefix+"上映面の設置壁が違います。");
            var throughDoor=new Vector3(-side*2.55f,1.48f,-6.30f);
            var doorTarget=new Vector3(side*5.91f,1.32f,1.34f);
            s.DisplayRoom(r,false,false);
            CheckDisplays(s,r,false);
            var noBoards=Shot(camera,a.Root,throughDoor,doorTarget,prefix+"入口越しの外観");
            Shot(camera,a.Root,new Vector3(side*6.5f,1.47f,-2.5f),new Vector3(side*5.9f,1.34f,-2.55f),prefix+"ペン掛けの壁の裏側");
            s.DisplayRoom(r,true,false);
            CheckDisplays(s,r,true); CheckDisplays(s,1-r,false);
            var boardPixels=Difference(noBoards,Shot(camera,a.Root,throughDoor,doorTarget,null),.36f);
            if(boardPixels<.0003) throw new InvalidDataException(prefix+"入口を通す同一画角で室内操作盤の非表示を照合できません。");
            var eye=new Vector3(-.4f,1.58f,1.0f);
            var towards=new Vector3(3.25f,2.7f,-5.3f);
            var roofEye=new Vector3(-2.1f,1.5f,-.6f);
            var roofAim=roofEye+new Vector3(.3f,4,.2f);
            var outsideEye=new Vector3(2.8f,1.7f,-8);
            var outsideAim=new Vector3(3.1f,1.7f,-4);
            // 布面から3.5mの高さ2.32mを狙い、軒・鉄骨・掲示物を比較矩形から外します。
            var fixedEye=new Vector3(side*2.5f,1.75f,-2.1f);
            var fixedAim=new Vector3(side*6f,2.32f,-2.1f);
            var wholeEye=new Vector3(-side*4.4f,1.6f,0);
            var wholeAim=new Vector3(side*5.9f,1.65f,0);
            var inner=Shot(camera,a.Root,eye,towards,prefix+"室内不透過");
            var roof=Shot(camera,a.Root,roofEye,roofAim,null);
            var facade=Shot(camera,a.Root,outsideEye,outsideAim,prefix+"外から見た深緑の幕");
            var fixedPanel=Shot(camera,a.Root,fixedEye,fixedAim,null);
            var floorEye=new Vector3(0,1.4f,-1.0f); var floorAim=new Vector3(0,0,-3.88f);
            var normalFloor=Shot(camera,a.Root,floorEye,floorAim,null);
            Color32 outerColor=Patch(facade,.52f,.46f), roofColor=Patch(inner,.32f,.16f);
            Debug.Log(prefix+"夜の外幕RGB "+outerColor+" 軒灯下の天井RGB "+roofColor);
            if(outerColor.g<9 || outerColor.g>27 || outerColor.r>=outerColor.g || outerColor.b>=outerColor.g ||
               roofColor.g<12 || roofColor.g>36 || roofColor.r>=roofColor.g || roofColor.b>=roofColor.g)
                throw new InvalidDataException(prefix+"外幕または天井の夜の黒緑が規定範囲から外れています。");
            s.DisplayRoom(r,true,true);
            var open=Shot(camera,a.Root,eye,towards,prefix+"室内透過");
            double innerChange=Difference(inner,open,.35f);
            var gate=Shot(camera,a.Root,floorEye,floorAim,prefix+"入口の青い床");
            var center=Patch(gate,.5f,.5f);
            if(center.b<center.g+15 || center.g<=center.r) throw new InvalidDataException(prefix+"通過可能な入口の中心に暗い青の帯がありません。"+center);
            foreach(float offset in new[]{-1.67f,1.67f})
            {
                var point=camera.WorldToViewportPoint(a.Root.TransformPoint(floorAim+Vector3.right*offset+Vector3.forward*.12f));
                var expectedFloor=Patch(normalFloor,point.x,1-point.y); var edgeColor=Patch(gate,point.x,1-point.y);
                if(Math.Abs(edgeColor.b-expectedFloor.b)>3 || Math.Abs(edgeColor.r-expectedFloor.r)>3)
                    throw new InvalidDataException(prefix+"通行幅の外の床に青い発光がはみ出しています。");
            }
            var accessories=new[]{"談話テントの鋼材","巻き上げた正面幕","談話テントの縫い縁","室内に吊るす軒灯"};
            try
            {
                foreach(var piece in accessories) a.Root.Find(piece).GetComponent<Renderer>().enabled=false;
                if(Difference(open,Shot(camera,a.Root,eye,towards,null),.48f)>.0004)
                    throw new InvalidDataException(prefix+"透過後も鉄骨・縁・照明のいずれかが室内から見えます。");
            }
            finally {foreach(var piece in accessories) a.Root.Find(piece).GetComponent<Renderer>().enabled=true;}
            double roofChange=Difference(roof,Shot(camera,a.Root,roofEye,roofAim,null),.23f);
            double outsideChange=Difference(facade,Shot(camera,a.Root,outsideEye,outsideAim,null),.10f);
            double fixedChange=Difference(fixedPanel,Shot(camera,a.Root,fixedEye,fixedAim,null),.06f);
            var plain=Shot(camera,a.Root,wholeEye,wholeAim,prefix+"設備壁");
            glass.SetActive(true);
            var sdk=glass.GetComponent<VRC_MirrorReflection>();
            if(!sdk || glass.GetComponent<Collider>() || !s.fabricLabels[r].GetComponentInParent<Button>().IsInteractable())
                throw new InvalidDataException(prefix+"鏡と操作面の当たり判定またはボタンに差があります。");
            // 一連の撮影を同じ編集フレームで行うため、SDKの編集時初期化を撮影より先に実行します。
            sdk.SendMessage("Start",SendMessageOptions.RequireReceiver);
            int reflectionWidth=0;
            VRC_MirrorReflection.RenderMirrorEventDelegate reflected=current=>{
                if(current!=sdk) return;
                var block=new MaterialPropertyBlock();
                glass.GetComponent<Renderer>().GetPropertyBlock(block);
                var image=block.GetTexture("_ReflectionTex0") as RenderTexture;
                if(image && image.IsCreated()) reflectionWidth=image.width;
            };
            Color32[] mirrored;
            VRC_MirrorReflection.PostRenderMirror+=reflected;
            try {mirrored=Shot(camera,a.Root,wholeEye,wholeAim,prefix+"全面鏡");}
            finally {VRC_MirrorReflection.PostRenderMirror-=reflected;}
            double mirrorChange=Difference(plain,mirrored,.27f);
            var mat=glass.GetComponent<Renderer>().sharedMaterial;
            var bounds=glass.GetComponent<MeshFilter>().sharedMesh.bounds.size;
            var expected=new Vector2(7.99f,3.125f);
            Debug.Log(prefix+"差のある画素の割合 室内 "+innerChange.ToString("P1")+" 天井 "+roofChange.ToString("P1")+
                " 屋外 "+outsideChange.ToString("P1")+" 設備壁 "+fixedChange.ToString("P1")+" 鏡 "+mirrorChange.ToString("P1")+
                " 入口越しの操作盤 "+boardPixels.ToString("P2")+" 入口床 "+center+" 鏡面実寸 "+bounds.x+"×"+bounds.y+"m SDK反射画像幅 "+reflectionWidth+" 使用材質 "+mat.shader.name);
            if(innerChange<.06 || roofChange<.30 || outsideChange>.02 || fixedChange>.02 || mirrorChange<.12 ||
               reflectionWidth<128 || Mathf.Abs(bounds.x-expected.x)>.002f || Mathf.Abs(bounds.y-expected.y)>.002f)
                throw new InvalidDataException(prefix+"同視点での室内透過・固定壁・外面・全面鏡の比較に差があります。");
        }
        finally
        {
            s.DisplayRoom(r,false,false); glass.SetActive(mirrorWasActive);
        }
    }

    /// <summary>
    /// 室内の全表示と操作、同期ペン・筆跡の実行状態を調べます。
    /// 引数 s（ToyosuTentRooms）は本番の室制御、r（int）は室番号、on（bool）は入室中かどうかです。返り値はvoidです。
    /// </summary>
    static void CheckDisplays(ToyosuTentRooms s,int r,bool on)
    {
        var room=ToyosuTentRoom.Get(r);
        for(int i=r==0?0:s.meshEnds[0];i<s.meshEnds[r];i++) if(s.displayMeshes[i].enabled!=on) throw new InvalidDataException("掲示板の立体に差があります。");
        for(int i=r==0?0:s.canvasEnds[0];i<s.canvasEnds[r];i++) if(s.displayCanvases[i].enabled!=on) throw new InvalidDataException("室内画面の有効状態に差があります。");
        for(int i=r==0?0:s.hitEnds[0];i<s.hitEnds[r];i++) if(s.displayHits[i].enabled!=on) throw new InvalidDataException("操作判定の有効状態に差があります。");
        var pens=room.Furniture.GetComponentsInChildren<ToyosuDrawingPen>(true);
        if(pens.Length!=3) throw new InvalidDataException("同期ペンが三本ありません。");
        foreach(var pen in pens) if(!pen.gameObject.activeInHierarchy || !pen.board.gameObject.activeInHierarchy ||
            !UdonSharpEditor.UdonSharpEditorUtility.GetBackingUdonBehaviour(pen).enabled ||
            !pen.GetComponent<Renderer>().enabled || !pen.GetComponent<Collider>().enabled)
            throw new InvalidDataException("掲示物の切替によって同期ペンが停止しました。");
    }

    /// <summary>
    /// カメラの実描画を文字なしで読み取り、必要な画角をPNGで保存します。
    /// 引数 camera（Camera）、room（Transform）、eye・aim（Vector3、室内座標）、name（string、保存不要ならnull）。返り値は画素列（Color32[]）です。
    /// </summary>
    static Color32[] Shot(Camera camera,Transform room,Vector3 eye,Vector3 aim,string name)
    {
        camera.transform.SetPositionAndRotation(room.TransformPoint(eye),Quaternion.LookRotation(room.TransformVector(aim-eye),room.up));
        Canvas.ForceUpdateCanvases(); camera.Render();
        RenderTexture.active=camera.targetTexture;
        var texture=new Texture2D(Width,Height,TextureFormat.RGB24,false);
        try
        {
            texture.ReadPixels(new Rect(0,0,Width,Height),0,0); texture.Apply(false);
            if(name!=null) File.WriteAllBytes("Build/テントの室内設定/"+name+".png",texture.EncodeToPNG());
            return texture.GetPixels32();
        }
        finally {Object.DestroyImmediate(texture);}
    }

    /// <summary>
    /// 真ん中の矩形で8ビットの色差が9以上の画素の割合を求めます。
    /// 引数 a・b（Color32[]）は同一視点の画像、half（float）は中心から横・縦に調べる割合です。返り値（double）は変化した画素の割合です。
    /// </summary>
    static double Difference(Color32[] a,Color32[] b,float half)
    {
        int changed=0, count=0;
        for(int y=(int)(Height*(.5f-half));y<Height*(.5f+half);y++)
            for(int x=(int)(Width*(.5f-half));x<Width*(.5f+half);x++)
            {
                int i=y*Width+x; count++;
                if(Math.Abs(a[i].r-b[i].r)>8 || Math.Abs(a[i].g-b[i].g)>8 || Math.Abs(a[i].b-b[i].b)>8) changed++;
            }
        return (double)changed/count;
    }

    /// <summary>
    /// 支柱と縫い目を避けた同一箇所の25×25画素から表示色を測ります。
    /// 引数 image（Color32[]）は描画結果、x・y（float）は左上基準の位置比率です。返り値（Color32）は平均色です。
    /// </summary>
    static Color32 Patch(Color32[] image,float x,float y)
    {
        int red=0,green=0,blue=0;
        int column=(int)(Width*x), row=Height-1-(int)(Height*y);
        for(int v=-12;v<=12;v++)
            for(int u=-12;u<=12;u++)
            {
                var pixel=image[(row+v)*Width+column+u];
                red+=pixel.r; green+=pixel.g; blue+=pixel.b;
            }
        return new Color32((byte)((red+312)/625),(byte)((green+312)/625),(byte)((blue+312)/625),255);
    }
}

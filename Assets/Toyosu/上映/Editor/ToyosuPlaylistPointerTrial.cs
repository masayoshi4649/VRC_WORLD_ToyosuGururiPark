using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRC.SDK3.ClientSim;
using VRC.SDK3.Components;
using VRC.Udon;
using Object=UnityEngine.Object;

/// <summary>屋外の浮遊一覧を、実際のＵＩの当たり判定とポインターイベントを通して操作します。</summary>
internal static class ToyosuPlaylistPointerTrial
{
    /// <summary>
    /// 撮影専用カメラからシミュレーターの案内面を除き、元の面と同じ画素で見え方と照準を比較します。
    /// 引数 cam（Camera）は一覧の実景を撮るカメラ、scrolled（bool）は末尾の２枚目なら真です。返り値はvoidです。
    /// </summary>
    internal static void IsolateSimulatorMenu(Camera cam,bool scrolled)
    {
        var menu=Resources.FindObjectsOfTypeAll<ClientSimMenu>().FirstOrDefault(item=>item.gameObject.scene.IsValid());
        if (!menu) throw new InvalidDataException("実行中のClientSimシステムから案内メニューを取得できませんでした。");
        var menuObject=(GameObject)new UnityEditor.SerializedObject(menu).FindProperty("menu").objectReferenceValue;
        var panel=menuObject.GetComponent<Canvas>();
        if (!panel) throw new InvalidDataException("ClientSimが実際に使う案内メニューにキャンバスがありません。");
        int layer=panel.gameObject.layer, bit=1<<layer;
        var world=UnityEngine.SceneManagement.SceneManager.GetSceneByPath("Assets/Toyosu/豊洲ぐるり公園.unity");
        if (Object.FindObjectsOfType<Canvas>(true).Any(c=>c.gameObject.scene==world && c.gameObject.layer==layer && !c.GetComponentInParent<ClientSimMenu>()))
            throw new InvalidDataException("実景のキャンバスがシミュレーターの案内専用レイヤーと重なっています。");
        if (scrolled) { cam.cullingMask&=~bit; return; }
        bool enabled=panel.enabled;
        Debug.Log("実行中の案内メニュー "+menu.name+"/"+panel.name+" を撮影画素で独立照合します。表示 "+
            panel.isActiveAndEnabled+"、ページ "+menu.GetDisplayedPage()+"、レイヤー "+LayerMask.LayerToName(layer)+"。");

        // ----------------------------------------
        var previous=RenderTexture.active;
        var target=cam.targetTexture;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try
        {
            var original=CameraPixels(cam,image);
            panel.enabled=false;
            var withoutPanel=CameraPixels(cam,image);
            panel.enabled=enabled;
            cam.cullingMask&=~bit;
            var cameraOnly=CameraPixels(cam,image);
            int x0=image.width,y0=image.height,x1=-1,y1=-1,changed=0,additional=0;
            for (int i=0;i<original.Length;i++)
            {
                if (Different(withoutPanel[i],cameraOnly[i])) additional++;
                if (!Different(original[i],withoutPanel[i])) continue;
                int x=i%image.width,y=i/image.width;
                x0=Math.Min(x0,x); y0=Math.Min(y0,y); x1=Math.Max(x1,x); y1=Math.Max(y1,y); changed++;
            }
            if (additional>Mathf.Max(30,changed*.01f))
                throw new InvalidDataException("撮影用レイヤー除外で案内面以外の画素も"+additional+"点変化しました。");
            if (changed>0)
            {
                var pixel=new Vector2((x0+x1)*.5f,(y0+y1)*.5f);
                var ray=cam.ScreenPointToRay(pixel);
                var physical=FirstSolidOrPanel(ray.origin,ray.GetPoint(35f));
                Debug.Log("撮影に写ったSDK案内は "+menu.name+"/"+panel.name+"、表示ページ "+menu.GetDisplayedPage()+
                    "、専用レイヤー "+LayerMask.LayerToName(layer)+"。案内自身を無効化して変わる画素 "+changed+
                    "、左上原点の範囲 ("+x0+","+(image.height-1-y1)+")～("+x1+","+(image.height-1-y0)+
                    ")。撮影カメラのみから除いた場合との差 "+additional+"画素。中央照準が指す実景の物理形状は「"+
                    (physical ? physical.name : "命中なし")+"」、世界空間ＵＩは「"+WorldGraphic(cam,pixel,world)+"」。");
            }
            else Debug.Log("撮影時のシミュレーター案内は画角外でした。専用レイヤーを撮影カメラから除きました。");
        }
        finally
        {
            panel.enabled=enabled;
            RenderTexture.active=previous;
            Object.DestroyImmediate(image);
        }
    }

    /// <summary>
    /// 同じ時刻と視点で１枚分の画素を読み出します。引数 cam（Camera）は撮影視点、image（Texture2D）は読取先です。
    /// 返り値（Color32[]）は左下から並ぶ画素です。
    /// </summary>
    static Color32[] CameraPixels(Camera cam,Texture2D image)
    {
        cam.Render(); RenderTexture.active=cam.targetTexture;
        image.ReadPixels(new Rect(0,0,image.width,image.height),0,0,false);
        return image.GetPixels32();
    }

    /// <summary>
    /// ８ビットの丸めを除いた色差を判定します。引数 a・b（Color32）は比較色です。返り値（bool）は有意な色差があれば真です。
    /// </summary>
    static bool Different(Color32 a,Color32 b)
    {
        return Math.Abs(a.r-b.r)>5 || Math.Abs(a.g-b.g)>5 || Math.Abs(a.b-b.b)>5;
    }

    /// <summary>
    /// 写真上の照準が届く一番近い実景のＵＩ部品を探します。引数 cam（Camera）は撮影視点、
    /// pixel（Vector2）は左下原点の画素、scene（Scene）はワールドです。返り値（string）は部品名です。
    /// </summary>
    static string WorldGraphic(Camera cam,Vector2 pixel,UnityEngine.SceneManagement.Scene scene)
    {
        var data=new PointerEventData(EventSystem.current){position=pixel};
        var hits=new List<RaycastResult>();
        foreach (var caster in Object.FindObjectsOfType<GraphicRaycaster>())
        {
            var canvas=caster.GetComponent<Canvas>();
            if (!canvas || canvas.gameObject.scene!=scene || canvas.renderMode!=RenderMode.WorldSpace || canvas.GetComponentInParent<ClientSimMenu>()) continue;
            var original=canvas.worldCamera;
            try { canvas.worldCamera=cam; caster.Raycast(data,hits); }
            finally { canvas.worldCamera=original; }
        }
        var first=hits.OrderBy(hit=>hit.distance).ThenByDescending(hit=>hit.depth).FirstOrDefault();
        return first.isValid ? first.gameObject.name : "命中なし";
    }

    // ----------------------------------------

    /// <summary>
    /// ６４曲を開いた状態で、遮蔽・スクロール・枠外除外・選択・閉じた後の照準を検査します。
    /// 引数 deck（UdonBehaviour）は屋外の上映装置です。返り値はvoidです。
    /// </summary>
    internal static void Verify(UdonBehaviour deck)
    {
        var root=(GameObject)deck.GetProgramVariable("popupRoot");
        var rows=(Button[])deck.GetProgramVariable("popupButtons");
        var ids=(int[])deck.GetProgramVariable("entryIds");
        var scroll=(ScrollRect)deck.GetProgramVariable("popupScroll");
        var canvas=root.GetComponent<Canvas>();
        var caster=root.GetComponent<GraphicRaycaster>();
        var close=root.transform.Find("閉じる").GetComponent<Button>();
        if (!root.activeInHierarchy || ids.Length!=64 || !scroll.viewport.GetComponent<RectMask2D>() || !EventSystem.current)
            throw new InvalidDataException("照準検査には開いた屋外一覧・６４曲・マスク・イベントシステムが必要です。");
        int chosen=(int)deck.GetProgramVariable("selectedId");
        float previous=scroll.verticalNormalizedPosition;
        var oldCamera=canvas.worldCamera;
        var cam=new GameObject("一覧に照準を合わせる試験用カメラ").AddComponent<Camera>();
        cam.enabled=false; cam.nearClipPlane=.02f; cam.farClipPlane=8f; cam.fieldOfView=67f;
        var target=new RenderTexture(1024,768,16);
        cam.targetTexture=target;
        var witness=new GameObject("閉じた一覧の後ろで照準を受ける試験片").AddComponent<BoxCollider>();
        witness.size=Vector3.one*.045f;
        try
        {
            canvas.worldCamera=cam;
            scroll.verticalNormalizedPosition=1f;
            Layout(scroll);
            VerifyPrintedRows(deck,cam,scroll);
            Transform anchor=root.transform.parent;
            var middle=Vector3.Lerp(anchor.position,root.transform.position,.52f)-anchor.forward*2.15f;
            foreach(float height in new[]{1.05f,1.85f})
            {
                var eye=middle; eye.y=anchor.position.y-.49f+height;
                cam.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(root.transform.position-eye,Vector3.up));
                cam.Render(); Physics.SyncTransforms();
                foreach(var face in new[]{rows[0],rows[7],close})
                {
                    var center=Center((RectTransform)face.transform);
                    var obstacle=FirstSolidOrPanel(eye,center);
                    if (obstacle!=root.GetComponent<BoxCollider>())
                        throw new InvalidDataException("屋外の目高"+height+"mから「"+face.name+"」を指した物理照準の最前面は「"+
                            (obstacle ? obstacle.name : "命中なし")+"」です。");
                    if (Pointer(caster,cam,center).pointerCurrentRaycast.gameObject!=face.gameObject)
                        throw new InvalidDataException("屋外の目高"+height+"mから「"+face.name+"」を指したＵＩ照準が別の部品に当たりました。");
                }
            }

            // ----------------------------------------
            Vector3 slot=Center((RectTransform)rows[0].transform);
            var wheel=Pointer(caster,cam,slot);
            wheel.scrollDelta=Vector2.down*3f;
            ExecuteEvents.ExecuteHierarchy(wheel.pointerCurrentRaycast.gameObject,wheel,ExecuteEvents.scrollHandler);
            Layout(scroll);
            var after=Pointer(caster,cam,slot).pointerCurrentRaycast.gameObject;
            if (after!=rows[2].gameObject)
                throw new InvalidDataException("ホイール３刻み後に同じ照準位置から３曲目を指せません。");
            var clipped=(RectTransform)rows[2].transform;
            var above=clipped.TransformPoint(new Vector2(clipped.rect.center.x,clipped.rect.yMax-2f));
            var visible=Center(clipped);
            if (scroll.viewport.rect.Contains(scroll.viewport.InverseTransformPoint(above)) ||
                !scroll.viewport.rect.Contains(scroll.viewport.InverseTransformPoint(visible)) ||
                Hits(caster,cam,above).Any(h=>h.gameObject==rows[2].gameObject) ||
                Pointer(caster,cam,visible).pointerCurrentRaycast.gameObject!=rows[2].gameObject)
                throw new InvalidDataException("表示枠から一部はみ出した３曲目の内外の照準判定が一致しません。");

            // ----------------------------------------
            DragToEnd(scroll.verticalScrollbar,caster,cam);
            Layout(scroll);
            if (scroll.verticalNormalizedPosition>.015f)
                throw new InvalidDataException("つまみを下端までドラッグしても末尾に移動できません。");
            Click(rows[63],caster,cam);
            if ((int)deck.GetProgramVariable("selectedId")!=ids[63])
                throw new InvalidDataException("表示された末尾行を照準で押しても６４曲目が選ばれません。");
            var aim=Center((RectTransform)close.transform);
            var eyePosition=cam.transform.position;
            witness.transform.position=aim+(aim-eyePosition).normalized*.12f;
            Physics.SyncTransforms();
            Click(close,caster,cam);
            Physics.SyncTransforms();
            var all=new List<RaycastResult>();
            var pointing=new PointerEventData(EventSystem.current){position=cam.WorldToScreenPoint(aim)};
            EventSystem.current.RaycastAll(pointing,all);
            if (root.activeInHierarchy || all.Any(h=>h.gameObject.transform.IsChildOf(root.transform)) ||
                FirstSolidOrPanel(eyePosition,witness.transform.position)!=witness)
                throw new InvalidDataException("閉じた浮遊リストが背後への物理またはＵＩ照準を妨げています。");
            Debug.Log("屋外の目高1.05・1.85mで見出し側と下端のボタンに照準が到達。ホイールで１→３曲目、部分的に枠外に出た行の除外、つまみで６４曲目まで移動・照準選択、閉鎖後に背後の試験片まで通過しました。");
        }
        finally
        {
            if (!root.activeSelf)
            {
                deck.SendCustomEvent("TogglePopup");
                deck.SetProgramVariable("popupSince",Time.realtimeSinceStartup-1f);
                deck.RunEvent("_update");
            }
            scroll.StopMovement(); scroll.verticalNormalizedPosition=previous; Layout(scroll);
            int index=Array.IndexOf(ids,chosen);
            // 独立した試験の選択だけを片付け、呼び出し元の撮影と次の操作を元の状態で続ける。
            if (index>=0) rows[index].onClick.Invoke();
            canvas.worldCamera=oldCamera; cam.targetTexture=null;
            Object.DestroyImmediate(witness.gameObject); Object.DestroyImmediate(cam.gameObject);
            target.Release(); Object.DestroyImmediate(target);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 空白なしの長いURLと和文混じりの題を64行に入れ、番号と本文の実描画を８行ずつ読み取ります。
    /// 引数 deck（UdonBehaviour）は上映機器、cam（Camera）は試験用視点、scroll（ScrollRect）は一覧です。返り値はvoidです。
    /// </summary>
    static void VerifyPrintedRows(UdonBehaviour deck,Camera cam,ScrollRect scroll)
    {
        var titles=(Text[])deck.GetProgramVariable("popupRows");
        var marks=(Text[])deck.GetProgramVariable("popupMarks");
        var numbers=titles.Select(t=>t.transform.parent.Find("曲順").GetComponent<Text>()).ToArray();
        var original=titles.Select(t=>t.text).ToArray();
        if (original.Any(string.IsNullOrWhiteSpace) || numbers.Where((n,i)=>n.text!=(i+1).ToString("00")).Any() ||
            !marks[0].font.HasCharacter('▶') || !titles[0].font.HasCharacter('豊'))
            throw new InvalidDataException("実データから64個の表題・連番、または必要な日本語と再生記号を用意できません。");
        var plane=scroll.GetComponentInParent<Canvas>().transform;
        var buffer=new Texture2D(cam.targetTexture.width,cam.targetTexture.height,TextureFormat.RGB24,false);
        var previous=RenderTexture.active;
        int oldMask=cam.cullingMask;
        float oldFar=cam.farClipPlane;
        string longUrl="https://example.org/"+new string('w',1980);
        string japanese=string.Concat(Enumerable.Repeat("東京湾の夜景と豊洲ぐるり公園・TokyoBay潮風と花火",10));
        int leastNumber=int.MaxValue,leastTitle=int.MaxValue;
        try
        {
            for(int i=0;i<titles.Length;i++) titles[i].text=i%2==0 ? japanese+(i+1) : longUrl+(i+1);
            cam.transform.SetPositionAndRotation(plane.position-plane.forward*2f,plane.rotation);
            cam.orthographic=true;
            cam.orthographicSize=1.16f/cam.aspect;
            cam.cullingMask=1<<plane.gameObject.layer; cam.farClipPlane=2.1f;
            for(int page=0;page<8;page++)
            {
                scroll.verticalNormalizedPosition=1f-page/7f;
                Layout(scroll);
                var ink=CameraPixels(cam,buffer);
                if (page==0) File.WriteAllBytes("Logs/曲順と長い表題の表示検査.png",buffer.EncodeToPNG());
                foreach(var label in titles) label.enabled=false;
                foreach(var label in numbers) label.enabled=false;
                Canvas.ForceUpdateCanvases();
                var bare=CameraPixels(cam,buffer);
                var mask=ProjectedRect(cam,scroll.viewport,buffer);
                for (int index=page*8;index<page*8+8;index++)
                {
                    var orderBox=ProjectedRect(cam,numbers[index].rectTransform,buffer);
                    var titleBox=ProjectedRect(cam,titles[index].rectTransform,buffer);
                    int numberInk=InkInRect(ink,bare,orderBox,buffer.width);
                    int titleInk=InkInRect(ink,bare,titleBox,buffer.width);
                    if (numberInk<12 || titleInk<45)
                        throw new InvalidDataException("曲順"+(index+1)+"の実際の描画が欠けています。番号 "+numberInk+"画素、表題 "+titleInk+"画素。");
                    leastNumber=Math.Min(leastNumber,numberInk); leastTitle=Math.Min(leastTitle,titleInk);
                }
                // 本文を消したとき、右側の余白やスクロールバーまで色が変わると長い文字列が枠外に漏れている。
                var outside=new RectInt(mask.xMax+2,mask.yMin,Math.Max(0,buffer.width-mask.xMax-2),mask.height);
                if (InkInRect(ink,bare,outside,buffer.width)>3)
                    throw new InvalidDataException("長い表題が一覧の右端からはみ出しています。");
                foreach(var label in numbers) label.enabled=true;
                foreach(var label in titles) label.enabled=true;
            }
            Debug.Log("64行の実描画で全番号と全本文を確認しました。長いURLと日本語の混在題で欠落0行。番号の最小 "+leastNumber+
                "画素、本文の最小 "+leastTitle+"画素。８つのスクロール範囲すべてで右端の切り取りを確認しました。");
        }
        finally
        {
            for(int i=0;i<titles.Length;i++) { titles[i].text=original[i]; titles[i].enabled=true; numbers[i].enabled=true; }
            scroll.verticalNormalizedPosition=1f; Layout(scroll);
            cam.orthographic=false; cam.cullingMask=oldMask; cam.farClipPlane=oldFar;
            RenderTexture.active=previous; Object.DestroyImmediate(buffer);
        }
    }

    /// <summary>
    /// 正面撮影した矩形を実画像の画素座標へ投影します。引数 cam（Camera）は視点、rect（RectTransform）は矩形、
    /// image（Texture2D）は画像です。返り値（RectInt）は画像内の範囲です。
    /// </summary>
    static RectInt ProjectedRect(Camera cam,RectTransform rect,Texture2D image)
    {
        var corners=new Vector3[4];
        rect.GetWorldCorners(corners);
        var start=cam.WorldToScreenPoint(corners[0]); var end=cam.WorldToScreenPoint(corners[2]);
        int x0=Mathf.Clamp(Mathf.CeilToInt(start.x),0,image.width), y0=Mathf.Clamp(Mathf.CeilToInt(start.y),0,image.height);
        int x1=Mathf.Clamp(Mathf.FloorToInt(end.x),x0,image.width), y1=Mathf.Clamp(Mathf.FloorToInt(end.y),y0,image.height);
        return new RectInt(x0,y0,x1-x0,y1-y0);
    }

    /// <summary>
    /// 文字の表示と非表示を比較して描画画素を数えます。引数 ink・bare（Color32[]）は比較する画像、
    /// box（RectInt）は範囲、stride（int）は画像幅です。返り値（int）は有意に変化した画素数です。
    /// </summary>
    static int InkInRect(Color32[] ink,Color32[] bare,RectInt box,int stride)
    {
        int count=0;
        for(int y=box.yMin;y<box.yMax;y++)
            for(int x=box.xMin;x<box.xMax;x++)
                if(Different(ink[y*stride+x],bare[y*stride+x])) count++;
        return count;
    }

    // ----------------------------------------

    /// <summary>
    /// 一覧の位置とマスクをその場で更新します。引数 scroll（ScrollRect）は曲一覧です。返り値はvoidです。
    /// </summary>
    static void Layout(ScrollRect scroll)
    {
        Canvas.ForceUpdateCanvases();
        scroll.Rebuild(CanvasUpdate.PostLayout);
        Canvas.ForceUpdateCanvases();
    }

    /// <summary>
    /// 表示矩形の中央を世界座標に変換します。引数 rect（RectTransform）は矩形です。返り値（Vector3）は世界座標です。
    /// </summary>
    static Vector3 Center(RectTransform rect) { return rect.TransformPoint(rect.rect.center); }

    /// <summary>
    /// 照準が最初に当たる物体または操作面を探します。
    /// 引数 eye・point（Vector3）は目と照準先です。返り値（Collider）は命中した物体、未命中ならnullです。
    /// </summary>
    static Collider FirstSolidOrPanel(Vector3 eye,Vector3 point)
    {
        var delta=point-eye;
        return Physics.RaycastAll(eye,delta.normalized,delta.magnitude+.03f,~0,QueryTriggerInteraction.Collide)
            .OrderBy(hit=>hit.distance).Select(hit=>hit.collider)
            .FirstOrDefault(c=>!c.isTrigger || c.GetComponentInParent<VRCUiShape>());
    }

    /// <summary>
    /// 実際のＵＩ照準で表示とマスクを判定します。
    /// 引数 caster（GraphicRaycaster）・cam（Camera）・point（Vector3）は対象面・視点・世界座標です。返り値は命中順のList&lt;RaycastResult&gt;です。
    /// </summary>
    static List<RaycastResult> Hits(GraphicRaycaster caster,Camera cam,Vector3 point)
    {
        var data=new PointerEventData(EventSystem.current){position=cam.WorldToScreenPoint(point)};
        var hits=new List<RaycastResult>();
        caster.Raycast(data,hits);
        return hits;
    }

    /// <summary>
    /// 最前のＵＩを指すポインターを用意します。
    /// 引数 caster（GraphicRaycaster）・cam（Camera）・point（Vector3）は対象面・視点・世界座標です。返り値はPointerEventDataです。
    /// </summary>
    static PointerEventData Pointer(GraphicRaycaster caster,Camera cam,Vector3 point)
    {
        var hit=Hits(caster,cam,point).FirstOrDefault();
        if (!hit.isValid) throw new InvalidDataException("浮遊一覧のＵＩに照準が当たりません。世界座標 "+point);
        return new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left,position=hit.screenPosition,
            pressPosition=hit.screenPosition,pointerCurrentRaycast=hit,pointerPressRaycast=hit};
    }

    /// <summary>
    /// 最前のボタンへ押下・解放・クリックを送ります。
    /// 引数 face（Button）は期待するボタン、caster（GraphicRaycaster）・cam（Camera）は対象面と視点です。返り値はvoidです。
    /// </summary>
    static void Click(Button face,GraphicRaycaster caster,Camera cam)
    {
        var data=Pointer(caster,cam,Center((RectTransform)face.transform));
        var front=data.pointerCurrentRaycast.gameObject;
        if (ExecuteEvents.GetEventHandler<IPointerClickHandler>(front)!=face.gameObject)
            throw new InvalidDataException("「"+face.name+"」の手前に「"+front.name+"」があります。");
        var pressed=ExecuteEvents.ExecuteHierarchy(front,data,ExecuteEvents.pointerDownHandler);
        data.pointerPress=pressed;
        ExecuteEvents.Execute(pressed,data,ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(pressed,data,ExecuteEvents.pointerClickHandler);
    }

    /// <summary>
    /// つまみに照準を合わせ、実イベントで縦の可動域の下端まで引きます。
    /// 引数 bar（Scrollbar）はスクロールバー、caster（GraphicRaycaster）・cam（Camera）は対象面と視点です。返り値はvoidです。
    /// </summary>
    static void DragToEnd(Scrollbar bar,GraphicRaycaster caster,Camera cam)
    {
        var handle=bar.handleRect;
        var data=Pointer(caster,cam,Center(handle));
        var front=data.pointerCurrentRaycast.gameObject;
        var drag=ExecuteEvents.GetEventHandler<IDragHandler>(front);
        if (drag!=bar.gameObject) throw new InvalidDataException("つまみのドラッグ先がスクロールバーではありません。");
        data.pointerDrag=drag;
        data.pointerPress=ExecuteEvents.ExecuteHierarchy(front,data,ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(drag,data,ExecuteEvents.initializePotentialDrag);
        ExecuteEvents.Execute(drag,data,ExecuteEvents.beginDragHandler);
        var track=(RectTransform)handle.parent;
        data.position=cam.WorldToScreenPoint(track.TransformPoint(new Vector2(track.rect.center.x,track.rect.yMin+1f)));
        data.delta=data.position-data.pressPosition;
        ExecuteEvents.Execute(drag,data,ExecuteEvents.dragHandler);
        ExecuteEvents.Execute(drag,data,ExecuteEvents.endDragHandler);
        ExecuteEvents.Execute(data.pointerPress,data,ExecuteEvents.pointerUpHandler);
    }
}

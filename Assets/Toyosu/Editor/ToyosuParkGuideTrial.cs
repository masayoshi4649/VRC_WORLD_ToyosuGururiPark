using System;
using System.IO;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

/// <summary>地図の区画面に照準を当て、到着位置、実人数、テントの入室制限を照合します。</summary>
public static class ToyosuParkGuideTrial
{
    const string Session = "豊洲.水辺案内の実動検査";
    static ToyosuParkGuide guide;
    static UdonBehaviour program, roomProgram;
    static int phase, lastFrame;
    static double after, deadline;
    static VRCPlayerApi firstGuest, secondGuest;
    static VRC.SDK3.Components.VRCStation testBench;
    static int pendingZone = -1, summonPhase;
    static Vector3 fixedPosition;
    static Quaternion fixedRotation;
    static bool previousVr;
    static bool sawHint, sawFade;
    static float hintStarted;

    /// <summary>
    /// 一枚の地図で全区画を狙い、足元・表示・屋内外の境界を保存シーン上で照合します。
    /// 引数はありません。返り値はありません（void）。不一致時は例外を送出します。
    /// </summary>
    public static void Verify()
    {
        Physics.SyncTransforms();
        var service = Object.FindObjectOfType<ToyosuParkGuide>();
        if (!service || !service.tentRooms || service.tentEntrances.Length != 2)
            throw new InvalidDataException("地図と２室の入口が接続されていません。");
        var source=UdonSharpEditorUtility.GetUdonSharpProgramAsset(service);
        var binary=source.GetSerializedUdonProgramAsset();
        if(!binary || !binary.RetrieveProgram().SymbolTable.GetExportedSymbols().Contains(nameof(ToyosuParkGuide.marker)))
        {
            ToyosuParkGuideBuilder.PreparePrograms();
            binary=source.GetSerializedUdonProgramAsset();
            if(!binary || !binary.RetrieveProgram().SymbolTable.GetExportedSymbols().Contains(nameof(ToyosuParkGuide.marker)))
                throw new InvalidDataException("コンパイル済みの実行用地図に現在地の表示がありません。");
        }
        if (service.boardRoot.gameObject.activeSelf || service.hintRoot.gameObject.activeSelf || !service.closeButton ||
            !service.boardFace || !service.boardFace.transform.IsChildOf(service.boardRoot))
            throw new InvalidDataException("個人地図が初期状態で園路に置かれています。");
        var target = service.landings[0];
        Vector3 eye = target.position + Vector3.up*1.55f;
        Transform panel = service.boardRoot;
        Vector3 savedPosition=panel.position;
        Quaternion savedRotation=panel.rotation;
        try
        {
            panel.SetPositionAndRotation(eye+target.forward,target.rotation);
            panel.gameObject.SetActive(true);
            Physics.SyncTransforms();
            VerifyVisible(service,eye);
            if (FirstMapHit(eye,service.closeButton.transform.position)!=service.closeButton)
                throw new InvalidDataException("個人地図を閉じる操作面を指せません。");
        }
        finally
        {
            panel.gameObject.SetActive(false);
            panel.SetPositionAndRotation(savedPosition,savedRotation);
            Physics.SyncTransforms();
        }
    }

    /// <summary>
    /// 表示中の個人地図の14区画と閉じる操作面を、目線から指せることを確かめます。
    /// 引数は集計装置（ToyosuParkGuide）と目の位置（Vector3）。返り値はありません。
    /// </summary>
    static void VerifyVisible(ToyosuParkGuide service, Vector3 eye)
    {
        int zones = service.landings.Length;
        Canvas face=service.boardFace;
        if (zones != 14 || !service.marker || !service.marker.IsChildOf(face.transform) ||
            service.mapAreas.Length != zones || service.mapCounts.Length != zones)
            throw new InvalidDataException("案内図の現在地、行き先と人数の数が一致しません。");
        var images=face.GetComponentsInChildren<RawImage>(true);
        var markerImage=service.marker.GetComponent<RawImage>();
        if (!markerImage || service.boardRoot.GetComponentsInChildren<Canvas>(true).Length!=1 ||
            images.Count(img=>img.texture==markerImage.texture)!=1 ||
            images.Count(img=>img.texture && img.texture.name=="護岸と集計区画")!=1 ||
            face.GetComponentsInChildren<Button>(true).Length!=0 ||
            face.GetComponentsInChildren<Text>(true).Any(t=>t.text!="0人" && t.text!="×"))
            throw new InvalidDataException("単一の地図画像・現在地印・人数表示の構成を確認できません。");
        VerifyCountSpacing(service);
        Vector2 reference=service.MapPixel(service.landings[0].position);
        for (int zone = 0; zone < zones; zone++)
        {
            var target = service.landings[zone];
            if (!target || service.ZoneAt(target.position) != zone || service.ZoneAt(target.position + Vector3.up*30) != -1)
                throw new InvalidDataException("転移先を実際の区画に分類できません。番号 "+zone);
            var stops = Physics.OverlapCapsule(target.position + Vector3.up * .27f,
                target.position + Vector3.up * 1.55f, .22f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (stops.Length != 0)
                throw new InvalidDataException("地図の転移先が塞がれています。区画 "+zone+" "+string.Join("、",stops.Select(c=>c.name)));
            Vector2 pixel=service.MapPixel(target.position);
            float meters=Vector3.ProjectOnPlane(target.position-service.landings[0].position,Vector3.up).magnitude;
            if (pixel.x<service.mapRect.x || pixel.y<service.mapRect.y ||
                pixel.x>service.mapRect.x+service.mapRect.z || pixel.y>service.mapRect.y+service.mapRect.w ||
                Mathf.Abs(Vector2.Distance(pixel,reference)-meters*service.mapView.z)>.12f)
                throw new InvalidDataException("単一地図上の距離と園路の実測距離が一致しません。区画 "+zone);
        }
        for(int zone=0; zone<zones; zone++)
        {
            var area=service.mapAreas[zone];
            if (!area || area.area!=zone || area.guide!=service || !service.mapCounts[zone] ||
                !service.mapCounts[zone].transform.IsChildOf(face.transform))
                throw new InvalidDataException("区画の物理操作面と人数表示が一致しません。");
            var collider=area.GetComponent<MeshCollider>();
            if (!collider || !collider.sharedMesh || collider.convex)
                throw new InvalidDataException("地図の多角形の形を保った操作面がありません。"+area.name);
            if (FirstMapHit(eye,MapAim(collider))!=area)
                throw new InvalidDataException("最前面の区画と選択先が一致しません。区画 "+zone);
            Vector2 feetPixel=service.MapPixel(service.landings[zone].position);
            var image=(RectTransform)service.marker.parent;
            Vector3 footprint=image.TransformPoint(new Vector3(feetPixel.x,-feetPixel.y,0));
            var caption=service.mapCounts[zone].rectTransform;
            Vector3 digits=caption.TransformPoint(caption.rect.center);
            if (FirstMapHit(eye,footprint)!=area)
                throw new InvalidDataException("園路の到着点またはテントの屋根を直接狙うと別の区画に当たります。区画 "+zone);
            if (FirstMapHit(eye,digits)!=area)
                throw new InvalidDataException("人数の文字の中央を直接狙うと別の区画に当たります。区画 "+zone);
            foreach(float x in new[]{-26f,26f})
                foreach(float y in new[]{-10f,10f})
                {
                    Vector3 corner=caption.TransformPoint(caption.rect.center+new Vector2(x,y));
                    if (FirstMapHit(eye,corner)!=area)
                        throw new InvalidDataException($"数字と「人」の端を直接狙うと別の区画に当たります。区画 {zone} 相対座標 {x}, {y}");
                }
        }
        VerifyBorders(service);
        if (service.ZoneAt(new Vector3(-400,2f,0f))>=0)
            throw new InvalidDataException("海にいる人が区画に計上されています。");
        if (service.MapPixel(new Vector3(-100000f,2f,100000f))!=new Vector2(-1,-1))
            throw new InvalidDataException("地図から遠く離れた場所にも現在地印が出ています。");
        Debug.Log($"一枚の地図で{zones}区画の人数表示・実コライダーへの照準、着地とテント境界を確認しました。");
    }

    /// <summary>
    /// 参加上限の二桁人数を描いた場合の文字幅と輪郭の厚みを含め、隣の人数表示と重ならないことを調べます。
    /// 引数は地図の本体（ToyosuParkGuide型）。返り値はありません（void）。
    /// </summary>
    static void VerifyCountSpacing(ToyosuParkGuide service)
    {
        var boxes=new Rect[service.mapCounts.Length];
        for(int zone=0; zone<boxes.Length; zone++)
        {
            var caption=service.mapCounts[zone];
            if(!caption) throw new InvalidDataException("人数表示が欠けています。区画 "+zone);
            var rect=caption.rectTransform;
            var outline=caption.GetComponent<Outline>();
            var settings=caption.GetGenerationSettings(Vector2.zero);
            float width=caption.cachedTextGeneratorForLayout.GetPreferredWidth("64人",settings)/caption.pixelsPerUnit;
            float height=caption.fontSize;
            var padding=outline ? outline.effectDistance : Vector2.zero;
            var extent=new Vector2(width*.5f+Mathf.Abs(padding.x),height*.5f+Mathf.Abs(padding.y));
            var low=service.boardFace.transform.InverseTransformPoint(rect.TransformPoint(rect.rect.center-extent));
            var high=service.boardFace.transform.InverseTransformPoint(rect.TransformPoint(rect.rect.center+extent));
            boxes[zone]=Rect.MinMaxRect(low.x,low.y,high.x,high.y);
            for(int other=0;other<zone;other++)
                if(boxes[zone].Overlaps(boxes[other]))
                    throw new InvalidDataException($"64人を表示すると区画 {zone} と {other} の人数が重なります。");
        }
    }

    /// <summary>
    /// 両テントの側面・入口・屋根の上を照合し、外側を室内に重複計上しないことを確かめます。
    /// 引数は地図の本体（ToyosuParkGuide型）。返り値はありません（void）。
    /// </summary>
    static void VerifyBorders(ToyosuParkGuide service)
    {
        int outdoor=service.landings.Length-2;
        for (int area=0;area<outdoor-1;area++)
        {
            int first=area==0?0:service.polygonEnds[area-1],join=service.polygonEnds[area],end=service.polygonEnds[area+1];
            var common=service.polygonPoints.Skip(first).Take(join-first).Where(leftPoint=>
                service.polygonPoints.Skip(join).Take(end-join).Any(rightPoint=>(leftPoint-rightPoint).sqrMagnitude<.0004f)).ToArray();
            if(common.Length<2) throw new InvalidDataException("隣接区画に共有される境界がありません。区画 "+area);
            Vector2 a=common[0],b=common.OrderByDescending(p=>(p-a).sqrMagnitude).First();
            Vector2 mid=(a+b)*.5f,side=new Vector2(a.y-b.y,b.x-a.x).normalized*.18f;
            Vector3 center=new Vector3(mid.x,2.1f,mid.y),offset=new Vector3(side.x,0,side.y);
            int left=service.ZoneAt(center-offset),right=service.ZoneAt(center+offset),edge=service.ZoneAt(center);
            if(edge!=area || Mathf.Min(left,right)!=area || Mathf.Max(left,right)!=area+1)
                throw new InvalidDataException("接する二つの屋外区画の中央線・両側を識別できません。区画 "+area);
        }
        // ----------------------------------------
        for(int r=0; r<2; r++)
        {
            var box=service.tentRooms.rooms[r];
            var half=box.size*.5f;
            Vector3 center=box.center+Vector3.up*(-half.y+.28f);
            foreach (var axis in new[]{Vector3.right*half.x,Vector3.left*half.x,Vector3.forward*half.z,Vector3.back*half.z})
            {
                Vector3 edge=center+axis;
                Vector3 inside=box.transform.TransformPoint(edge-axis.normalized*.10f);
                Vector3 outside=box.transform.TransformPoint(edge+axis.normalized*.10f);
                if(service.ZoneAt(inside)!=outdoor+r || service.ZoneAt(outside)<0 || service.ZoneAt(outside)>=outdoor)
                    throw new InvalidDataException("テント側面の内側と外側を別々に数えられません。室 "+(r+1));
            }
            Vector3 roof=box.transform.TransformPoint(box.center+Vector3.up*(half.y+1.75f));
            if(service.ZoneAt(roof)==outdoor+r || service.ZoneAt(service.tentEntrances[r].position)<0 ||
                service.ZoneAt(service.tentEntrances[r].position)>=outdoor)
                throw new InvalidDataException("屋根上または施錠時の入口をテントの中に数えています。");
        }
    }

    /// <summary>
    /// 初めの転移先から離れた園路にある通常のベンチを一席選びます。
    /// 引数 guide（ToyosuParkGuide）は各区画の案内装置。返り値はSDKの実際のVRCStationです。
    /// </summary>
    internal static VRC.SDK3.Components.VRCStation FindBench(ToyosuParkGuide guide)
    {
        return Object.FindObjectsOfType<VRC.SDK3.Components.VRCStation>().Where(s=>
            s.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal))
            .OrderBy(s=>Vector3.Distance(s.transform.position,guide.landings[7].position)).First();
    }

    /// <summary>
    /// 多角形の外接矩形で隣の区画を押さないよう、最も広く指せる三角形の内心を求めます。
    /// 引数 collider（MeshCollider型）は単一地図上の区画の操作面。返り値（Vector3型）は照準の世界座標です。
    /// </summary>
    internal static Vector3 MapAim(MeshCollider collider)
    {
        var mesh=collider.sharedMesh;
        var vertices=mesh.vertices;
        var faces=mesh.triangles;
        Vector3 point=Vector3.zero;
        float maximum=0;
        for(int i=0; i<faces.Length; i+=3)
        {
            Vector3 a=collider.transform.TransformPoint(vertices[faces[i]]);
            Vector3 b=collider.transform.TransformPoint(vertices[faces[i+1]]);
            Vector3 c=collider.transform.TransformPoint(vertices[faces[i+2]]);
            float ab=Vector3.Distance(a,b),bc=Vector3.Distance(b,c),ca=Vector3.Distance(c,a);
            float length=ab+bc+ca;
            if(length<.0001f) continue;
            float radius=Vector3.Cross(b-a,c-a).magnitude/length;
            if(radius<=maximum) continue;
            maximum=radius;
            point=(bc*a+ca*b+ab*c)/length;
        }
        if(maximum<=.0001f) throw new InvalidDataException("地図上で照準を向けられる面がありません。"+collider.name);
        return point;
    }

    /// <summary>
    /// 指し示した場所まで最初に当たる有効なコライダーから地図の区画を取得します。
    /// 引数 eye・aim（Vector3型）は目と照準。返り値（ToyosuGuideMapArea型）は最前面の行き先です。
    /// </summary>
    static ToyosuGuideMapArea FirstMapHit(Vector3 eye,Vector3 aim)
    {
        Vector3 ray=aim-eye;
        var hit=Physics.RaycastAll(eye,ray.normalized,ray.magnitude+.025f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Collide)
            .Where(h=>!h.collider.isTrigger || h.collider.GetComponent<ToyosuGuideMapArea>())
            .OrderBy(h=>h.distance).FirstOrDefault();
        return hit.collider ? hit.collider.GetComponent<ToyosuGuideMapArea>() : null;
    }

    // ----------------------------------------

    /// <summary>
    /// 保存済みの本番シーンで個人地図のClientSim検査を開始します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath,OpenSceneMode.Single);
        Verify();
        SessionState.SetBool(Session,true);
        Register();
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// スクリプト再読み込み後も検査を継続します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if (!SessionState.GetBool(Session,false)) return;
        summonPhase=0; sawHint=false; sawFade=false;
        phase=0; guide=null; program=null; roomProgram=null;
        firstGuest=null; secondGuest=null; pendingZone=-1; lastFrame=-1; after=0;
        deadline=EditorApplication.timeSinceStartup+240;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
    }

    /// <summary>
    /// 全区画の指差し転移、室内外の境界、施錠中の移動、退出と64人の表示を確認します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup>deadline) throw new TimeoutException("水辺地図の実動検査の時間切れ。段階 "+phase);
            if(!EditorApplication.isPlaying || !ClientSimMain.HasInstance() || !Networking.IsNetworkSettled ||
                !Utilities.IsValid(Networking.LocalPlayer) || lastFrame==Time.frameCount || EditorApplication.timeSinceStartup<after) return;
            lastFrame=Time.frameCount;
            if(!guide)
            {
                guide=Object.FindObjectOfType<ToyosuParkGuide>();
                program=UdonSharpEditorUtility.GetBackingUdonBehaviour(guide);
                roomProgram=UdonSharpEditorUtility.GetBackingUdonBehaviour(guide.tentRooms);
            }
            if(!program.HasDoneStart || !roomProgram.HasDoneStart) return;
            if (summonPhase<7) { CheckSummon(); return; }
            if(pendingZone>=0)
            {
                Press();
                pendingZone=-1;
                after=EditorApplication.timeSinceStartup+1.2;
                return;
            }
            int zones=guide.landings.Length;
            int tentOne=zones-2,tentTwo=zones-1,steps=zones;
            var totals=new int[zones];
            if(phase==0)
            {
                ClientSimMain.SpawnRemotePlayer("水辺の来訪者・甲");
                ClientSimMain.SpawnRemotePlayer("水辺の来訪者・乙");
                testBench=FindBench(guide);
                var entry=testBench.stationExitPlayerLocation;
                Networking.LocalPlayer.TeleportTo(entry.position,entry.rotation);
                testBench.UseStation(Networking.LocalPlayer);
            }
            else if(phase==1)
            {
                var station=Networking.LocalPlayer.GetClientSimPlayer().GetStationHandler().GetCurrentStation();
                if(station==null || station.GetStation()!=testBench) throw new InvalidDataException("ベンチに着席して地図を呼べません。");
                var people=VRCPlayerApi.GetPlayers(new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]);
                firstGuest=people.First(p=>p.displayName=="水辺の来訪者・甲");
                secondGuest=people.First(p=>p.displayName=="水辺の来訪者・乙");
                Place(firstGuest,guide.landings[tentOne].position);
                Place(secondGuest,guide.landings[tentTwo].position);
                PreparePress(0);
            }
            else if(phase<=steps+1)
            {
                int visit=phase-2,zone=visit%zones;
                VerifyArrival(guide.landings[zone],zone);
                if(visit==0 && Networking.LocalPlayer.GetClientSimPlayer().GetStationHandler().InStation())
                    throw new InvalidDataException("地図で移動後も出発地点のベンチに着席しています。");
                totals[tentOne]++; totals[tentTwo]++; totals[zone]++;
                VerifyCounts(totals);
                if(visit<steps-1) PreparePress(zone+1);
                else guide.tentRooms.lockLabels[1].GetComponentInParent<Button>().onClick.Invoke();
            }
            else if(phase==steps+2)
            {
                if(guide.tentRooms.lockLabels[1].text!="施錠中") throw new InvalidDataException("２室目が施錠されていません。");
                PreparePress(tentTwo);
            }
            else if(phase==steps+3)
            {
                int exterior=guide.ZoneAt(guide.tentEntrances[1].position);
                VerifyArrival(guide.tentEntrances[1],exterior);
                totals[tentOne]++; totals[tentTwo]++; totals[exterior]++;
                VerifyCounts(totals);
                PreparePress(tentOne);
            }
            else if(phase==steps+4)
            {
                VerifyArrival(guide.landings[tentOne],tentOne);
                guide.tentRooms.lockLabels[0].GetComponentInParent<Button>().onClick.Invoke();
            }
            else if(phase==steps+5)
            {
                if(guide.tentRooms.lockLabels[0].text!="施錠中") throw new InvalidDataException("１室目が施錠されていません。");
                PreparePress(tentOne);
            }
            else if(phase==steps+6)
            {
                int exterior=guide.ZoneAt(guide.tentEntrances[0].position);
                VerifyArrival(guide.tentEntrances[0],exterior);
                totals[tentOne]++; totals[tentTwo]++; totals[exterior]++;
                VerifyCounts(totals);
                ClientSimMain.RemovePlayer(firstGuest);
                Place(secondGuest,new Vector3(-400,2f,0));
                PreparePress(0);
            }
            else if(phase==steps+7)
            {
                VerifyArrival(guide.landings[0],0);
                totals[0]=1;
                VerifyCounts(totals);
                for(int i=VRCPlayerApi.GetPlayerCount();i<64;i++) ClientSimMain.SpawnRemotePlayer("湾岸の団体客"+i.ToString("00"));
            }
            else if(phase==steps+8)
            {
                if(VRCPlayerApi.GetPlayerCount()!=64) return;
                foreach(var peer in VRCPlayerApi.GetPlayers(new VRCPlayerApi[64]))
                    if(!peer.isLocal) Place(peer,guide.landings[1].position);
                PreparePress(1);
            }
            else
            {
                VerifyArrival(guide.landings[1],1);
                totals[1]=64;
                VerifyCounts(totals);
                Debug.Log($"一枚の地図で全{zones}区画を実際に指して巡回。両テントの入室と施錠時の入口転移、入退域・退出・現在地と64人の区画表示を確認しました。");
                Finish(0); return;
            }
            phase++;
            after=EditorApplication.timeSinceStartup+.95;
        }
        catch(Exception e){Debug.LogException(e);Finish(1);}
    }

    /// <summary>
    /// 呼出・振向きや歩行時の固定・再配置・閉じる操作と、VR両手長押しをSDKの入力イベントで照合します。
    /// 引数はありません。返り値はありません（void）。VRの有無だけを模擬し、実際のUdon入力配信を使います。
    /// </summary>
    static void CheckSummon()
    {
        var player=Networking.LocalPlayer;
        var sim=player.GetClientSimPlayer();
        var vr=typeof(ClientSimPlayer).GetProperty("IsUserVR");
        if(summonPhase==0)
        {
            if(!sawHint)
            {
                if(!guide.hintRoot.gameObject.activeSelf) return;
                if(guide.hintText.text!="E　地図を呼び出す" || guide.boardRoot.gameObject.activeSelf)
                    throw new InvalidDataException("入室直後の操作案内または地図の初期表示が一致しません。");
                sawHint=true;
                hintStarted=Time.time;
            }
            if(guide.hintRoot.gameObject.activeSelf)
            {
                if(guide.hintFade.alpha<.9f) sawFade=true;
                if(Time.time-hintStarted>7f) throw new InvalidDataException("初回の操作案内が消えません。");
                return;
            }
            if(!sawFade || Time.time-hintStarted<4f) throw new InvalidDataException("初回の案内が読める時間またはフェードがありません。");
            previousVr=sim.IsUserVR;
            if (guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("呼出前に個人地図が見えています。");
            program.SendCustomEvent(nameof(ToyosuParkGuide.Summon));
            fixedPosition=guide.boardRoot.position;
            fixedRotation=guide.boardRoot.rotation;
            player.TeleportTo(guide.landings[3].position,Quaternion.Euler(0,145,0));
        }
        else if(summonPhase==1)
        {
            if(!guide.boardRoot.gameObject.activeSelf || Vector3.Distance(guide.boardRoot.position,fixedPosition)>.003f ||
                Quaternion.Angle(guide.boardRoot.rotation,fixedRotation)>.1f) throw new InvalidDataException("移動で個人地図が追従しました。");
            program.SendCustomEvent(nameof(ToyosuParkGuide.Summon));
            if(Vector3.Distance(guide.boardRoot.position,fixedPosition)<2f) throw new InvalidDataException("開いた地図を呼び寄せられません。");
            Vector3 eye=player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            var close=FirstMapHit(eye,guide.closeButton.transform.position);
            if(close!=guide.closeButton) throw new InvalidDataException("×の操作面に当たりません。");
            UdonSharpEditorUtility.GetBackingUdonBehaviour(close).Interact();
            if(guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("×で地図が閉じません。");
            CheckVerticalPlacement(sim);
            vr.SetValue(sim,true);
            Grip(true,VRC.Udon.Common.HandType.LEFT);
        }
        else if(summonPhase==2)
        {
            if(guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("片手のグリップだけで地図が開きました。");
            Grip(true,VRC.Udon.Common.HandType.RIGHT);
        }
        else if(summonPhase==3)
        {
            if(!guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("両手の長押しで個人地図が開きません。");
            fixedPosition=guide.boardRoot.position;
            player.TeleportTo(guide.landings[2].position,Quaternion.identity);
        }
        else if(summonPhase==4)
        {
            if(Vector3.Distance(fixedPosition,guide.boardRoot.position)>.003f) throw new InvalidDataException("グリップ保持中に地図が再配置されました。");
            Grip(false,VRC.Udon.Common.HandType.LEFT); Grip(false,VRC.Udon.Common.HandType.RIGHT);
            Grip(true,VRC.Udon.Common.HandType.LEFT); Grip(true,VRC.Udon.Common.HandType.RIGHT);
        }
        else if(summonPhase==5)
        {
            if(Vector3.Distance(fixedPosition,guide.boardRoot.position)<2f) throw new InvalidDataException("両グリップで地図を呼び寄せられません。");
            Grip(false,VRC.Udon.Common.HandType.LEFT); Grip(false,VRC.Udon.Common.HandType.RIGHT);
            vr.SetValue(sim,previousVr);
            program.SendCustomEvent(nameof(ToyosuParkGuide.CloseBoard));
        }
        summonPhase++;
        after=EditorApplication.timeSinceStartup+1.25;
    }

    /// <summary>
    /// 頭を真下または真上に向けたとき、近くの床・天井の手前に表示面全体が収まることを確認します。
    /// 引数 sim（ClientSimPlayer）は入力を検査する本人です。返り値はありません（void）。
    /// </summary>
    static void CheckVerticalPlacement(ClientSimPlayer sim)
    {
        var head=sim.GetTrackingProvider().GetTrackingTransform(VRCPlayerApi.TrackingDataType.Head);
        var original=head.rotation;
        var surface=new GameObject("上下を向いたときの至近の床または天井");
        surface.AddComponent<BoxCollider>().size=new Vector3(2f,.02f,2f);
        try
        {
            foreach (int sign in new[]{-1,1})
            {
                Vector3 vertical=Vector3.up*sign;
                head.rotation=Quaternion.Euler(-89.8f*sign,32f,0f);
                surface.transform.position=head.position+vertical*.46f;
                Physics.SyncTransforms();
                program.SendCustomEvent(nameof(ToyosuParkGuide.Summon));
                var board=guide.boardRoot;
                Vector3 center=board.position-head.position;
                if(Vector3.Angle(head.forward,center)>2f || center.magnitude<.10f || center.magnitude>=.45f)
                    throw new InvalidDataException("上下を向いた呼出しで視線または至近面との間隔が一致しません。");
                foreach(float x in new[]{-.56f,.56f})
                    foreach(float y in new[]{-.308f,.308f})
                        if(Vector3.Dot(board.TransformPoint(new Vector3(x,y,0))-head.position,vertical)>=.45f)
                            throw new InvalidDataException("個人地図の端が床・天井に入っています。");
            }
        }
        finally
        {
            head.rotation=original;
            program.SendCustomEvent(nameof(ToyosuParkGuide.CloseBoard));
            Object.DestroyImmediate(surface);
            Physics.SyncTransforms();
        }
    }

    /// <summary>
    /// SDKの標準入力配信に左右のグリップを送ります。引数は押下状態（bool）と手（HandType）。返り値はありません。
    /// </summary>
    static void Grip(bool value, VRC.Udon.Common.HandType hand)
    {
        UdonManager.Instance.RunInputAction(UdonManager.UDON_INPUT_GRAB,new VRC.Udon.Common.UdonInputEventArgs(value,hand));
    }

    /// <summary>
    /// 個人地図を呼び、操作面が物理空間に現れた次のフレームで照準を合わせます。
    /// 引数 zone（int型）は指す区画です。返り値はありません（void）。
    /// </summary>
    static void PreparePress(int zone)
    {
        program.SendCustomEvent(nameof(ToyosuParkGuide.Summon));
        if (!guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("個人地図を呼び出せません。");
        pendingZone=zone;
    }

    /// <summary>
    /// SDKの実際の頭部位置から区画の面に当たったとき、そのUdonの標準Interactイベントを呼びます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void Press()
    {
        var area=guide.mapAreas[pendingZone];
        var eye=Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 aim=MapAim(area.GetComponent<MeshCollider>());
        var hit=FirstMapHit(eye,aim);
        if(hit!=area)throw new InvalidDataException($"地図の照準が区画{pendingZone}に届きません。目 {eye}・照準 {aim}・命中 {hit}");
        UdonSharpEditorUtility.GetBackingUdonBehaviour(hit).Interact();
    }

    /// <summary>
    /// 遠隔参加者をSDKから見える座標へ移します。
    /// 引数 who（VRCPlayerApi型）は参加者、feet（Vector3型）は足元。返り値はありません（void）。
    /// </summary>
    static void Place(VRCPlayerApi who,Vector3 feet)
    {
        var sim=who.GetClientSimPlayer();
        var controller=sim.GetPlayerController();
        if(controller!=null)controller.Teleport(feet,Quaternion.identity,false);
        else sim.transform.position=feet;
    }

    /// <summary>
    /// 転移先の着地点と区画、地図上の現在地印の位置を照合します。
    /// 引数 target（Transform型）は到着点、zone（int型）は期待する区画。返り値はありません（void）。
    /// </summary>
    static void VerifyArrival(Transform target,int zone)
    {
        Vector3 feet=Networking.LocalPlayer.GetPosition();
        if(Vector3.Distance(feet,target.position)>.7f || guide.ZoneAt(feet)!=zone)
            throw new InvalidDataException("着地または分類に差があります。区画 "+zone+" 位置 "+feet);
        if(guide.boardRoot.gameObject.activeSelf) throw new InvalidDataException("到着後に個人地図が開いたままです。");
        Vector2 pixel=guide.MapPixel(feet);
        Vector2 expected=new Vector2(pixel.x,-pixel.y);
        if(!guide.marker.gameObject.activeSelf || Vector2.Distance(guide.marker.anchoredPosition,expected)>.75f)
            throw new InvalidDataException("地図の現在地印と到着場所が一致しません。区画 "+zone);
    }

    /// <summary>
    /// 個人地図の全区画で、実際に描画される人数を読みます。
    /// 引数 totals（int[]型）は区画ごとの期待人数。返り値はありません（void）。
    /// </summary>
    static void VerifyCounts(int[] totals)
    {
        for(int zone=0;zone<totals.Length;zone++)
            if(guide.mapCounts[zone].text!=totals[zone]+"人")
                throw new InvalidDataException($"地図の実人数が合いません。区画 {zone} 期待 {totals[zone]}人");
    }

    /// <summary>
    /// 検査を解除し、エディターまたはバッチ実行を終了します。
    /// 引数 code（int型）は終了コードです。返り値はありません（void）。
    /// </summary>
    static void Finish(int code)
    {
        EditorApplication.update-=Tick;
        SessionState.EraseBool(Session);
        if(Application.isBatchMode)EditorApplication.Exit(code); else EditorApplication.ExitPlaymode();
    }

    // ----------------------------------------

    /// <summary>
    /// 呼出直後の正面と、園路を移動してから同じ場所にある個人地図を保存シーンから撮影します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void Photograph()
    {
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath);
        var service = Object.FindObjectOfType<ToyosuParkGuide>();
        Transform board = service.boardRoot;
        var start=service.landings[2];
        var eye=start.position+Vector3.up*1.52f;
        var direction=Quaternion.Euler(0,-28,0)*(-start.forward);
        board.SetPositionAndRotation(eye+direction*1.15f-Vector3.up*.10f,Quaternion.LookRotation(direction));
        board.gameObject.SetActive(true);
        Vector2 marker=service.MapPixel(start.position);
        service.marker.anchoredPosition=new Vector2(marker.x,-marker.y);
        service.mapCounts[2].text="1人";
        Camera camera = new GameObject("個人地図の検証カメラ").AddComponent<Camera>();
        var texture = new RenderTexture(1600, 960, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        try
        {
            Directory.CreateDirectory("Build");
            texture.Create();
            camera.targetTexture = texture;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .04f;
            camera.farClipPlane = 14000;
            Canvas.ForceUpdateCanvases();
            ToyosuWorld.Capture(camera,texture,eye,board.position,41,"呼び出した個人用の水辺地図");
            Vector3 another=eye-board.right*.69f-board.forward*.45f+Vector3.up*.05f;
            ToyosuWorld.Capture(camera,texture,another,board.position+board.right*.13f,55,"園路に空間固定した個人地図");
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = null;
            Object.DestroyImmediate(camera.gameObject);
            texture.Release();
            Object.DestroyImmediate(texture);
        }
    }
}

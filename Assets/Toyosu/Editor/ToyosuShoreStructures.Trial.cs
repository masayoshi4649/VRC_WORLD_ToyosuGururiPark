using System;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

internal static partial class ToyosuShoreStructures
{
    static readonly float[] PassageWidth = {1.4f,3.0f,5.8f,8.6f,10.8f};
    static readonly float[] PassageHeight = {2.47f,3.20f,4.03f};

    /// <summary>
    /// 公開シーンの上下両側から坂と橋下の階段を歩行し、桟橋通路の空き高さと構造の連続性を検査します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    internal static void Verify()
    {
        var root=GameObject.Find(RootName);
        if(!root)throw new InvalidDataException("桟橋と橋下の立体園路がありません。");
        Physics.SyncTransforms();
        CheckTunnel();
        CheckMarketSightlines();
        CheckSeatSurfaces();
        CheckBankSightlines();
        var actor=new GameObject("上下の園路を往復する検査者"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var body=actor.AddComponent<CharacterController>();
            body.height=1.70f;body.radius=.26f;body.center=Up*.85f;body.stepOffset=.24f;
            body.skinWidth=.016f;body.minMoveDistance=0;body.slopeLimit=45f;
            foreach(var r in Ramps)
            {
                float sign=Mathf.Sign(r[2]-r[0]);
                float low=r[0]-sign*Landing*.52f,high=r[2]+sign*Landing*.48f;
                foreach(float offset in new[]{-.40f,.40f})
                {
                    var path=new[]{Point(low,r[7]-.65f,r[5]),Point(low,r[1]+offset,r[5]),
                        Point(r[0],r[1]+offset,r[5]),Point(r[2],r[3]+offset,r[6]),Point(high,r[3]+offset,r[6]),
                        Point(high,r[8]+.65f,r[6])};
                    WalkBoth(body,path,"沿岸"+r[0]+"mの坂");
                }
            }

            // ----------------------------------------
            {
                var stand=Stands[1];
                float center=(stand[0]+stand[1])*.5f;
                WalkBoth(body,new[]{Point(center,stand[2]-.98f,stand[3]),
                    Point(center,stand[2]+7.83f,stand[4])},"晴海大橋の段席間の階段");
            }
            foreach(var f in Flights)
                WalkBoth(body,new[]{Point(f[0],f[2]-.80f,f[4]),Point(f[0],f[3]+.70f,f[5])},
                    "沿岸"+f[0]+"mの横断階段");
            float screen=BridgeScreen[0];
            foreach(float inset in new[]{1.5f,2.6f,3.65f})
            {
                var origin=Point(screen-1.2f,BridgeScreen[2]+inset,BridgeScreen[4]+.40f+inset*.24f);
                if(!Physics.Raycast(origin,Along,out var wall,1.4f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                    || !wall.collider.name.EndsWith("の擁壁と基礎",StringComparison.Ordinal))
                    throw new InvalidDataException("豊洲大橋の植込みの衝立が貫通します。");
            }
            WalkBoth(body,new[]{Point(819.0f,7.65f,2.04f),Point(841.9f,7.65f,2.04f)},"衝立の前の下段遊歩道");
            WalkBoth(body,new[]{Point(246,5.9f,2.02f),Point(281,5.9f,2.02f)},"荷揚げ桟橋の貫通路");
            VerifyBenchAisles(body);
        }
        finally { UnityEngine.Object.DestroyImmediate(actor); }
        Debug.Log("護岸の長坂8本を両側の歩行線で往復し、横断階段8箇所、豊洲大橋の衝立と連続段席、晴海大橋の段席間通路、法面と継ぎ目の側方視線、桟橋の上下と貫通幅を実測しました。");
    }

    /// <summary>
    /// 通路正面を横切る障害、天井裏の抜け、上の車路と下の園路の誤結合を調べます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void CheckTunnel()
    {
        for(float s=254;s<273.4f;s+=1.45f)
        {
            for(float d=1.1f;d<11.3f;d+=1.25f)
            {
                var feet=Point(s,d,2.23f);
                const int layers=Physics.DefaultRaycastLayers;
                const QueryTriggerInteraction noTriggers=QueryTriggerInteraction.Ignore;
                if(!Physics.Raycast(feet,Vector3.down,out var ground,.43f,layers,noTriggers) || !ground.collider.name.StartsWith("北東護岸の地表・",StringComparison.Ordinal) ||
                   !Physics.Raycast(feet+Up*1.40f,Up,out var lid,1.65f,layers,noTriggers) ||
                   !lid.collider.name.EndsWith("の外装",StringComparison.Ordinal) ||
                   lid.point.y-ground.point.y<2.60f || lid.point.y-ground.point.y>3.05f)
                    throw new InvalidDataException($"市場桟橋通路に床または天井がありません。沿岸{s:F1}・奥行{d:F1}m。");
                if(!Physics.Raycast(feet+Up*4.60f,Vector3.down,out var road,2f,layers,noTriggers)
                   || road.point.y<5.12f || road.point.y>5.65f)
                    throw new InvalidDataException($"市場の車路が下の歩道と立体交差しません。沿岸{s:F1}・奥行{d:F1}m。");
            }
        }
        foreach(float d in PassageWidth)
            foreach(float h in PassageHeight)
                if(Physics.SphereCast(Point(251.9f,d,h),.21f,Along,out var hit,23.1f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    throw new InvalidDataException($"市場桟橋下の貫通空間を{hit.collider.name}が塞ぎます。奥行{d:F1}・標高{h:F2}m。");
    }

    // ----------------------------------------

    /// <summary>
    /// 各独立ベンチの離席先にアバターの空間があり、着席用判定と隣り合わず、下段の歩行線へ戻れることを確認します。
    /// 引数は実歩行用の検査者（CharacterController）。返り値はありません（void）。
    /// </summary>
    static void VerifyBenchAisles(CharacterController body)
    {
        body.enabled=false;
        var seats=UnityEngine.Object.FindObjectsOfType<VRC.SDK3.Components.VRCStation>()
            .Where(s=>s.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal) ||
                s.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal)).ToArray();
        if(seats.Length!=ToyosuPromenadeFixtures.BenchSites.Length*2+29*4)throw new InvalidDataException("独立ベンチの着席位置が不足しています。");
        foreach(var seat in seats)
        {
            var exit=seat.stationExitPlayerLocation.position;
            if(Physics.CheckCapsule(exit+Up*.28f,exit+Up*1.43f,.24f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                throw new InvalidDataException(seat.name+"の離席先をベンチまたは園路の設備が塞いでいます。");
            var trigger=seat.GetComponent<BoxCollider>();
            var hits=Physics.OverlapBox(trigger.transform.TransformPoint(trigger.center),trigger.size*.48f,
                trigger.transform.rotation,~0,QueryTriggerInteraction.Collide);
            if(hits.Any(c=>c!=trigger && c.GetComponent<VRC.SDK3.Components.VRCStation>()))
                throw new InvalidDataException(seat.name+"の操作範囲が隣の席と重なっています。");
            bool picnic=seat.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal);
            var path=exit+seat.transform.forward*(picnic ? -.81f : .81f);
            WalkBoth(body,new[]{path-seat.transform.right*1.14f,path,exit},seat.name+"と下段の歩行線");
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 露出していた地表の縫い目と豊洲公園の端を公表シーンの描画面で調べ、下段の徒歩視線で各法面に遮られることを確かめます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void CheckBankSightlines()
    {
        var faces=UnityEngine.Object.FindObjectsOfType<MeshCollider>().Where(c=>{
            var mesh=c.GetComponent<MeshFilter>();
            var renderer=c.GetComponent<MeshRenderer>();
            return mesh && mesh.sharedMesh==c.sharedMesh && renderer && renderer.enabled && renderer.sharedMaterial &&
                renderer.sharedMaterial.renderQueue<=2500;
        }).ToArray();
        var ends=faces.Where(c=>c.name.EndsWith("の地山小口",StringComparison.Ordinal)).ToArray();
        // 先端の芝地と既存木段の接ぎ、最初の測量園路との接ぎ、市場側の園路端、豊洲公園側の地形端。
        var seams=new[]{new[]{24.379f,3.588f,23.723f,.145f,.989f},new[]{81.048f,3.931f,67.406f,.770f,.638f},
            new[]{341.285f,2.995f,221.239f,.627f,-.779f},new[]{1454.252f,1.340f,1168.676f,.770f,.638f}};
        foreach(var v in seams)
        {
            var center=new Vector3(v[0],v[1],v[2]);var normal=new Vector3(v[3],0,v[4]).normalized;
            var tangent=Vector3.Cross(Up,normal);
            foreach(float shift in new[]{-.08f,.07f}) foreach(float height in new[]{-.035f,.04f})
            {
                var p=center+tangent*shift+Up*height;
                var eye=p+normal*1.36f+tangent*.25f+Up*.09f;
                var sight=new Ray(eye,(p-eye).normalized);
                if(!ends.Any(c=>c.bounds.IntersectRay(sight) && c.Raycast(sight,out var hit,1.55f) &&
                    (hit.point-p).sqrMagnitude<.018f && Vector3.Dot(hit.normal,normal)>.90f))
                    throw new InvalidDataException($"土手の接合部を横から見通せます。目線{eye:F3}・対象{p:F3}。");
            }
        }
        // ----------------------------------------
        var bank=faces.Where(c=>c.name.StartsWith("北東護岸の地表・",StringComparison.Ordinal) ||
            c.name.EndsWith("の擁壁と基礎",StringComparison.Ordinal) || c.name.EndsWith("の木段蹴込み",StringComparison.Ordinal) ||
            c.name.EndsWith("の舗装石",StringComparison.Ordinal) || c.name.EndsWith("の木座面",StringComparison.Ordinal)).ToArray();
        foreach(var section in new[]{new[]{220f,5.9f},new[]{344f,5.9f},new[]{528f,5.9f},new[]{563f,5.9f},
            new[]{605f,5.9f},new[]{682f,5.9f},new[]{804f,4.8f},new[]{836.7f,6.4f},
            new[]{1014f,5.9f},new[]{1192f,5.9f},new[]{1353f,23.9f},new[]{1470f,23.8f},new[]{1647f,46.0f}})
        {
            foreach(float angle in new[]{-.22f,.08f,.31f}) foreach(float slope in new[]{-.065f,.045f})
            {
                var ray=new Ray(Point(section[0],section[1],3.61f),(Inland+Along*angle+Up*slope).normalized);
                if(!bank.Any(c=>c.bounds.IntersectRay(ray) && c.Raycast(ray,out var hit,18f) && hit.distance>.2f))
                    throw new InvalidDataException($"下段の園路から土手を見通せます。沿岸{section[0]}m・視線{ray.direction:F3}。");
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 都市模型で当たり判定を持たない市場壁も含め、桟橋の両口間を実際の三角形が遮っていないか調べます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void CheckMarketSightlines()
    {
        var bounds=new Bounds(Point(263.5f,6,3.3f),Vector3.zero);
        foreach(float s in new[]{251.9f,275f}) foreach(float d in new[]{1.4f,10.8f})
            foreach(float h in new[]{2.47f,4.03f})bounds.Encapsulate(Point(s,d,h));
        foreach(var renderer in UnityEngine.Object.FindObjectsOfType<MeshRenderer>())
        {
            if(!renderer.name.StartsWith("市場と供給処理施設 ",StringComparison.Ordinal) ||
               !renderer.bounds.Intersects(bounds))continue;
            var mesh=renderer.GetComponent<MeshFilter>().sharedMesh;
            using(var data=MeshUtility.AcquireReadOnlyMeshData(mesh))
            using(var vertices=new NativeArray<Vector3>(mesh.vertexCount,Allocator.Temp))
            using(var indices=new NativeArray<int>((int)mesh.GetIndexCount(0),Allocator.Temp))
            {
                data[0].GetVertices(vertices);
                data[0].GetIndices(indices,0);
                var local=new Vector3[vertices.Length];
                for(int i=0;i<vertices.Length;i++)
                {
                    Vector3 p=renderer.transform.TransformPoint(vertices[i])-ToyosuWalkArea.NorthQuay[0];
                    local[i]=new Vector3(Vector3.Dot(p,Along),Vector3.Dot(p,Inland),p.y);
                }
                for(int i=0;i<indices.Length;i+=3)
                {
                    var a=local[indices[i]];var b=local[indices[i+1]];var c=local[indices[i+2]];
                    if(Mathf.Max(a.x,Mathf.Max(b.x,c.x))<251.9f || Mathf.Min(a.x,Mathf.Min(b.x,c.x))>275f)continue;
                    var e=b-a;var f=c-a;
                    float det=e.y*f.z-e.z*f.y;
                    if(Mathf.Abs(det)<.000001f)continue;
                    foreach(float d in PassageWidth) foreach(float h in PassageHeight)
                    {
                        float u=((d-a.y)*f.z-(h-a.z)*f.y)/det;
                        float v=(e.y*(h-a.z)-e.z*(d-a.y))/det;
                        float s=a.x+e.x*u+f.x*v;
                        if(u>=0 && v>=0 && u+v<=1 && s>251.9f && s<275)
                            throw new InvalidDataException($"桟橋下の視線を{renderer.name}が遮ります。沿岸{s:F1}・奥行{d:F1}・標高{h:F2}m。");
                    }
                }
            }
        }
    }

    /// <summary>
    /// 両方の橋の全木段にまたがる複数の測線で、芝土手の局所的な突き抜けも検出します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void CheckSeatSurfaces()
    {
        foreach(var k in Stands)
        {
            float middle=(k[0]+k[1])*.5f;
            for(float s=k[0]+.29f;s<k[1]-.21f;s+=1.07f)
            {
                if(k==Stands[1] && Mathf.Abs(s-middle)<Aisle+.20f)continue;
                for(int row=0;row<Rows;row++)
                    foreach(float inset in new[]{.09f,.53f,.95f})
                    {
                        float y=k[3]+(row+1)*SeatRise;
                        Vector3 p=Point(s,k[2]+row*SeatPitch+inset,y+.78f);
                        if(!Physics.Raycast(p,-Up,out var floor,.86f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) ||
                            !floor.collider.name.EndsWith("の木座面",StringComparison.Ordinal))
                            throw new InvalidDataException($"橋下の木の踏面が途切れます。沿岸{s:F2}・{row+1}段・段鼻から{inset:F2}m。");
                    }
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 同じ操作寸法で登り・下り両方を試します。引数は歩行者（CharacterController）、道順（Vector3[]）と経路名（string）です。
    /// 返り値はありません（void）。
    /// </summary>
    static void WalkBoth(CharacterController body,Vector3[] route,string label)
    {
        Walk(body,route,label);
        Array.Reverse(route);
        Walk(body,route,label);
    }

    /// <summary>
    /// 入口から出口まで接地を保ち、柵の端や地山で進めない場合は位置を報告します。
    /// 引数は歩行者（CharacterController）、基準点（Vector3[]）と経路名（string）です。返り値はありません（void）。
    /// </summary>
    static void Walk(CharacterController body,Vector3[] route,string label)
    {
        body.enabled=false;
        body.transform.position=route[0]+Up*.28f;
        body.enabled=true;
        Physics.SyncTransforms();
        body.Move(-Up*.9f);
        for(int i=1;i<route.Length;i++)
        {
            int limit=Mathf.CeilToInt(Vector3.Distance(route[i-1],route[i])/.12f)+30;
            for(int j=0;j<=limit;j++)
            {
                var feet=body.transform.position;
                var delta=Vector3.ProjectOnPlane(route[i]-feet,Up);
                if(delta.magnitude<.04f)
                {
                    if(Mathf.Abs(feet.y-route[i].y)>.38f)throw new InvalidDataException(
                        $"{label}の到着高さが異なります。足元{feet:F2}・設計{route[i]:F2}。");
                    break;
                }
                if(j==limit)throw new InvalidDataException($"{label}の通り抜けを確認できません。足元{feet:F3}・目的地{route[i]:F3}。");
                body.Move(Vector3.ClampMagnitude(delta,.16f));
                body.Move(-Up*.22f);
                var p=body.transform.position;
                if(!Physics.Raycast(p+Up*.26f,Vector3.down,out var floor,.48f,Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore) || floor.point.y<1.49f || floor.normal.y<.59f)
                    throw new InvalidDataException($"{label}の地面が途切れます。足元{p:F3}。");
            }
        }
        body.enabled=false;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>境界への接近、一般階段の昇降、斜面下の横方向の侵入を実際のシーンで検査します。</summary>
internal static class ToyosuBarrierTrial
{
    static readonly Vector3 Up=Vector3.up;
    static readonly Vector3 Origin=new Vector3(7.5f,0,-37.5f);
    static readonly Vector3 Along=new Vector3(.635f,0,-.773f);
    static readonly Vector3 Inland=new Vector3(.773f,0,.635f);

    /// <summary>
    /// 三方向から擁壁の同じ実面を視認・衝突できることと、園路から一般階段を昇降できることを調べます。
    /// 引数はシーンの歩行床（MeshCollider）。返り値はありません（void）。
    /// </summary>
    internal static void Verify(MeshCollider floor)
    {
        var borders=GameObject.Find(ToyosuLandBoundary.BarrierName);
        var earth=GameObject.Find(ToyosuLandBoundary.EarthName);
        var retaining=GameObject.Find("翼端の擁壁と蹴込みの当たり");
        if(!borders || !earth || !retaining)throw new InvalidDataException("外周または階段を支える地山が生成されていません。");
        if(earth.GetComponent<MeshFilter>().sharedMesh!=earth.GetComponent<MeshCollider>().sharedMesh)
            throw new InvalidDataException("階段下の地山の描画と衝突形状が一致していません。");
        var wall=retaining.GetComponent<MeshCollider>();
        var physical=borders.GetComponentsInChildren<BoxCollider>();
        var points=ToyosuWalkArea.Boundary;
        var band=borders.GetComponentInChildren<MeshRenderer>();
        var mesh=band.GetComponent<MeshFilter>().sharedMesh;
        int landEdges=Enumerable.Range(0,points.Length).Count(i=>
            ToyosuWalkArea.QuayDistance(points[i])>=.5f || ToyosuWalkArea.QuayDistance(points[(i+1)%points.Length])>=.5f);
        if(physical.Length!=landEdges || mesh.vertexCount!=4*landEdges)
            throw new InvalidDataException($"拡張外周の陸側と終端{landEdges}辺の描画または壁に過不足があります。");
        foreach(var vertex in mesh.vertices)
            if(ToyosuWalkArea.QuayDistance(band.transform.TransformPoint(vertex))<.499f)
                throw new InvalidDataException("園路端の規制帯が笠石の陸側を越えて海へ張り出しています。");
        foreach(var collider in physical)
            foreach(float x in new[]{-.5f,.5f})
                foreach(float z in new[]{-.5f,.5f})
                {
                    var corner=collider.transform.TransformPoint(collider.center+new Vector3(x*collider.size.x,0,z*collider.size.z));
                    if(ToyosuWalkArea.QuayDistance(corner)<.43f) throw new InvalidDataException("規制帯の衝突判定が海側に張り出しています。");
                }
        int probes=0,seaProbes=0;
        for(int i=0;i<points.Length;i++)
        {
            var edge=points[(i+1)%points.Length]-points[i];
            var inward=Vector3.Cross(Up,edge.normalized);
            bool shore=ToyosuWalkArea.QuayDistance(points[i])<.5f && ToyosuWalkArea.QuayDistance(points[(i+1)%points.Length])<.5f;
            int n=Mathf.Max(1,Mathf.CeilToInt(edge.magnitude/.8f));
            for(int j=0;j<n;j++)
            {
                var p=points[i]+edge*(j+.5f)/n;
                if(!shore && ToyosuWalkArea.QuayDistance(p)<.85f) continue;
                var lo=p+inward*.65f+Up*3.15f;var hi=lo+Up*1.1f;
                var hits=Physics.CapsuleCastAll(lo,hi,.16f,-inward,1.1f,~0,QueryTriggerInteraction.Ignore);
                bool blocked=hits.Any(h=>Array.IndexOf(physical,h.collider)>=0);
                if(shore && blocked)
                    throw new InvalidDataException($"海側の辺 {i+1}、東{p.x:F3} 北{p.z:F3}に規制帯用の物理壁が残っています。");
                if(!shore && !blocked)
                    throw new InvalidDataException($"外周辺 {i+1}、東{p.x:F3} 北{p.z:F3}で身体が外へ通り抜けます。");
                if(shore) seaProbes++; else probes++;
            }
        }

        // ----------------------------------------
        var visual=UnityEngine.Object.FindObjectsOfType<MeshFilter>().Single(m=>m.name=="翼端の一般階段・スロープ・縁石");
        var reference=new GameObject("実描画面で確かめる南翼の擁壁"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var surface=reference.AddComponent<MeshCollider>();surface.sharedMesh=visual.sharedMesh;
            Physics.SyncTransforms();
            foreach(float s in new[]{14.3f,16.1f,17.9f,19.8f})
                foreach(float angle in new[]{-.41f,0f,.41f})
                {
                    var from=Origin+Along*s+Inland*6.88f+Up*5.17f;
                    var ray=new Ray(from,(Inland+Along*angle).normalized);
                    if(!surface.Raycast(ray,out var visible,1.4f) || !wall.Raycast(ray,out var actual,1.4f) ||
                        Mathf.Abs(visible.distance-actual.distance)>.008f)
                        throw new InvalidDataException($"南翼の擁壁で透過または無衝突。東{from.x:F3} 北{from.z:F3} 角度係数{angle:F2}。");
                }
        }
        finally {UnityEngine.Object.DestroyImmediate(reference);}

        Walk(floor,Origin+Along*5.84f-Inland*.78f,Inland,9.05f,true);
        Walk(floor,Origin+Along*5.84f+Inland*8.4f,-Inland,9.0f,true);
        Walk(floor,Origin+Along*15.25f+Inland*4.3f,Inland,5.6f,false);
        ToyosuPathTrial.Verify(floor);
        VerifyGarden();
        VerifyLight(band);
        ToyosuQuayFenceTrial.Verify();
        Debug.Log($"陸側・終端{landEdges}辺の壁を身体の幅で{probes}地点、海沿いの規制帯がないことを{seaProbes}地点で検査しました。");
    }

    /// <summary>
    /// 二室の床直上から天井までの直方体に、旧天幕・支柱・家具・枝・施設表層の実三角形が交差しないことを調べます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void VerifyGarden()
    {
        var parts=UnityEngine.Object.FindObjectsOfType<MeshFilter>().Where(f=>{
            var path=UnityEditor.AssetDatabase.GetAssetPath(f.sharedMesh);
            return path.EndsWith(".toyosugarden") || path.EndsWith(".toyosushore");
        }).ToArray();
        if(parts.Length<12)throw new InvalidDataException("室内の残存物を照合する園内測量模型が不足しています。");
        var volume=new Bounds(new Vector3(0f,1.81f,0f),new Vector3(11.90f,3.46f,7.90f));
        for(int i=0;i<2;i++)
        {
            var room=ToyosuTentRoom.Get(i);
            foreach(var part in parts)
            {
                var transform=room.Root.worldToLocalMatrix*part.transform.localToWorldMatrix;
                var mesh=part.sharedMesh;var v=mesh.vertices;var indices=mesh.triangles;
                for(int p=0;p<v.Length;p++)v[p]=transform.MultiplyPoint3x4(v[p]);
                for(int j=0;j<indices.Length;j+=3)
                {
                    var a=v[indices[j]];var b=v[indices[j+1]];var c=v[indices[j+2]];
                    var bound=new Bounds(a,Vector3.zero);bound.Encapsulate(b);bound.Encapsulate(c);
                    if(!bound.Intersects(volume) || Vector3.Cross(b-a,c-a).sqrMagnitude<1e-11f)continue;
                    var pieces=new List<Vector3>{a,b,c};
                    for(int axis=0;axis<3 && pieces.Count>0;axis++)
                    {
                        pieces=Clip(pieces,axis,volume.min[axis],1);
                        pieces=Clip(pieces,axis,volume.max[axis],-1);
                    }
                    if(pieces.Count>=3)
                        throw new InvalidDataException($"談話室{i+1}内に旧模型の実面が残っています。{part.name} 面 {j/3}、室内位置{pieces[0]}。");
                }
            }
        }
    }

    /// <summary>
    /// 座標の一軸に沿った半平面で三角形またはその残りを切ります。
    /// 引数は面の頂点（List&lt;Vector3&gt;）、軸（int）、座標（float）、内側の符号（int）。返り値は内側の頂点（List&lt;Vector3&gt;）です。
    /// </summary>
    static List<Vector3> Clip(List<Vector3> input,int axis,float limit,int sign)
    {
        var result=new List<Vector3>();
        if(input.Count==0)return result;
        var prev=input[input.Count-1];float before=(prev[axis]-limit)*sign;
        foreach(var p in input)
        {
            float after=(p[axis]-limit)*sign;
            if((before>=0)!=(after>=0))result.Add(Vector3.LerpUnclamped(prev,p,before/(before-after)));
            if(after>=0)result.Add(p);
            prev=p;before=after;
        }
        return result;
    }

    /// <summary>
    /// 人の寸法のコントローラーを実際に移動し、足が床下に回り込まず階段を通過し、擁壁で止まることを検査します。
    /// 引数は床（MeshCollider）、出発点と進行方向（Vector3）、歩く距離（float）、通過を期待するか（bool）。返り値はありません。
    /// </summary>
    static void Walk(MeshCollider floor,Vector3 start,Vector3 direction,float distance,bool pass)
    {
        var actor=new GameObject("園路の歩行試験"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            if(!floor.Raycast(new Ray(start+Up*12,Vector3.down),out var initial,15))throw new InvalidDataException("試験用歩行者の出発点に地面がありません。");
            actor.transform.position=initial.point+Up*.035f;
            var body=actor.AddComponent<CharacterController>();body.height=1.62f;body.radius=.19f;body.center=Up*.81f;
            body.skinWidth=.018f;body.minMoveDistance=0f;body.stepOffset=.30f;body.slopeLimit=55f;
            Physics.SyncTransforms();
            const float advance=.045f;
            for(int i=0;i<Mathf.CeilToInt(distance/advance);i++)
            {
                body.Move(direction.normalized*advance);
                body.Move(Vector3.down*.11f);
                var pos=actor.transform.position;
                if(!floor.Raycast(new Ray(pos+Up*9f,Vector3.down),out var under,15) || under.point.y-pos.y>.20f)
                    throw new InvalidDataException($"斜面の地下へ身体が入りました。東{pos.x:F3} 北{pos.z:F3} 足{pos.y:F3} 地表{under.point.y:F3}。");
            }
            var end=actor.transform.position;
            float travelled=Vector3.Dot(end-start,direction.normalized);
            if(pass && travelled<distance-.8f)
                throw new InvalidDataException($"一般階段の通路が塞がっています。進行 {travelled:F3}/{distance:F3} m、東{end.x:F3} 北{end.z:F3} 足{end.y:F3}。");
            if(!pass && (travelled>3.52f || travelled<2.76f))
                throw new InvalidDataException($"法面の擁壁で止まりません。進行 {travelled:F3} m、東{end.x:F3} 北{end.z:F3}。");
        }
        finally {UnityEngine.Object.DestroyImmediate(actor);}
    }

    // ----------------------------------------

    /// <summary>
    /// 同一の公開用外周メッシュとシェーダーを左右の視点で描き、接近時の赤色と離れた時の消灯を画像から数えます。
    /// 引数はシーンの規制帯（MeshRenderer）。返り値はありません（void）。
    /// </summary>
    static void VerifyLight(MeshRenderer band)
    {
        if(!band || band.sharedMaterial.shader.name!=ToyosuLandBoundary.ShaderName || !band.enabled)
            throw new InvalidDataException("外周に接近用の発光面がありません。");
        var go=new GameObject("規制帯の左右視点の試験"){hideFlags=HideFlags.HideAndDontSave};
        var layer=band.gameObject.layer;var prev=RenderTexture.active;
        const int size=160;
        var rt=new RenderTexture(size,size,24,RenderTextureFormat.ARGB32);
        var texture=new Texture2D(size,size,TextureFormat.RGB24,false);
        try
        {
            var camera=go.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.targetTexture=rt;
            camera.fieldOfView=68f;camera.aspect=1;camera.nearClipPlane=.04f;camera.farClipPlane=18f;
            camera.allowHDR=false;camera.allowMSAA=false;camera.useOcclusionCulling=false;
            band.gameObject.layer=31;
            var outline=ToyosuWalkArea.Boundary;
            var endIndex=Enumerable.Range(0,outline.Length)
                .Where(i=>(ToyosuWalkArea.QuayDistance(outline[i])<.5f)!=(ToyosuWalkArea.QuayDistance(outline[(i+1)%outline.Length])<.5f))
                .OrderBy(i=>outline[i].z+outline[(i+1)%outline.Length].z).First();
            var aEnd=outline[endIndex];
            var bEnd=outline[(endIndex+1)%outline.Length];
            var seaEnd=ToyosuWalkArea.QuayDistance(aEnd)<.5f ? aEnd : bEnd;
            var landEnd=seaEnd==aEnd ? bEnd : aEnd;
            var edge=Vector3.MoveTowards(seaEnd,landEnd,6f)+Up*3.56f;
            var facing=Vector3.Cross((bEnd-aEnd).normalized,Up);
            foreach(float eye in new[]{-.032f,.032f})
                foreach(float distance in new[]{.84f,4.5f})
                {
                    go.transform.SetPositionAndRotation(edge-facing*distance+Vector3.Cross(Up,facing)*eye,Quaternion.LookRotation(facing));
                    camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,size,size),0,0);texture.Apply();
                    var colors=texture.GetPixels32();
                    int red=colors.Count(c=>c.r>40 && c.r>c.g+20 && c.r>c.b+20);
                    int any=colors.Count(c=>c.r!=0 || c.g!=0 || c.b!=0);
                    if(distance<1f ? red<1000 : any!=0)
                        throw new InvalidDataException($"規制帯の描画検査に失敗。眼の横位置{eye:F3}m 距離{distance:F2}m 赤{red}点、点灯{any}点。");
                }
            // 上段・下段・護岸際から各方向の海へ視線を振り、規制帯だけの描画に1画素も現れないことを確認します。
            var points=ToyosuTerrace.Boundary;
            int seaViews=0;
            for(int i=0;i<points.Length;i++)
            {
                var a=points[i]; var b=points[(i+1)%points.Length]; var along=b-a;
                if(along.magnitude<5f || ToyosuTerrace.QuayDistance(a)>.5f || ToyosuTerrace.QuayDistance(b)>.5f)continue;
                var inland=Vector3.Cross(Up,along.normalized);
                var coast=Vector3.Lerp(a,b,.5f);
                foreach(var eye in new[]{new Vector2(.35f,3.4f),new Vector2(10.9f,3.7f),new Vector2(18.2f,6.9f)})
                    foreach(float turn in new[]{-25f,0f,25f})
                    {
                        go.transform.SetPositionAndRotation(coast+inland*eye.x+Up*eye.y,Quaternion.LookRotation(Quaternion.AngleAxis(turn,Up)*(-inland)));
                        camera.Render(); RenderTexture.active=rt; texture.ReadPixels(new Rect(0,0,size,size),0,0); texture.Apply();
                        if(texture.GetPixels32().Any(pixel=>pixel.r!=0 || pixel.g!=0 || pixel.b!=0))
                            throw new InvalidDataException($"海を向く辺{i+1}の高さ{eye.y:F1}m・方向{turn:F0}度で規制帯が描画されます。");
                        seaViews++;
                    }
            }
            Debug.Log($"海際・下段・上段から{seaViews}方向の海景を検査。発光した規制帯は0画素です。");
        }
        finally
        {
            band.gameObject.layer=layer;RenderTexture.active=prev;
            UnityEngine.Object.DestroyImmediate(go);UnityEngine.Object.DestroyImmediate(texture);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}

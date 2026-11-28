using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>中央を横断する四本の小階段、それに付く足元灯、八段の着席位置を測量図上で合わせます。</summary>
internal sealed partial class ToyosuTerrace
{
    struct StairAxis { public Vector3 Bottom,Across; }
    internal struct SeatPlace { public int Row,Side,Bay; public Vector3 Position,Forward; }
    static StairAxis[] axes;
    static List<SeatPlace> seatsByRow;
    static float StairWidth=>(float)Section["小階段の幅"];
    static Vector3 MiddleLine=>(Lip[2]-Lip[1]).normalized;
    static Vector3 MiddleInland=>Vector3.Cross(MiddleLine,Up);
    internal static IReadOnlyList<SeatPlace> SeatLayout=>seatsByRow??(seatsByRow=PlanSeats());

    /// <summary>
    /// 測量された階段下端と、既存上段柵の開口の実際の中心を一本の直線で結びます。
    /// 引数はありません。返り値は下端位置と奥行1m当たりの変位（StairAxis[]）です。
    /// </summary>
    static StairAxis[] StairAxes()
    {
        if(axes!=null)return axes;
        float depth=Level.Length*Pitch;
        var a=Offset(Lip,1,depth);var b=Offset(Lip,2,depth);
        int count=Mathf.CeilToInt(Vector3.Distance(a,b)/2.05f);
        axes=new StairAxis[Aisles.Length];
        for(int i=0;i<Aisles.Length;i++)
        {
            float z=Aisles[i];var bottom=Vector3.Lerp(Lip[1],Lip[2],Mathf.InverseLerp(Lip[1].z,Lip[2].z,z));
            var open=Enumerable.Range(0,count).Where(j=>Mathf.Abs(Mathf.Lerp(Lip[1].z,Lip[2].z,(j+.5f)/count)-z)<1.25f).ToArray();
            if(open.Length==0)throw new InvalidDataException("上段に通じる小階段の出入口が見つかりません。");
            var top=Vector3.Lerp(a,b,(open.First()+open.Last()+1f)/(2*count));
            axes[i]=new StairAxis {Bottom=bottom,Across=(top-bottom)/depth};
        }
        return axes;
    }

    /// <summary>
    /// 木段を横断する四本を一段ごとに組み、下とその数段上の蹴込みに埋込灯を取り付けます。
    /// 引数は大段の番号（int）。返り値はありません（void）。
    /// </summary>
    void CrossingSteps(int row)
    {
        foreach(var axis in StairAxes())
        {
            if(row==0) Flight(axis,-Pitch,Promenade,Level[0]);
            if(row+1<Level.Length) Flight(axis,row*Pitch,Level[row],Level[row+1]);
            if(row==1 || row==5)
            {
                var front=axis.Bottom+axis.Across*(row*Pitch)+Up*(Level[row]-.077f);
                // 下の木段との間に露出する高さは約15cm。金物の裏面を蹴込みに埋め、表面から2mmだけ出します。
                Surface("照明の筐体").Box(front+MiddleInland*.005f,MiddleLine*.465f,Up*.032f,MiddleInland*.007f);
                Surface("乳白の灯り").Box(front-MiddleInland*.0035f,MiddleLine*.424f,Up*.009f,MiddleInland*.001f);
                ToyosuWorld.Footlights.Add(front-MiddleInland*.25f);
            }
        }
    }

    /// <summary>
    /// 大段の高低差を三つの蹴上げに分けます。二つの小段は同一直線に沿い、踏面と蹴込みは実際に接します。
    /// 引数は小階段の軸（StairAxis）、開始奥行・低い段の標高・高い段の標高（float、m）。返り値はありません（void）。
    /// </summary>
    void Flight(StairAxis axis,float start,float low,float high)
    {
        var half=MiddleLine*(StairWidth*.5f);float rise=(high-low)/3;
        for(int k=1;k<=2;k++)
        {
            float distance=start+k*Pitch/3;
            var front=axis.Bottom+axis.Across*distance+Up*(low+k*rise);
            var rear=front+axis.Across*(Pitch/3);
            var left=front-half;var right=front+half;var backLeft=rear-half;var backRight=rear+half;
            Surface("段床の長尺板").Quad(left,right,backRight,backLeft,Up,StairWidth,Pitch/3);
            Surface("縦張りの蹴込み").Quad(left-Up*rise,right-Up*rise,right,left,-MiddleInland,StairWidth,rise);
            Surface("縦張りの蹴込み").Quad(left,backLeft,backLeft-Up*(k*rise),left-Up*(k*rise),-MiddleLine);
            Surface("縦張りの蹴込み").Quad(right,backRight,backRight-Up*(k*rise),right-Up*(k*rise),MiddleLine);
            Surface("段鼻の縁金").Quad(left-MiddleInland*.0018f-Up*.012f,right-MiddleInland*.0018f-Up*.012f,
                right-MiddleInland*.0018f,left-MiddleInland*.0018f,-MiddleInland);
            Floor(left,right,backRight,backLeft);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 各段・各辺を小階段と角で区切り、座面と離席先の両方が歩行域内にある席を計算します。
    /// 引数はありません。返り値は全席の位置・向き・段と区間（List&lt;SeatPlace&gt;）です。
    /// </summary>
    static List<SeatPlace> PlanSeats()
    {
        var result=new List<SeatPlace>();
        for(int row=0;row<Level.Length;row++) for(int side=0;side<3;side++)
        {
            float setback=row*Pitch+.16f;
            var tangent=(Lip[side+1]-Lip[side]).normalized;
            var inward=Vector3.Cross(tangent,Up);
            var origin=Lip[side]+inward*setback+Up*Level[row];
            float start=Vector3.Dot(Offset(Lip,side,row*Pitch)-origin,tangent)+.77f;
            float end=Vector3.Dot(Offset(Lip,side+1,row*Pitch)-origin,tangent)-.77f;
            if(side==1)
            {
                int bay=0;
                foreach(var axis in StairAxes())
                {
                    // 判定の前端から後端まで、斜交する階段の幅を食わない最も外側の縁を採ります。
                    float at=Vector3.Dot(axis.Bottom+axis.Across*setback-origin,tangent);
                    float half=StairWidth*.5f+.29f*Mathf.Abs(Vector3.Dot(axis.Across,tangent));
                    SeatBay(result,row,side,bay++,origin,tangent,inward,start,at-half);
                    start=at+half;
                }
                SeatBay(result,row,side,bay,origin,tangent,inward,start,end);
            }
            else
            {
                int blocks=Mathf.Max(1,Mathf.RoundToInt((end-start)/7.3f));
                for(int j=0;j<blocks;j++)
                    SeatBay(result,row,side,j,origin,tangent,inward,Mathf.Lerp(start,end,(float)j/blocks),Mathf.Lerp(start,end,(j+1f)/blocks));
            }
        }
        return result;
    }

    /// <summary>
    /// 区間の縁から操作判定を離し、残った連続範囲へ等間隔で五席を上限に置きます。
    /// 引数は全席の一覧（List&lt;SeatPlace&gt;）、段・辺・区画（int）、起点・接線・陸向き（Vector3）、両端（float）です。返り値はありません。
    /// </summary>
    static void SeatBay(List<SeatPlace> result,int row,int side,int bay,Vector3 origin,Vector3 tangent,Vector3 inward,float left,float right)
    {
        const float edge=.46f,spacing=.92f;
        float first=left+edge,last=right-edge;
        if(last<first)return;
        int samples=Mathf.Max(1,Mathf.CeilToInt((last-first)/.08f));
        int beginning=-1;
        for(int k=0;k<=samples+1;k++)
        {
            float s=Mathf.Lerp(first,last,(float)k/samples);
            var p=origin+tangent*s;
            bool usable=k<=samples && Clearance(p)>=.66f && Clearance(p-inward*.67f)>=.43f;
            if(usable && beginning<0)beginning=k;
            if(usable || beginning<0)continue;
            float a=Mathf.Lerp(first,last,(float)beginning/samples),b=Mathf.Lerp(first,last,(k-1f)/samples);
            float width=b-a+2*edge;
            int capacity=1+Mathf.FloorToInt((b-a)/spacing);
            bool enclosed=side==1 && bay>0 && bay<Aisles.Length;
            int count=Mathf.Clamp(enclosed ? 5 : Mathf.RoundToInt(width/1.38f),1,Mathf.Min(5,capacity));
            if(enclosed && count!=5)throw new InvalidDataException($"中央小階段間の{row+1}段目・第{bay}区間に五人分の余裕がありません。");
            for(int j=0;j<count;j++)
            {
                float center=a-edge+width*(j+.5f)/count;
                result.Add(new SeatPlace{Row=row,Side=side,Bay=bay,Position=origin+tangent*center,Forward=-inward});
            }
            beginning=-1;
        }
    }

    /// <summary>
    /// 焼き込まれた各席の座標・向きと各小階段間の定員を設計・測量値に照合します。
    /// 引数は本番シーンから取得した全席の姿勢（IEnumerable&lt;Transform&gt;）。返り値はありません（void）。
    /// </summary>
    internal static void VerifySeatLayout(IEnumerable<Transform> stations)
    {
        var all=stations.ToArray();
        var bridgeSeats=all.Where(s=>s.name.StartsWith(ToyosuShoreStructures.SeatPrefix,StringComparison.Ordinal)).ToArray();
        ToyosuShoreStructures.VerifySeats(bridgeSeats);
        var benchSeats=all.Where(s=>s.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal)).ToArray();
        ToyosuPromenadeFixtures.VerifyBenches(benchSeats);
        var picnicSeats=all.Where(s=>s.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal)).ToArray();
        ToyosuPromenadeFixtures.VerifyPicnicTables(picnicSeats);
        var cafeSeats=all.Where(s=>s.name.StartsWith(ToyosuCafeSeats.Prefix,StringComparison.Ordinal)).ToArray();
        ToyosuCafeSeats.Verify(cafeSeats);
        VerifyTerraceLayout(all.Except(bridgeSeats).Except(benchSeats).Except(picnicSeats).Except(cafeSeats).ToArray());
    }

    /// <summary>
    /// 先端の観覧席の位置・向きと小階段間の定員を、上映確認からも個別に検査します。
    /// 引数は先端段床の着席位置（Transform[]）。返り値はありません（void）。
    /// </summary>
    internal static void VerifyTerraceLayout(Transform[] seats)
    {
        var plan=SeatLayout;
        if(seats.Length!=plan.Count)throw new InvalidDataException($"実際の席数{seats.Length}、段・区画に割り付けた席数{plan.Count}。");
        foreach(var p in plan)
        {
            if(seats.Count(s=>Vector3.Distance(s.position,p.Position)<.008f && Vector3.Angle(s.forward,p.Forward)<.1f)!=1)
                throw new InvalidDataException($"段床{p.Row+1}段目・区間{p.Bay+1}に設計と同じ向きの座席が１つ必要です。位置{p.Position:F3}。");
        }
        for(int row=0;row<Level.Length;row++)for(int bay=1;bay<Aisles.Length;bay++)
            if(plan.Count(p=>p.Row==row && p.Side==1 && p.Bay==bay)!=5)
                throw new InvalidDataException($"中央の小階段間の第{row+1}段、第{bay}区間が五席ではありません。");
    }

    // ----------------------------------------

    /// <summary>
    /// 使用者の写真と同じく、二つの足元灯のある一本の小階段を下から正面に捉えます。
    /// 引数はカメラ位置・注視点の出力（out Vector3）。返り値はありません（void）。
    /// </summary>
    internal static void StairPhoto(out Vector3 eye,out Vector3 target)
    {
        var axis=StairAxes()[1];
        eye=axis.Bottom-axis.Across*2.80f+Up*3.25f;
        target=axis.Bottom+axis.Across*2.84f+Up*3.76f;
    }

    /// <summary>
    /// 四本の全踏面と上下の通行、蹴込みに接する薄い照明枠と黄白色の発光面を実際のメッシュで検査します。
    /// 引数は場内の歩行面（MeshCollider）。返り値はありません（void）。
    /// </summary>
    internal static void VerifyStairLights(MeshCollider floor)
    {
        var root=new GameObject("足元灯の据付を確かめる仮の当たり"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var filters=UnityEngine.Object.FindObjectsOfType<MeshFilter>();
            var surfaces=new MeshCollider[3];
            var names=new[]{"縦張りの蹴込み","照明の筐体","乳白の灯り"};
            for(int i=0;i<names.Length;i++)
            {
                var part=filters.Single(f=>f.name==names[i]);
                var go=new GameObject(names[i]);go.transform.SetParent(root.transform,false);
                go.transform.SetPositionAndRotation(part.transform.position,part.transform.rotation);go.transform.localScale=part.transform.lossyScale;
                surfaces[i]=go.AddComponent<MeshCollider>();surfaces[i].sharedMesh=part.sharedMesh;
            }
            if(surfaces[2].sharedMesh.vertexCount!=Aisles.Length*2*24)
                throw new InvalidDataException("小階段の上下２か所の外に足元灯が残っているか、発光面に不足があります。");
            Physics.SyncTransforms();
            foreach(var axis in StairAxes())
            {
                for(int row=-1;row<Level.Length-1;row++)
                {
                    float low=row<0 ? Promenade : Level[row];
                    for(int k=1;k<=2;k++) foreach(float x in new[]{-.44f,0,.44f})
                    {
                        var p=axis.Bottom+axis.Across*((row+(k+.5f)/3f)*Pitch)+MiddleLine*x;
                        var y=Mathf.Lerp(low,Level[row+1],k/3f);
                        if(!floor.Raycast(new Ray(p+Up*9,Vector3.down),out var hit,12) || Mathf.Abs(hit.point.y-y)>.007f)
                            throw new InvalidDataException($"小階段の踏面が揃っていません。東{p.x:F3} 北{p.z:F3} 予定標高{y:F3}。");
                    }
                }
                var entry=axis.Bottom+axis.Across*(Level.Length*Pitch-.56f)+Up*(Level.Last()+.23f);
                var blocked=Physics.CapsuleCastAll(entry,entry+Up*1.21f,.23f,axis.Across.normalized,1.45f,~0,QueryTriggerInteraction.Ignore);
                if(blocked.Any(h=>h.collider.name=="上段手すりの接触"))
                    throw new InvalidDataException("小階段上部から広場への出口を手すりが塞いでいます。");
                foreach(int row in new[]{1,5})foreach(float x in new[]{-.40f,0,.40f})
                {
                    var center=axis.Bottom+axis.Across*(row*Pitch)+MiddleLine*x+Up*(Level[row]-.077f);
                    var ray=new Ray(center-MiddleInland*.065f,MiddleInland);
                    if(!surfaces[0].Raycast(ray,out var wood,.09f) || !surfaces[1].Raycast(ray,out var frame,.09f) ||
                        !surfaces[2].Raycast(ray,out var lens,.09f) || Mathf.Abs(wood.distance-.065f)>.0015f ||
                        wood.distance-frame.distance<.0006f || wood.distance-frame.distance>.0035f ||
                        frame.distance-lens.distance<.0005f || wood.distance-lens.distance>.006f)
                        throw new InvalidDataException($"足元灯の金物・発光部が木の蹴込みから離れています。東{center.x:F3} 北{center.z:F3}。");
                }
            }
            Debug.Log("小階段４本の踏面192点、上部の開口４か所と埋込足元灯８灯の断面24点を確認しました。");
        }
        finally {UnityEngine.Object.DestroyImmediate(root);}
    }
}

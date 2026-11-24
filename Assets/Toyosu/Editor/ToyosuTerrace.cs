using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.Udon;

/// <summary>東京都点群の測量断面に沿って、海側の段床・遊歩道・転落防止柵を組み立てます。</summary>
internal sealed class ToyosuTerrace
{
    static readonly Vector3 Up = Vector3.up;
    static readonly JObject Survey=JObject.Parse(File.ReadAllText("Survey/北西角.json"));
    static readonly JToken Section=Survey["列の断面"];
    static readonly Vector3[] Lip = { P(12.55f,18.34f),Point(Survey["最下段の北南折点"][0]),Point(Survey["最下段の北南折点"][1]),P(6.95f,-37.80f) };
    static readonly Vector3[] Quay = { P(93.7f,98.95f),Point(Survey["護岸角の北南折点"][0]),Point(Survey["護岸角の北南折点"][1]),P(62.0f,-119.99f) };
    internal static readonly Vector3[] Boundary=Survey["陸地に限定した歩行範囲"].Select(Point).ToArray();
    static readonly float[] Level=Section["海からの順の座面・上端の概略標高"].ToObject<float[]>();
    static readonly float[] Aisles=Section["中央辺の横断小階段の中心北距"].ToObject<float[]>();
    static readonly float Pitch=(float)Section["列の中心間隔"], Promenade=(float)Section["海側の遊歩道標高"];
    const string ChairPath="Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCChair/VRCChair3.prefab";
    readonly Dictionary<string,ToyosuMesh> surfaces = new Dictionary<string,ToyosuMesh>();
    readonly ToyosuMesh walkable = new ToyosuMesh();
    readonly HashSet<Vector3> guardPosts = new HashSet<Vector3>();
    readonly Transform root;
    Transform seats;
    int seatCount;

    /// <summary>
    /// 現地東・北の二座標を水平ベクトルにします。
    /// 引数は東距離・北距離（float、m）。返り値は水平位置（Vector3）。
    /// </summary>
    internal static Vector3 P(float x,float z) => new Vector3(x,0,z);

    /// <summary>
    /// 測量資料の東・北距離を読みます。
    /// 引数は座標配列（JToken）。返り値は水平位置（Vector3）。
    /// </summary>
    static Vector3 Point(JToken pair) => P((float)pair[0],(float)pair[1]);

    /// <summary>
    /// 地物の出力先を設定します。
    /// 引数はシーンの親（Transform）。返り値はありません。
    /// </summary>
    internal ToyosuTerrace(Transform parent) { root=parent; }

    /// <summary>
    /// 名前に対応する表面の書き込み先を取得します。
    /// 引数は材質名（string）。返り値は結合用メッシュ（ToyosuMesh）。
    /// </summary>
    ToyosuMesh Surface(string key)
    {
        if (!surfaces.TryGetValue(key,out var mesh)) surfaces.Add(key,mesh=new ToyosuMesh());
        return mesh;
    }

    /// <summary>
    /// 折れ点が連続するよう、線の陸側に指定幅をとります。
    /// 引数は折線（Vector3[]）、点番号（int）、内側距離（float、m）。返り値は平面位置（Vector3）。
    /// </summary>
    static Vector3 Offset(Vector3[] line,int i,float width)
    {
        var a=(line[Mathf.Min(i+1,line.Length-1)]-line[i]).normalized;
        var b=(line[i]-line[Mathf.Max(i-1,0)]).normalized;
        if (i==0) b=a;
        if (i==line.Length-1) a=b;
        var n=Vector3.Cross((a+b).normalized,Up);
        return line[i]+n*(width/Vector3.Dot(n,Vector3.Cross(a,Up)));
    }

    /// <summary>
    /// 赤枠と護岸で囲まれた内側への符号付き距離を求めます。
    /// 引数は位置（Vector3）。返り値は境界までの余裕（float、m）。
    /// </summary>
    internal static float Clearance(Vector3 p)
    {
        float distance=float.PositiveInfinity;
        for (int i=0; i<Boundary.Length; i++)
        {
            var a=Boundary[i];
            var n=Vector3.Cross(Up,(Boundary[(i+1)%Boundary.Length]-a).normalized);
            distance=Mathf.Min(distance,Vector3.Dot(n,p-a));
        }
        return distance;
    }

    /// <summary>
    /// 凸多角形を半平面で切り取ります。
    /// 引数は頂点列（List&lt;Vector3&gt;）、境界の基準・内向き（Vector3）。
    /// 返り値は切断後の頂点列（List&lt;Vector3&gt;）。
    /// </summary>
    static List<Vector3> Clip(List<Vector3> points,Vector3 origin,Vector3 inside)
    {
        var result=new List<Vector3>();
        if (points.Count==0) return result;
        var prev=points[points.Count-1];
        float last=Vector3.Dot(prev-origin,inside);
        foreach (var current in points)
        {
            float next=Vector3.Dot(current-origin,inside);
            if ((last<0)!=(next<0)) result.Add(Vector3.Lerp(prev,current,last/(last-next)));
            if (next>=0) result.Add(current);
            prev=current; last=next;
        }
        return result;
    }

    /// <summary>
    /// 移動範囲で床面を切り取り、衝突形状に加えます。
    /// 引数は凸な平面の頂点（Vector3[]）。返り値はありません。
    /// </summary>
    void Floor(params Vector3[] corners)
    {
        var poly=new List<Vector3>(corners);
        for (int i=0; i<Boundary.Length; i++)
        {
            var a=Boundary[i];
            poly=Clip(poly,a,Vector3.Cross(Up,Boundary[(i+1)%Boundary.Length]-a));
        }
        for (int i=1; i+1<poly.Count; i++)
            walkable.Quad(poly[0],poly[i],poly[i+1],poly[i+1],Up);
    }

    // ----------------------------------------

    /// <summary>
    /// 広場で触れられる上段の手すりに、描画した支柱と握りの太さで当たりを設けます。
    /// 引数は始点・終点（Vector3、ワールド座標）、半径（float、m）です。返り値はありません。
    /// </summary>
    void GuardContact(Vector3 start, Vector3 end, float radius)
    {
        var direction=end-start;
        if(direction.sqrMagnitude<.000001f) return;
        var center=(start+end)*.5f;
        if(Clearance(center)<-radius) return;
        var node=new GameObject("上段手すりの接触").transform;
        node.SetParent(root,false);
        node.SetPositionAndRotation(center,Quaternion.FromToRotation(Vector3.up,direction.normalized));
        var collider=node.gameObject.AddComponent<CapsuleCollider>();
        collider.direction=1;
        collider.radius=radius;
        collider.height=direction.magnitude+radius*2;
    }

    // ----------------------------------------

    /// <summary>
    /// 折れ線に沿って各段の板・木口・滑り止め・間接照明を張ります。
    /// 引数は辺番号・段番号（int）。返り値はありません。
    /// </summary>
    void Tier(int side,int row)
    {
        float dist=row*Pitch, height=Level[row];
        var a=Offset(Lip,side,dist)+Up*height;
        var b=Offset(Lip,side+1,dist)+Up*height;
        var c=Offset(Lip,side+1,dist+Pitch)+Up*height;
        var d=Offset(Lip,side,dist+Pitch)+Up*height;
        var line=(b-a).normalized;
        var inland=Vector3.Cross(line,Up);
        var rise=Up*(height-(row==0?Promenade:Level[row-1]));
        Surface("段床の長尺板").Quad(a,b,c,d,Up,0,Pitch,side*3.41f+row*.43f);
        Surface(row==0?"護岸の石":"縦張りの蹴込み").Quad(a-rise,b-rise,b,a,-inland);
        Surface("段鼻の縁金").Quad(a-Up*.023f-inland*.003f,b-Up*.023f-inland*.003f,b+Up*.001f,a+Up*.001f,-inland);
        Floor(a,b,c,d);
        if (side==0) Surface("縦張りの蹴込み").Quad(a,d,d-Up*(height-Promenade),a-Up*(height-Promenade),-line);
        if (side==2) Surface("縦張りの蹴込み").Quad(b,c,c-Up*(height-Promenade),b-Up*(height-Promenade),line);
        if (row%2==1)
        {
            int lights=side==1?4:2;
            for (int j=0;j<lights;j++)
            {
                var p=Vector3.Lerp(a,b,(j+.5f)/lights)-Up*.18f-inland*.013f;
                ToyosuWorld.Footlights.Add(p-inland*.55f);
                Surface("照明の筐体").Box(p,line*.49f,Up*.106f,inland*.016f);
                Surface("乳白の灯り").Box(p+Up*.055f-inland*.018f,line*.41f,Up*.014f,inland*.003f);
            }
        }
        if (side==1 && row+1<Level.Length)
        {
            foreach (float z in Aisles)
            {
                // 上段へ向かう細い階段は各座面を三つの蹴上げに分けます。
                float t=(z-Lip[side].z)/(Lip[side+1].z-Lip[side].z);
                var origin=Vector3.Lerp(a,b,t);
                float stepRise=(Level[row+1]-height)/3;
                for (int k=1;k<=2;k++)
                {
                    float depth=Pitch/3;
                    var top=origin+inland*((k+.5f)*depth)+Up*(k*stepRise);
                    Surface("段床の長尺板").Box(top-Up*(k*stepRise*.5f),line*.58f,Up*(k*stepRise*.5f),inland*(depth*.5f));
                    Surface("段鼻の縁金").Box(top-inland*(depth*.5f)-Up*.012f,line*.58f,Up*.013f,inland*.01f);
                    Floor(top-line*.58f-inland*(depth*.5f),top+line*.58f-inland*(depth*.5f),
                        top+line*.58f+inland*(depth*.5f),top-line*.58f+inland*(depth*.5f));
                }
            }
        }
    }

    /// <summary>
    /// SDK の椅子から家具の表示だけを除き、段床に着席判定を合わせます。
    /// 引数は座面前端寄りの位置・海向きの正面（Vector3）、離席時の高さ差（float、m）。
    /// 返り値はありません。
    /// </summary>
    void Seat(Vector3 point,Vector3 forward,float drop)
    {
        var go=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ChairPath),seats);
        PrefabUtility.UnpackPrefabInstance(go,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
        var model=go.GetComponentInChildren<MeshRenderer>();
        if (model!=null) UnityEngine.Object.DestroyImmediate(model.gameObject);
        go.name="海を望む座席 "+(++seatCount).ToString("00");
        go.transform.SetPositionAndRotation(point-Up*.43f,Quaternion.LookRotation(forward));
        var station=go.GetComponent<VRCStation>();
        // 公式椅子の足元原点から水平座面までの距離を、段床の天端から引きます。
        station.stationEnterPlayerLocation.position=point-Up*.6393f;
        station.stationExitPlayerLocation.localPosition=new Vector3(0,.47f-drop,.63f);
        var trigger=go.GetComponent<BoxCollider>();
        trigger.center=new Vector3(0,.55f,0);
        trigger.size=new Vector3(.77f,.38f,.49f);
        go.GetComponent<UdonBehaviour>().interactText="腰掛ける";
    }

    /// <summary>
    /// 4列に16席ずつを振り分け、小階段・角・境界を空けます。
    /// 引数はありません。返り値はありません。
    /// </summary>
    void Stations()
    {
        foreach (int row in new[] {1,3,5,7})
        {
            var choices=new List<Vector3>();
            var headings=new List<Vector3>();
            for (int side=0;side<3;side++)
            {
                var a=Offset(Lip,side,row*Pitch)+Up*Level[row];
                var b=Offset(Lip,side+1,row*Pitch)+Up*Level[row];
                var tangent=(b-a).normalized;
                var outward=Vector3.Cross(Up,tangent);
                for (float along=1.3f; along<Vector3.Distance(a,b)-1; along+=1.2f)
                {
                    var p=a+tangent*along-outward*.23f;
                    if (Clearance(p)<1.15f || Clearance(p+outward*.65f)<.6f) continue;
                    float t=along/Vector3.Distance(a,b);
                    if (side==1 && Array.Exists(Aisles,z=>Mathf.Abs(Mathf.Lerp(Lip[1].z,Lip[2].z,t)-z)<1.18f)) continue;
                    choices.Add(p); headings.Add(outward);
                }
            }
            if (choices.Count<16) throw new InvalidOperationException("安全に着席できる区間が不足しています。");
            for (int j=0;j<16;j++)
            {
                int index=Mathf.FloorToInt((j+.5f)*choices.Count/16);
                Seat(choices[index],headings[index],Level[row]-Level[row-1]);
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 遊歩道のインターロッキング、横断帯、海側の笠石と柵を配置します。
    /// 引数は辺番号（int）。返り値はありません。
    /// </summary>
    void Waterfront(int side)
    {
        var a=Quay[side]+Up*Promenade;
        var b=Quay[side+1]+Up*Promenade;
        var line=(b-a).normalized;
        var land=Vector3.Cross(line,Up);
        var c=Offset(Quay,side+1,10.5f)+Up*Promenade;
        var d=Offset(Quay,side,10.5f)+Up*Promenade;
        Surface("遊歩道の舗装").Quad(a,b,c,d,Up);
        Floor(a,b,c,d);
        Surface("護岸の石").Quad(a-Up*3.4f,b-Up*3.4f,b,a,-land);
        var nearA=Offset(Quay,side,.5f)+Up*(Promenade+.012f);
        var nearB=Offset(Quay,side+1,.5f)+Up*(Promenade+.012f);
        Surface("護岸の石").Quad(a+Up*.012f,b+Up*.012f,nearB,nearA,Up);
        float length=Vector3.Distance(a,b);
        int spans=Mathf.CeilToInt(length/2);
        for (int j=0;j<spans;j++)
        {
            var start=Vector3.Lerp(a,b,(float)j/spans)+land*.18f;
            var end=Vector3.Lerp(a,b,(j+1f)/spans)+land*.18f;
            var steel=Surface("塗装鋼の柵");
            steel.Box(start+Up*.55f,line*.032f,Up*.55f,land*.031f);
            steel.Box(start+Up*.021f,line*.073f,Up*.021f,land*.065f);
            steel.Tube(start+Up*1.1f,end+Up*1.1f,.031f,12);
            foreach(float h in new[] {.115f,.96f})
                steel.Box((start+end)/2+Up*h,(end-start)*.5f,Up*.017f,land*.019f);
            for (int k=1;k<15;k++)
            {
                var pos=Vector3.Lerp(start,end,k/15f);
                steel.Box(pos+Up*.535f,line*.009f,Up*.423f,land*.011f);
            }
        }
        for (float s=3.5f;s<length-.6f;s+=7.8f)
        {
            float f=s/length;
            var front=Vector3.Lerp(a,b,f)+Up*.007f;
            var back=Vector3.Lerp(d,c,f)+Up*.007f;
            Surface("石の横断帯").Quad(front-line*.25f,front+line*.25f,back+line*.25f,back-line*.25f,Up);
        }
    }

    /// <summary>
    /// 実写の浮環と白い反射帯、垂れたロープを柵の陸側に取り付けます。
    /// 引数は柵上の水平位置、柵の接線（Vector3）。返り値はありません。
    /// </summary>
    void Ring(Vector3 p,Vector3 tangent)
    {
        var inland=Vector3.Cross(tangent,Up);
        p+=Up*2.67f+inland*.27f;
        for (int j=0;j<64;j++)
        {
            float a=j*Mathf.PI/32,b=(j+1)*Mathf.PI/32;
            var start=p+.225f*(tangent*Mathf.Cos(a)+Up*Mathf.Sin(a));
            var end=p+.225f*(tangent*Mathf.Cos(b)+Up*Mathf.Sin(b));
            Surface((j+1)%16<3?"浮環の反射帯":"救命浮環").Tube(start,end,.060f,12);
        }
        var rope=Surface("救命索");
        Vector3 previous=p-tangent*.14f;
        for(int j=1;j<=18;j++)
        {
            float f=j/18f;
            var next=p+tangent*(f*.3f-.14f)-Up*(Mathf.Sin(f*Mathf.PI)*.46f)+inland*.035f;
            rope.Tube(previous,next,.009f,6);
            previous=next;
        }
    }

    /// <summary>
    /// 上部広場と手すりを段床の最上端につなぎ、範囲外への移動を防ぎます。
    /// 引数はありません。返り値はありません。
    /// </summary>
    void Plaza()
    {
        for (int i=0;i<3;i++)
        {
            var a=Offset(Lip,i,Level.Length*Pitch);
            var b=Offset(Lip,i+1,Level.Length*Pitch);
            var tangent=(b-a).normalized;
            var steel=Surface("塗装鋼の柵");
            int spans=Mathf.CeilToInt(Vector3.Distance(a,b)/2.05f);
            for (int j=0;j<spans;j++)
            {
                var p=Vector3.Lerp(a,b,(float)j/spans)+Up*Level[7];
                var q=Vector3.Lerp(a,b,(j+1f)/spans)+Up*Level[7];
                // 上り口の部分は広場に抜けられるよう手すりが途切れます。
                if (i==1 && Array.Exists(Aisles,z=>Mathf.Abs(Mathf.Lerp(Lip[1].z,Lip[2].z,(j+.5f)/spans)-z)<1.25f)) continue;
                if (i == 2 && (j == 1 || j == 2)) ToyosuShowPanel.MarkSpan(root, p, q, j == 2);
                steel.Tube(p,p+Up*.94f,.03f);
                steel.Tube(q,q+Up*.94f,.03f);
                steel.Tube(p+Up*.94f,q+Up*.94f,.031f);
                if(guardPosts.Add(p)) GuardContact(p,p+Up*.94f,.03f);
                if(guardPosts.Add(q)) GuardContact(q,q+Up*.94f,.03f);
                GuardContact(p+Up*.94f,q+Up*.94f,.031f);
            }
        }
        // 測量色の舗装境界まで描き、斜めの柵際で三次元点群の粗い面が表に出るのを防ぎます。
        foreach(var triangle in Survey["園内環境の復元"]["上段舗装の取合い"]["三角形"])
        {
            var corners=triangle.Select(point=>Point(point)+Up*Level[7]).ToArray();
            Surface("上段の広場").Quad(corners[0],corners[1],corners[2],corners[2],Up);
            Floor(corners);
        }
        foreach(var surface in ToyosuGarden.WalkingSurfaces())
        {
            var positions=surface.sharedMesh.vertices;
            var indices=surface.sharedMesh.triangles;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=positions[indices[i]]; var b=positions[indices[i+1]]; var c=positions[indices[i+2]];
                // 植樹ますの縁石だけを選び、同じ描画材のテーブル・什器・低木を歩行床に含めません。
                if(surface.name=="植えます・枝・調度" && (a.y<5.505f || a.y>5.525f || Mathf.Abs(a.y-b.y)>.001f || Mathf.Abs(a.y-c.y)>.001f)) continue;
                if(Vector3.Cross(b-a,c-a).normalized.y<.55f) continue;
                Floor(a,b,c);
            }
        }
        var limits=new GameObject("移動範囲・海側と陸側の境界").transform;
        limits.SetParent(root,false);
        for(int i=0;i<Boundary.Length;i++)
        {
            var a=Boundary[i]; var b=Boundary[(i+1)%Boundary.Length];
            var go=new GameObject("境界 "+(i+1));
            go.transform.SetParent(limits,false);
            go.transform.SetPositionAndRotation((a+b)/2+Up*12f,Quaternion.LookRotation(b-a));
            go.AddComponent<BoxCollider>().size=new Vector3(.12f,30f,(b-a).magnitude+.14f);
        }
    }

    /// <summary>
    /// 階段上部の北側に、広場から海へ向かって読める埋込式の制作資料銘板を取り付けます。
    /// 引数はありません。返り値はありません（void）。ローカルの上・前・右は面法線・文字の上・文字の右です。
    /// </summary>
    void FloorCredits()
    {
        float width=Level.Length*Pitch;
        var corner=Offset(Lip,1,width);
        var northEnd=Offset(Lip,0,width);
        var right=(northEnd-corner).normalized;
        var towardWater=Vector3.Cross(right,Up);
        var center=Vector3.Lerp(corner,northEnd,.32f)-towardWater*1.25f+Up*(Level[Level.Length-1]+.003f);

        // ----------------------------------------
        // 天面は舗装から3mm、四周の面取りは舗装面まで下げます。段や移動用の当たり判定は作りません。
        var mesh=new ToyosuMesh();
        var top=new[] { P(-.90f,-.45f),P(.90f,-.45f),P(.90f,.45f),P(-.90f,.45f) };
        mesh.Quad(top[0],top[1],top[2],top[3],Up,1f,1f);
        for(int edge=0;edge<top.Length;edge++)
        {
            var a=top[edge]; var b=top[(edge+1)%top.Length];
            var lowerA=P(Mathf.Sign(a.x)*.904f,Mathf.Sign(a.z)*.454f)-Up*.003f;
            var lowerB=P(Mathf.Sign(b.x)*.904f,Mathf.Sign(b.z)*.454f)-Up*.003f;
            mesh.Quad(lowerA,lowerB,b,a,Up,.001f,.001f,.002f,.002f);
        }
        const string name="制作資料の銘板";
        var plate=mesh.Save(root,name,ToyosuWorld.SurfaceMaterial(name));
        plate.transform.localPosition=center;
        plate.transform.localRotation=Quaternion.LookRotation(towardWater,Up);
    }

    // ----------------------------------------

    /// <summary>
    /// 近景一式と64席を保存します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    internal void Build()
    {
        seats=new GameObject("階段状ベンチの着席位置").transform;
        seats.SetParent(root,false);
        for(int side=0; side<3; side++)
        {
            Waterfront(side);
            for(int row=0; row<Level.Length; row++) Tier(side,row);
        }
        Plaza();
        FloorCredits();
        Stations();
        Ring(Vector3.Lerp(Quay[1],Quay[2],.72f),(Quay[2]-Quay[1]).normalized);
        Ring(Vector3.Lerp(Quay[0],Quay[1],.86f),(Quay[1]-Quay[0]).normalized);
        foreach(var surface in surfaces)
            surface.Value.Save(root,surface.Key,ToyosuWorld.SurfaceMaterial(surface.Key));
        walkable.Save(root,"赤枠内の歩行面",null,true);
    }
}

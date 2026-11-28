using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.Udon;
using UdonSharpEditor;

/// <summary>東京都点群の測量断面に沿って、海側の段床・遊歩道・転落防止柵を組み立てます。</summary>
internal sealed partial class ToyosuTerrace
{
    static readonly Vector3 Up = Vector3.up;
    static readonly JObject Survey=JObject.Parse(File.ReadAllText("Survey/北西角.json"));
    static readonly JToken Section=Survey["列の断面"];
    static readonly Vector3[] Lip = { P(12.55f,18.34f),Point(Survey["最下段の北南折点"][0]),Point(Survey["最下段の北南折点"][1]),P(6.95f,-37.80f) };
    static readonly Vector3[] Quay = { P(93.7f,98.95f),Point(Survey["護岸角の北南折点"][0]),Point(Survey["護岸角の北南折点"][1]),P(225.773f,-317.930f) };
    static readonly JObject Shore=JObject.Parse(File.ReadAllText("Survey/南東護岸.json"));
    static readonly JObject Paths=JObject.Parse(File.ReadAllText("Survey/階段脇とテント前の園路.json"));
    internal static readonly float WalkingEnd=(float)Shore["南東方向の通行端"];
    internal static readonly Vector3[] Boundary=Shore["全体の平面外周"].Select(Point).ToArray();
    static readonly Vector3[][] FloorCells=Shore["切り取り用の凸区画"].Select(cell=>cell.Select(Point).ToArray()).ToArray();
    static readonly float[] Level=Section["海からの順の座面・上端の概略標高"].ToObject<float[]>();
    static readonly float[] Aisles=Section["中央辺の横断小階段の中心北距"].ToObject<float[]>();
    static readonly float Pitch=(float)Section["列の中心間隔"], Promenade=(float)Section["海側の遊歩道標高"];
    const string ChairPath="Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCChair/VRCChair3.prefab";
    readonly Dictionary<string,ToyosuMesh> surfaces = new Dictionary<string,ToyosuMesh>();
    readonly ToyosuMesh walkable = new ToyosuMesh();
    readonly ToyosuMesh additional = new ToyosuMesh();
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
        bool inside=false;
        p.y=0;
        for(int i=0;i<Boundary.Length;i++)
        {
            var a=Boundary[i];var b=Boundary[(i+1)%Boundary.Length];
            var d=b-a;float u=Mathf.Clamp01(Vector3.Dot(p-a,d)/d.sqrMagnitude);
            distance=Mathf.Min(distance,(p-a-u*d).sqrMagnitude);
            if((a.z>p.z)!=(b.z>p.z) && p.x<a.x+(b.x-a.x)*(p.z-a.z)/(b.z-a.z))inside=!inside;
        }
        return Mathf.Sqrt(distance)*(inside?1f:-1f);
    }

    /// <summary>
    /// 南北の折点を通る実測の護岸天端までの平面距離を求めます。
    /// 引数 point（Vector3）は調べる位置。返り値（float）は最寄りの海際までの距離（m）です。
    /// </summary>
    internal static float QuayDistance(Vector3 point)
    {
        point.y=0; float nearest=float.PositiveInfinity;
        for(int i=1;i<Quay.Length;i++)
        {
            var start=Quay[i-1]; var along=Quay[i]-start;
            float t=Mathf.Clamp01(Vector3.Dot(point-start,along)/along.sqrMagnitude);
            nearest=Mathf.Min(nearest,(point-start-t*along).sqrMagnitude);
        }
        return Mathf.Sqrt(nearest);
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
        BoundedSurface(walkable,Up,corners,FloorCells);
        BoundedSurface(additional,Up,corners,ToyosuWalkArea.AdditionalCells);
    }

    /// <summary>
    /// 支持面または鉛直な蹴込みを歩行外周の中へ切り、元の面向きのまま収録します。
    /// 引数は出力先（ToyosuMesh）、面の外側（Vector3）、頂点（Vector3[]）、切り取り区画（Vector3[][]）。返り値はありません。
    /// </summary>
    static void BoundedSurface(ToyosuMesh mesh,Vector3 outward,Vector3[] corners,Vector3[][] cells)
    {
        foreach(var cell in cells)
        {
            // 遠い区画で頂点配列を繰り返し確保せず、交差した辺でだけ面を分割します。
            List<Vector3> poly=null;
            bool outside=false;
            for(int i=0;i<cell.Length;i++)
            {
                var a=cell[i];
                var inward=Vector3.Cross(Up,cell[(i+1)%cell.Length]-a);
                IList<Vector3> points=(IList<Vector3>)poly ?? corners;
                int inside=0;
                for(int p=0;p<points.Count;p++)
                    if(Vector3.Dot(points[p]-a,inward)>=0f)inside++;
                if(inside==0){outside=true;break;}
                if(inside!=points.Count)poly=Clip(poly ?? new List<Vector3>(corners),a,inward);
            }
            if(outside)continue;
            IList<Vector3> face=(IList<Vector3>)poly ?? corners;
            for(int i=1;i+1<face.Count;i++)mesh.Quad(face[0],face[i],face[i+1],face[i+1],outward);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 歩ける範囲の手すりに、描画した支柱と握りの太さで当たりを設けます。
    /// 引数は始点・終点（Vector3、ワールド座標）、半径（float、m）、部材名（string）です。返り値はありません。
    /// </summary>
    void GuardContact(Vector3 start, Vector3 end, float radius,string label="上段手すりの接触")
    {
        var direction=end-start;
        if(direction.sqrMagnitude<.000001f) return;
        var center=(start+end)*.5f;
        var node=new GameObject(label).transform;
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
        if(side==1) CrossingSteps(row);
    }

    /// <summary>
    /// SDK の椅子から家具の表示だけを除き、段床に着席判定を合わせます。
    /// 引数は着席グループ（Transform）、席名（string）、座面前端寄りの位置・海向きの正面（Vector3）、離席時の高さ差（float、m）、独立家具か・背面退出か（bool）。
    /// 返り値はありません。
    /// </summary>
    internal static void Seat(Transform parent,string label,Vector3 point,Vector3 forward,float drop,bool bench=false,bool backExit=false)
    {
        var go=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ChairPath),parent);
        PrefabUtility.UnpackPrefabInstance(go,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
        var model=go.GetComponentInChildren<MeshRenderer>();
        if (model!=null) UnityEngine.Object.DestroyImmediate(model.gameObject);
        go.name=label;
        go.transform.SetPositionAndRotation(point,Quaternion.LookRotation(forward));
        var station=go.GetComponent<VRCStation>();
        // 板の前端から16 cmの位置に腰を置き、標準座位を基準に各アバターの腿の骨で微調整します。
        station.stationEnterPlayerLocation.localPosition=new Vector3(0,-.405f,0);
        station.stationExitPlayerLocation.localPosition=new Vector3(0,.042f-drop,backExit ? -.67f : .67f);
        var trigger=go.GetComponent<BoxCollider>();
        trigger.center=bench ? new Vector3(0,.17f,-.025f) : new Vector3(0,.075f,-.035f);
        trigger.size=bench ? new Vector3(backExit ? .72f : .83f,.40f,backExit ? .36f : .61f) : new Vector3(.83f,.19f,.45f);
        var action=go.GetComponent<UdonBehaviour>();
        action.interactText=bench ? "ベンチに座る" : "腰掛ける";
        if(bench)action.proximity=3.0f;
        var fit=go.AddUdonSharpComponent<ToyosuSeatFit>();
        fit.enter=station.stationEnterPlayerLocation;
        fit.restingPosition=fit.enter.localPosition;
        fit.surfaceHeight=0;
        UdonSharpEditorUtility.CopyProxyToUdon(fit);
    }

    /// <summary>
    /// 全段で小階段の間に五席ずつを設け、翼と両端は有効長に従って割り付けます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    void Stations()
    {
        foreach(var place in SeatLayout)
            Seat(seats,"海を望む座席 "+(++seatCount).ToString("000"),place.Position,place.Forward,
                Level[place.Row]-(place.Row==0 ? Promenade : Level[place.Row-1]));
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
        var railA=Offset(Quay,side,.18f)+Up*Promenade;
        var railB=Offset(Quay,side+1,.18f)+Up*Promenade;
        var steel=new ToyosuMesh();
        for (int j=0;j<spans;j++)
        {
            // 先端を回る遊歩道全体で、実物の柵と同じ三角形に衝突を付けます。
            var start=Vector3.Lerp(railA,railB,(float)j/spans);
            var end=Vector3.Lerp(railA,railB,(j+1f)/spans);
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
        steel.Save(root,"海側の実物柵・"+new[]{"北側","折れの中央","南側"}[side],ToyosuWorld.SurfaceMaterial("塗装鋼の柵"),true);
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
                // 階段の開口に挟まれた西側の二枠へ、再生操作とプレイリストを並べます。
                if (i==1 && (j==10 || j==11))
                {
                    string plate=j==11 ? ToyosuShowPanel.RailName : ToyosuShowPanel.InputRailName;
                    ToyosuShowPanel.MarkSpan(root,p,q,plate);
                }
                // 広場から海を向いたとき、区画番号が小さい方が右になります。
                if (i==2 && (j==0 || j==2 || j==4))
                {
                    string board=j==0 ? ToyosuShowPanel.ToolsName : j==2 ? ToyosuShowPanel.FireRailName : ToyosuShowPanel.SparklerRailName;
                    ToyosuShowPanel.MarkSpan(root,p,q,board);
                }
                steel.Tube(p,p+Up*.94f,.03f);
                steel.Tube(q,q+Up*.94f,.03f);
                steel.Tube(p+Up*.94f,q+Up*.94f,.031f);
                if(guardPosts.Add(p)) GuardContact(p,p+Up*.94f,.03f);
                if(guardPosts.Add(q)) GuardContact(q,q+Up*.94f,.03f);
                GuardContact(p+Up*.94f,q+Up*.94f,.031f);
            }
        }
        // 測量色の舗装境界まで描き、斜めの柵際で三次元点群の粗い面が表に出るのを防ぎます。
        foreach(var triangle in Paths["既存広場の舗装三角形"])
        {
            var corners=triangle.Select(point=>Point(point)+Up*Level[7]).ToArray();
            Surface("上段の広場").Quad(corners[0],corners[1],corners[2],corners[2],Up);
            Floor(corners);
        }
        var apron=Paths["テント前の頂点"].Select(p=>new Vector3((float)p[0],(float)p[1],(float)p[2])).ToArray();
        foreach(var indices in Paths["テント前の面"])
        {
            var a=apron[(int)indices[0]];var b=apron[(int)indices[1]];var c=apron[(int)indices[2]];
            Surface("上段の広場").Quad(a,b,c,c,Up);
            Floor(a,b,c);
        }
        // ----------------------------------------
        foreach(var part in Paths["手すりの部材"])
        {
            var a=new Vector3((float)part[0],(float)part[1],(float)part[2]);
            var b=new Vector3((float)part[3],(float)part[4],(float)part[5]);
            GuardContact(a,b,(float)part[6],"坂道と階段の手すり接触");
        }
        var retaining=new ToyosuMesh();
        foreach(var surface in ToyosuGarden.WalkingSurfaces())
        {
            var positions=surface.sharedMesh.vertices;
            var indices=surface.sharedMesh.triangles;
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=positions[indices[i]]; var b=positions[indices[i+1]]; var c=positions[indices[i+2]];
                // 植樹ますの縁石だけを選び、同じ描画材のテーブル・什器・低木を歩行床に含めません。
                if(!ToyosuGarden.Supports(surface.name,a,b,c))continue;
                var normal=Vector3.Cross(b-a,c-a).normalized;
                if(surface.name=="翼端の一般階段・スロープ・縁石" && Mathf.Abs(normal.y)<.35f)
                {
                    var face=new[]{a,b,c};
                    BoundedSurface(retaining,normal,face,FloorCells);
                    BoundedSurface(retaining,normal,face,ToyosuWalkArea.AdditionalCells);
                }
                if(normal.y<.55f) continue;
                Floor(a,b,c);
            }
        }
        retaining.Save(root,"翼端の擁壁と蹴込みの当たり",null,true);
        ToyosuLandBoundary.Build(root,ToyosuWalkArea.Boundary);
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
    /// 南東地盤を旧床との接合線で分け、富士見橋手前までの衝突面に測量模型の頂点を共有します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    void SouthGround()
    {
        var shore=ToyosuShoreImporter.FloorMesh();
        var shoreVertices=shore.vertices;var shoreIndices=shore.triangles;
        var direction=ToyosuTentRoom.Along;
        var cut=ToyosuTentRoom.Origin+direction*WalkingEnd;
        var vertices=new List<Vector3>(shoreVertices);
        var indices=new List<int>(shoreIndices.Length);
        for(int i=0;i<shoreIndices.Length;i+=3)
        {
            var a=shoreVertices[shoreIndices[i]];var b=shoreVertices[shoreIndices[i+1]];var c=shoreVertices[shoreIndices[i+2]];
            float da=Vector3.Dot(a-cut,direction),db=Vector3.Dot(b-cut,direction),dc=Vector3.Dot(c-cut,direction);
            if(da<=0 && db<=0 && dc<=0)walkable.Quad(a,b,c,c,Up);
            else if(da>=0 && db>=0 && dc>=0)
            {
                indices.Add(shoreIndices[i]);indices.Add(shoreIndices[i+1]);indices.Add(shoreIndices[i+2]);
            }
            else
            {
                // 旧歩行床と延長床の両方に同じ切り口の頂点を割り当てます。
                var triangle=new List<Vector3>{a,b,c};
                var near=Clip(triangle,cut,-direction);
                var far=Clip(triangle,cut,direction);
                for(int j=1;j+1<near.Count;j++)walkable.Quad(near[0],near[j],near[j+1],near[j+1],Up);
                int first=vertices.Count;
                vertices.AddRange(far);
                for(int j=1;j+1<far.Count;j++){indices.Add(first);indices.Add(first+j);indices.Add(first+j+1);}
            }
        }
        var mesh=new Mesh{indexFormat=vertices.Count>65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16};
        mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);
        const string name="富士見橋手前までの実測地盤";
        var surface=new GameObject(name);
        surface.transform.SetParent(root,false);
        surface.AddComponent<MeshCollider>().sharedMesh=ToyosuWorld.Store(mesh,name);
    }

    /// <summary>
    /// 先端の既存園路のうち、新しい歩行境界に収まった地表部分を歩行床へ加えます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    void ConnectGarden()
    {
        var garden=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Toyosu/Garden/園内の測量模型.toyosugarden");
        var ground=garden.transform.Find("園路と背後の施設").GetComponent<MeshFilter>().sharedMesh;
        var vertices=ground.vertices;var triangles=ground.triangles;
        for(int i=0;i<triangles.Length;i+=3)
        {
            var a=vertices[triangles[i]];var b=vertices[triangles[i+1]];var c=vertices[triangles[i+2]];
            if(Mathf.Max(a.y,Mathf.Max(b.y,c.y))>=6.8f || Vector3.Cross(b-a,c-a).normalized.y<=.45f)continue;
            BoundedSurface(additional,Up,new[]{a,b,c},ToyosuWalkArea.AdditionalCells);
        }
        additional.Save(root,"先端の両翼と護岸を結ぶ歩行面",null,true);
    }

    // ----------------------------------------

    /// <summary>
    /// 近景一式、実測の歩行床、段ごとの全座席を保存します。
    /// 引数はありません。返り値はありません（void）。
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
        SouthGround();
        for(int room=0;room<2;room++)Floor(ToyosuTentRoom.FloorCorners(room));
        ConnectGarden();
        FloorCredits();
        Stations();
        Ring(Vector3.Lerp(Quay[1],Quay[2],.72f),(Quay[2]-Quay[1]).normalized);
        Ring(Vector3.Lerp(Quay[0],Quay[1],.86f),(Quay[1]-Quay[0]).normalized);
        foreach(var surface in surfaces)
            surface.Value.Save(root,surface.Key,ToyosuWorld.SurfaceMaterial(surface.Key));
        var floor=walkable.Save(root,"赤枠内の歩行面",null,true).GetComponent<MeshCollider>();
        ToyosuLandBoundary.Fill(root,floor.sharedMesh);
    }
}

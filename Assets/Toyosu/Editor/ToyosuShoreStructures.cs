using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>映像と地盤断面に合わせ、護岸の上下を移動できる通路と腰掛けを制作します。</summary>
internal static partial class ToyosuShoreStructures
{
    const string RootName = "護岸に沿う坂・橋下段席・市場桟橋";
    internal const string SeatPrefix = "橋下の段席 ";
    static readonly JObject Survey = JObject.Parse(File.ReadAllText("Survey/護岸の立体園路.json"));
    static readonly float[][] Ramps = Survey["坂"].ToObject<float[][]>();
    static readonly float[][] Stands = Survey["橋下段席"].ToObject<float[][]>();
    static readonly float[][] Flights = Survey["横断階段"].ToObject<float[][]>();
    static readonly float[] BridgeScreen = Survey["豊洲大橋北の衝立"].ToObject<float[]>();
    static readonly Vector3 Along = (ToyosuWalkArea.NorthQuay[1] - ToyosuWalkArea.NorthQuay[0]).normalized;
    static readonly Vector3 Inland = Vector3.Cross(Vector3.up, Along);
    static readonly Vector3 Up = Vector3.up;
    const float Landing = 3.6f;
    const float SeatRise = .405f;
    const float SeatPitch = 1.04f;
    const int Rows = 4;
    const float Aisle = 1.25f;

    /// <summary>
    /// 沿岸距離、陸側へ測った奥行、標高（float、メートル）をUnity座標に変換します。
    /// 返り値は世界の位置（Vector3）です。
    /// </summary>
    internal static Vector3 Point(float s, float d, float y) => ToyosuWalkArea.NorthQuay[0] + Along*s + Inland*d + Up*y;

    /// <summary>
    /// 高低差を隠す擁壁と歩行面を同じ幾何にまとめ、必要な材質ごとに長い園路を区画分けします。
    /// </summary>
    sealed class Parts
    {
        internal readonly ToyosuMesh Stone = new ToyosuMesh(), Concrete = new ToyosuMesh(), Deck = new ToyosuMesh(),
            Riser = new ToyosuMesh(), Rail = new ToyosuMesh(), White = new ToyosuMesh(), Lamp = new ToyosuMesh(),
            Hedge = new ToyosuMesh(), Joint = new ToyosuMesh(), Earth = new ToyosuMesh();

        /// <summary>
        /// 仕上げと構造を区画名で保存し、通行に関わる面には同じ三角形の衝突を付けます。
        /// 引数は親（Transform）、区画名（string）、部材別の仕上げ（Material[]）です。返り値はありません（void）。
        /// </summary>
        internal void Save(Transform root, string name, Material[] m)
        {
            var group = new GameObject(name).transform;
            group.SetParent(root, false);
            Stone.Save(group,name+"の舗装石",m[0],true);
            Concrete.Save(group,name+"の擁壁と基礎",m[1],true);
            Deck.Save(group,name+"の木座面",m[2],true);
            Riser.Save(group,name+"の木段蹴込み",m[3],true);
            Rail.Save(group,name+"の手すり",m[4],true);
            White.Save(group,name+"の外装",m[5],true);
            Lamp.Save(group,name+"の照明",m[6]);
            Hedge.Save(group,name+"の生垣",m[7]);
            Joint.Save(group,name+"の継ぎ目",m[8]);
            Earth.Save(group,name+"の地山小口",m[9],true);
        }
    }

    /// <summary>
    /// 夜の園灯に照らされる写真材を作成します。
    /// 引数は素材名、画像パス、表面色（string）、繰返し倍率・光沢・発光強度（float）、仕上げ種別（int）。返り値は保存した材質（Material）です。
    /// </summary>
    static Material Finish(string name, string texture, string tint, float scale, float gloss = 0f, float emission = 0f, int mode = 0)
    {
        var shader = Shader.Find("豊洲/護岸の立体園路");
        if (!shader) throw new InvalidDataException("立体園路のシェーダーを読み込めません。");
        var mat = new Material(shader);
        if (texture != null)
        {
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Toyosu/"+texture);
            if (!mat.mainTexture) throw new FileNotFoundException("園路の仕上げ写真を取得できません。", texture);
            mat.mainTextureScale = Vector2.one*scale;
        }
        ColorUtility.TryParseHtmlString(tint, out var color);
        mat.SetColor("_Color",color);
        mat.SetFloat("_Gloss",gloss);
        mat.SetFloat("_Emit",emission);
        mat.SetFloat("_Finish",mode);
        return ToyosuWorld.Store(mat,"護岸園路の"+name);
    }

    // ----------------------------------------

    /// <summary>
    /// 地盤との取合いを共有した三つの沿岸区画に、坂、両橋の客席、階段、桟橋を作ります。
    /// 引数は公園の測量原点にある親（Transform）です。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform root)
    {
        var all = new GameObject(RootName).transform;
        all.SetParent(root, false);
        var seats = new GameObject("橋の下で水面を望む着席位置").transform;
        seats.SetParent(all,false);
        var materials = new[] {
            Finish("園路の骨材","仕上げ/石の骨材.png","#d1c9b9",.85f),
            Finish("型枠コンクリート","仕上げ/石の骨材.png","#b8b7af",.49f,mode:4),
            Finish("段鼻のデッキ","仕上げ/長尺デッキ.png","#ece7de",.54f,mode:1),
            Finish("縦の木板","仕上げ/長尺デッキ.png","#c7bbab",.60f,mode:1),
            Finish("亜鉛と鋼管",null,"#929d9c",1,.55f),
            Finish("桟橋の化粧板",null,"#d2d5d5",1,.18f,mode:2),
            Finish("白色線状灯",null,"#fff8e9",1,0,1.85f),
            Finish("刈り込み","Garden/段端の生垣.jpg","#cad3af",1.50f,mode:3),
            Finish("部材の目地",null,"#5b5b58",1),
            Finish("縁石下の土","Garden/園路の芝.jpg","#77785e",.6f)
        };
        var sections = new[] { new Parts(),new Parts(),new Parts() };
        for (int i=0;i<Ramps.Length;i++) Ramp(Section(sections,Ramps[i][0]), Ramps[i]);
        for (int i=0;i<Stands.Length;i++) Seating(Section(sections,Stands[i][0]), Stands[i], seats, i);
        foreach (var flight in Flights) CrossFlight(Section(sections,flight[0]),flight);
        BridgeApproach(sections[1]);
        Tunnel(sections[0]);
        EmbankmentEdges(root,sections);
        sections[0].Save(all,"荷揚げ桟橋と市場沿い",materials);
        sections[1].Save(all,"豊洲大橋と市場前",materials);
        sections[2].Save(all,"晴海大橋と豊洲公園側",materials);
        Physics.SyncTransforms();
    }

    /// <summary>
    /// 沿岸距離から描画区画を選びます。引数は区画列（Parts[]）と距離（float）です。
    /// 返り値は該当する区画（Parts）です。
    /// </summary>
    static Parts Section(Parts[] sections,float s) => sections[s<610 ? 0 : s<1232 ? 1 : 2];

    /// <summary>
    /// 沿岸方向の始終２断面を結んで平板を張ります。
    /// 引数は面の格納先（ToyosuMesh）、沿岸始終・各断面の海側と陸側の奥行・両端標高（float）です。返り値はありません（void）。
    /// </summary>
    static void Slab(ToyosuMesh mesh,float a,float b,float a0,float a1,float b0,float b1,float h0,float h1)
    {
        mesh.Quad(Point(a,a0,h0),Point(b,b0,h1),Point(b,b1,h1),Point(a,a1,h0),Up);
    }

    /// <summary>
    /// 始終の地面下から天端まで密閉した側壁を張ります。
    /// 引数は面（ToyosuMesh）、上端の二点と表向き（Vector3）、根入れ標高（float）。返り値はありません（void）。
    /// </summary>
    static void Wall(ToyosuMesh m,Vector3 a,Vector3 b,Vector3 normal,float bottom = 1.05f)
    {
        var c=b; c.y=bottom;
        var d=a; d.y=bottom;
        m.Quad(a,b,c,d,normal);
    }

    /// <summary>
    /// 路面に沿う二段の握りと支柱を作り、各末端は短く下向きに返します。
    /// 引数は格納先（Parts）、路肩の始点と終点（Vector3）です。返り値はありません（void）。
    /// </summary>
    static void Handrail(Parts parts,Vector3 a,Vector3 b)
    {
        int spans=Mathf.Max(1,Mathf.CeilToInt(Vector3.Distance(a,b)/1.90f));
        foreach (float h in new[]{.66f,.92f})
            parts.Rail.Tube(a+Up*h,b+Up*h,.024f,8);
        for (int i=0;i<=spans;i++)
        {
            var foot=Vector3.Lerp(a,b,(float)i/spans);
            parts.Rail.Tube(foot-Up*.06f,foot+Up*.92f,.027f,8);
            parts.Rail.Box(foot+Up*.011f,Along*.065f,Up*.012f,Inland*.062f);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 幅を保った傾斜路と水平踊り場を作り、下段園路側と上段広場側の接続辺を開けます。
    /// 引数は区画（Parts）、実測した両端・幅・標高・接続先（float[]）です。返り値はありません（void）。
    /// </summary>
    static void Ramp(Parts parts,float[] r)
    {
        float sign=Mathf.Sign(r[2]-r[0]), half=r[4]*.5f;
        float lower=r[0],upper=r[2],lo=r[1],hi=r[3],lowH=r[5],highH=r[6];
        // 坂本体は短い舗装版に分け、直線の長い見付けに伸縮目地を入れます。
        int bays=Mathf.CeilToInt(Mathf.Abs(upper-lower)/3.35f);
        for(int i=0;i<bays;i++)
        {
            float t0=(float)i/bays,t1=(float)(i+1)/bays;
            float a=Mathf.Lerp(lower,upper,t0),b=Mathf.Lerp(lower,upper,t1);
            float d=Mathf.Lerp(lo,hi,t0),e=Mathf.Lerp(lo,hi,t1);
            float h=Mathf.Lerp(lowH,highH,t0),k=Mathf.Lerp(lowH,highH,t1);
            Slab(parts.Stone,a,b,d-half,d+half,e-half,e+half,h,k);
            if(i>0) Slab(parts.Joint,a,a+sign*.014f,d-half,d+half,d-half,d+half,h+.003f,h+.003f);
            foreach(int side in new[]{-1,1})
            {
                float x=d+side*half,y=e+side*half;
                Vector3 p=Point(a,x,h),q=Point(b,y,k);
                Wall(parts.Concrete,p+Up*.085f,q+Up*.085f,Inland*side);
                parts.Concrete.Quad(p,q,q+Up*.085f,p+Up*.085f,-Inland*side);
                parts.Concrete.Quad(p+Up*.085f,q+Up*.085f,q+Up*.085f+Inland*(.095f*side),
                    p+Up*.085f+Inland*(.095f*side),Up);
            }
        }
        foreach (int side in new[]{-1,1})
            Handrail(parts,Point(lower,lo+side*(half-.12f),lowH),Point(upper,hi+side*(half-.12f),highH));
        // 映像08分18秒・08分37秒・20分26秒の市場側では、二段の握り棒の外側に濃色の縦格子が見えます。
        if(lower<=714f)
            RampScreen(parts,Point(lower,lo-half-.047f,lowH),Point(upper,hi-half-.047f,highH));

        // ----------------------------------------
        // 海側から下端へ、内陸側から上端へ直接曲がれるよう、踊り場に横桟を渡しません。
        float ls=lower-sign*Landing,us=upper+sign*Landing;
        Slab(parts.Stone,ls,lower,lo-half,lo+half-.36f,lo-half,lo+half,lowH-.024f,lowH);
        // 踊り場の海側は隅を落とし、歩道に向かう短い扇形の舗装を既存路面と同じ高さまで下げます。
        var p0=Point(ls,lo-half,lowH-.024f);
        var p1=Point(lower,lo-half,lowH);
        var p2=Point(lower-sign*.34f,r[7],lowH-.061f);
        var p3=Point(ls+sign*.62f,r[7],lowH-.061f);
        parts.Stone.Quad(p0,p1,p2,p3,Up);
        Wall(parts.Concrete,p1,p2,Along*sign,lowH-.13f);
        Wall(parts.Concrete,p2,p3,-Inland,lowH-.13f);
        Wall(parts.Concrete,p3,p0,-Along*sign,lowH-.13f);
        Wall(parts.Concrete,p0,Point(ls,lo+half-.36f,lowH-.024f),-Along*sign);
        Wall(parts.Concrete,Point(ls,lo+half-.36f,lowH-.024f),Point(lower,lo+half,lowH),Inland);
        Slab(parts.Stone,upper,us,hi-half,r[8],hi-half,r[8],highH,highH);
        Wall(parts.Concrete,Point(upper,hi-half,highH),Point(us,hi-half,highH),-Inland);
        Wall(parts.Concrete,Point(upper,r[8],highH),Point(us,r[8],highH),Inland);
        Wall(parts.Concrete,Point(upper,hi-half,highH),Point(upper,r[8],highH),-Along*sign);
        Wall(parts.Concrete,Point(us,hi-half,highH),Point(us,r[8],highH),Along*sign);
    }

    /// <summary>
    /// 坂側面に目の細かな縦格子を取り付け、踊り場へ折れる箇所で格子も終えます。
    /// 引数は部材（Parts）、海側の路肩の下端・上端（Vector3）です。返り値はありません（void）。
    /// </summary>
    static void RampScreen(Parts parts,Vector3 start,Vector3 end)
    {
        Vector3 axis=Vector3.ProjectOnPlane(end-start,Up).normalized;
        Vector3 normal=Vector3.Cross(Up,axis).normalized;
        int bays=Mathf.CeilToInt(Vector3.Distance(start,end)/1.82f);
        for(int i=0;i<bays;i++)
        {
            Vector3 a=Vector3.Lerp(start,end,(float)i/bays),b=Vector3.Lerp(start,end,(i+1f)/bays);
            foreach(float h in new[]{.13f,1.055f})
                parts.Joint.Tube(a+Up*h,b+Up*h,.021f,6);
            for(int j=0;j<16;j++)
            {
                Vector3 foot=Vector3.Lerp(a,b,j/16f);
                float radius=j==0 ? .025f : .010f;
                var p=foot-axis*radius+Up*.13f;var q=p+axis*(2*radius);
                var r=q+Up*.925f; var s=p+Up*.925f;var lip=normal*radius;
                parts.Joint.Quad(p+lip,q+lip,r+lip,s+lip,normal);
                parts.Joint.Quad(p-lip,q-lip,r-lip,s-lip,-normal);
                parts.Joint.Quad(p-lip,p+lip,s+lip,s-lip,-axis);
                parts.Joint.Quad(q+lip,q-lip,r-lip,r+lip,axis);
            }
        }
        parts.Joint.Box(end+Up*.59f,axis*.025f,Up*.48f,normal*.025f);
    }
}

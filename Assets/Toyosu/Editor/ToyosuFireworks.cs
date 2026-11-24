using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UdonSharpEditor;

/// <summary>お台場沖に花火の上演を配置し、豊洲側に開演操作を設けます。</summary>
internal static class ToyosuFireworks
{
    private const string Folder = "Assets/Toyosu/花火/";
    internal static readonly Vector3 Launch = new Vector3(-582, 0, -1265);

    /// <summary>
    /// 菊の外星・内芯、引き尾、開花の閃光を共用するメッシュを作ります。
    /// 引数はありません。返り値は保存した Mesh です。
    /// </summary>
    private static Mesh StarMesh()
    {
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        var data = new List<Vector2>();
        var faces = new List<int>();
        var random = new System.Random(20221203);
        // 球面に均等に散らした星一つずつの軌道を、色芯・残光ともに同じ角度で保存します。
        const int stars = 437;
        for (int i = 0; i < stars; i++)
        {
            float y = 1 - (i + .08f + .84f*(float)random.NextDouble()) * 2 / stars;
            float angle = i * 2.399963f + (float)random.NextDouble() * .22f;
            float radius = Mathf.Sqrt(1-y*y);
            var direction = Quaternion.Euler(32,9,17)*new Vector3(Mathf.Cos(angle)*radius, y, Mathf.Sin(angle)*radius);
            float seed = (float)random.NextDouble();
            Strip(direction, seed, 0, 8);
            Strip(direction, seed, 1, 1);
        }
        Strip(Vector3.up, .71f, 2, 8);
        Strip(Vector3.up, .5f, 3, 1);
        for(int j=0;j<4;j++) Strip(new Vector3(Mathf.Cos(j*1.9f),.6f,Mathf.Sin(j*1.9f)),j*.23f,4,1);
        var mesh = new Mesh();
        mesh.SetVertices(pos); mesh.SetUVs(0,uv); mesh.SetUVs(1,data); mesh.SetTriangles(faces,0);
        mesh.bounds = new Bounds(new Vector3(0,-375,0),new Vector3(780,2270,780));
        return ToyosuWorld.Store(mesh,"花火の星と引き尾");

        /*
         * 同じ星の方向に沿う帯や光点を追加します。引数は方向（Vector3）、種（float）、
         * 部位番号と分割数（int）。返り値はありません。
         */
        void Strip(Vector3 direction,float seed,int part,int segments)
        {
            int first=pos.Count;
            for(int j=0;j<=segments;j++)
            {
                for(int edge=0;edge<2;edge++)
                {
                    pos.Add(direction);
                    uv.Add(new Vector2(edge*2-1,j/(float)segments));
                    data.Add(new Vector2(seed,part));
                }
                if (j==0) continue;
                int v=first+j*2-2;
                faces.AddRange(new[]{v,v+1,v+2,v+1,v+3,v+2});
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 撮影動画の展開に沿って、扇打ち・色芯・銀の連発・終盤の錦冠を組み合わせます。
    /// 引数は設定先の上演装置（ToyosuFireworkShow）。返り値はありません。
    /// </summary>
    private static void Score(ToyosuFireworkShow show)
    {
        var times=new List<float>(); var centers=new List<Vector3>();
        var shapes=new List<Vector4>(); var colors=new List<Color>();
        Color gold=new Color(1,.64f,.25f), silver=new Color(.84f,.91f,1);
        Color rose=new Color(1,.22f,.46f), jade=new Color(.31f,1,.70f);
        Color violet=new Color(.53f,.34f,1), orange=new Color(1,.36f,.12f);
        var random=new System.Random(1122);
        var across=new Vector3(.91f,0,-.414f);
        /*
         * 一組の花火に配置と高さをつけます。引数は開花秒・間隔・高さ・半径（float）、
         * 玉数と種類（int）、発光色（Color）。返り値はありません。
         */
        void Phrase(float time,int count,float spacing,float height,float size,int kind,Color color)
        {
            for(int i=0;i<count;i++)
            {
                float alternate=(i%3-1)*Mathf.Min(size*.66f,56);
                float drift=(float)random.NextDouble()-.5f;
                times.Add(time+i*spacing);
                centers.Add(Launch+across*(alternate+drift*18)+Vector3.up*(95f+height*1.65f+drift*28f));
                shapes.Add(new Vector4(1.82f*size*(.91f+.20f*(float)random.NextDouble()),kind,
                    (float)random.NextDouble()*6.28f,kind==3?.93f:1));
                colors.Add(color);
            }
        }
        Phrase(3.5f,3,1.72f,76,39,3,gold);       Phrase(12,3,2.2f,122,59,0,rose);
        Phrase(24,4,1.48f,104,48,3,gold);        Phrase(34,3,2.08f,135,72,0,rose);
        Phrase(42,4,1.27f,110,46,3,rose);        Phrase(51,3,2.36f,144,64,0,jade);
        Phrase(63,3,2.5f,115,63,1,silver);       Phrase(76,5,1.58f,106,50,3,rose);
        Phrase(89,4,2.5f,137,56,0,gold);         Phrase(104,3,2.3f,159,64,1,silver);
        Phrase(116,4,1.68f,109,47,3,orange);     Phrase(130,4,1.42f,151,75,0,silver);
        Phrase(144,4,2.1f,148,63,0,rose);        Phrase(158,3,2.25f,153,66,0,orange);
        Phrase(172,6,1.35f,109,43,3,gold);       Phrase(185,4,2.35f,136,64,0,jade);
        Phrase(199,4,2.12f,148,63,1,orange);     Phrase(210,6,1.29f,130,58,3,silver);
        Phrase(225,4,2.2f,142,65,0,violet);      Phrase(239,5,1.57f,150,72,2,gold);
        Phrase(250,6,1.28f,156,77,2,gold);       Phrase(260,6,1.18f,174,92,2,gold);
        Phrase(270,4,1.10f,163,78,2,gold);       Phrase(276,5,.93f,119,56,3,silver);
        Phrase(282,4,1.08f,170,87,0,rose);        Phrase(288,3,.72f,199,105,2,silver);
        show.burstTimes=times.ToArray(); show.centers=centers.ToArray();
        show.shapes=shapes.ToArray(); show.colors=colors.ToArray();
    }

    // ----------------------------------------

    /// <summary>
    /// 斜め柵の操作ボタンと、海上の花火・遠くから届く音源を結びます。
    /// 引数は公園の原点（Transform）と鉄板上の花火ボタン（GameObject）。返り値は操作対象（ToyosuFireworkShow）。
    /// </summary>
    internal static ToyosuFireworkShow Build(Transform root, GameObject button)
    {
        var group=new GameObject("お台場沖の花火").transform;
        group.SetParent(root,false);
        var show=button.AddUdonSharpComponent<ToyosuFireworkShow>();
        show.water=AssetDatabase.LoadAssetAtPath<Material>("Assets/Toyosu/生成物/湾岸灯火の映り込み.mat");
        Score(show);
        var mesh=StarMesh();
        var material=ToyosuWorld.Store(new Material(Shader.Find("Toyosu/OdaibaFirework")),"湾上の色火");
        material.SetVector("_LaunchOrigin",new Vector4(Launch.x,2,Launch.z,1));
        show.shells=new MeshRenderer[14];
        for(int i=0;i<show.shells.Length;i++)
        {
            var obj=new GameObject("打ち上げの描画枠 "+(i+1));
            obj.transform.SetParent(group,false); obj.transform.position=Launch+Vector3.up*120;
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material; renderer.enabled=false;
            renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            renderer.allowOcclusionWhenDynamic=false; show.shells[i]=renderer;
        }
        var sound=new GameObject("台場沖から届く音");
        sound.transform.SetParent(group,false); sound.transform.position=Launch+Vector3.up*130;
        var source=sound.AddComponent<AudioSource>();
        source.playOnAwake=false; source.spatialBlend=1; source.dopplerLevel=0;
        source.rolloffMode=AudioRolloffMode.Linear; source.minDistance=800; source.maxDistance=3400;
        source.volume=.53f;
        var spatial=sound.AddComponent<VRC.SDK3.Components.VRCSpatialAudioSource>();
        spatial.EnableSpatialization=true; spatial.UseAudioSourceVolumeCurve=true;
        spatial.Near=800; spatial.Far=3400; spatial.Gain=0;
        show.reportSource=source;
        show.reports=new AudioClip[3];
        for(int i=0;i<3;i++) show.reports[i]=AssetDatabase.LoadAssetAtPath<AudioClip>(Folder+"湾を渡る残響"+(i+1)+".wav");
        var backing=UdonSharpEditorUtility.GetBackingUdonBehaviour(show);
        backing.interactText="花火の入切"; backing.proximity=2.6f;
        EditorUtility.SetDirty(show);
        UdonSharpEditorUtility.CopyProxyToUdon(show);
        Debug.Log("斜め柵の操作盤に花火 "+show.centers.Length+" 発を接続しました。");
        return show;
    }
}

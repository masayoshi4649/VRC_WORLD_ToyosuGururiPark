using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Components;
using VRC.SDKBase.Editor;
using Object = UnityEngine.Object;

/// <summary>測量模型、現地写真、SDK の着席機能を組み合わせて編集可能なシーンに保存します。</summary>
public static class ToyosuWorld
{
    internal const string ScenePath="Assets/Toyosu/豊洲ぐるり公園.unity";
    const string Generated="Assets/Toyosu/生成物/";
    const string Textures="Assets/Toyosu/Textures/";
    const string Finishes="Assets/Toyosu/仕上げ/";
    internal static readonly List<Vector3> Footlights=new List<Vector3>();

    /// <summary>
    /// 同じ名前のアセットの識別子を維持して内容を保存します。
    /// 引数は新しい内容（T）、名前（string）。返り値は保存済みのアセット（T）。
    /// </summary>
    internal static T Store<T>(T source,string name) where T:Object
    {
        string path=Generated+name+(source is Material ? ".mat" : ".asset");
        var existing=AssetDatabase.LoadAssetAtPath<T>(path);
        source.name=name;
        if (existing==null) { AssetDatabase.CreateAsset(source,path); return source; }
        EditorUtility.CopySerialized(source,existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(source);
        return existing;
    }

    /// <summary>
    /// 近景の仕上げごとに色・テクスチャ・光沢を設定します。
    /// 引数は部材名（string）。返り値は保存済みの材質（Material）。
    /// </summary>
    internal static Material SurfaceMaterial(string name)
    {
        var m=new Material(Shader.Find("Toyosu/ParkFinish"));
        string tint="#ffffff", texture=null;
        Vector2 scale=Vector2.one;
        int mode=0;
        switch(name)
        {
            case "制作資料の銘板": texture=Finishes+"制作資料の銘板.png"; break;
            case "段床の長尺板": texture=Finishes+"長尺デッキ.png"; scale=new Vector2(.27f,1); break;
            case "縦張りの蹴込み": texture=Finishes+"長尺デッキ.png"; scale=new Vector2(.33f,1); tint="#c59e8a"; mode=2; break;
            case "遊歩道の舗装": texture=Textures+"護岸の舗装.png"; scale=Vector2.one/1.6f; mode=1; break;
            case "石の横断帯": texture=Finishes+"石の骨材.png"; scale=Vector2.one; tint="#e5ddcb"; break;
            case "上段の広場": texture=Finishes+"石の骨材.png"; mode=4; scale=Vector2.one/2; break;
            case "護岸の石": texture=Finishes+"石の骨材.png"; tint="#9c9892"; break;
            case "塗装鋼の柵": tint="#323a40"; mode=3; break;
            case "照明の筐体": tint="#5a5350"; mode=3; break;
            case "段鼻の縁金": tint="#857d72"; mode=3; break;
            case "乳白の灯り": tint="#ffcd8e"; m.SetFloat("_Emission",1.08f); break;
            case "浮環の反射帯": tint="#f3e5c6"; break;
            case "救命浮環": tint="#ea6336"; break;
            case "救命索": tint="#a69270"; break;
        }
        ColorUtility.TryParseHtmlString(tint,out var color);
        m.SetColor("_Color",color); m.SetFloat("_Mode",mode);
        if (texture!=null)
        {
            m.mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>(texture);
            if (!m.mainTexture) throw new FileNotFoundException("仕上げ画像が見つかりません。",texture);
        }
        if(mode==1) m.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(Textures+"護岸の舗装の法線.png"));
        m.mainTextureScale=scale;
        return Store(m,name);
    }

    // ----------------------------------------

    /// <summary>
    /// 測量シーンを保存した後、同じシーンの眺望を検証用に撮影します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    public static void GenerateAndPreview()
    {
        Generate();
        Preview();
    }

    /// <summary>
    /// 園灯と足元灯の照度分布を一度だけ焼き込みます。
    /// 引数は園路の親（Transform）。返り値はありません。
    /// </summary>
    static void Illuminate(Transform root)
    {
        const int size=640;
        var samples=new Color[size*size];
        var lights=root.GetComponentsInChildren<Light>().Where(l=>l.type==LightType.Spot || l.type==LightType.Point).ToArray();
        for(int z=0;z<size;z++) for(int x=0;x<size;x++)
        {
            float px=(x+.5f)*160/size-60, pz=(z+.5f)*160/size-85;
            float warm=0, white=.08f;
            foreach(var p in Footlights)
            {
                float dx=p.x-px,dz=p.z-pz;
                warm+=.48f/Mathf.Pow(1+(dx*dx+dz*dz)*1.6f,1.45f);
            }
            foreach(var l in lights)
            {
                var p=l.transform.position;
                float dx=p.x-px,dz=p.z-pz;
                white+=.91f/Mathf.Pow(1+(dx*dx+dz*dz)/32,1.55f);
            }
            samples[z*size+x]=new Color(white+warm,white*.96f+warm*.68f,white*.88f+warm*.36f,1);
        }
        var map=new Texture2D(size,size,TextureFormat.RGBA32,false,true) { wrapMode=TextureWrapMode.Clamp };
        map.SetPixels(samples); map.Apply();
        map=Store(map,"園灯と足元灯の照度");
        foreach(var r in root.GetComponentsInChildren<MeshRenderer>())
        {
            var m=r.sharedMaterial;
            if(!m || m.shader.name!="Toyosu/ParkFinish") continue;
            m.SetTexture("_Illumination",map);
            EditorUtility.SetDirty(m);
        }
    }

    /// <summary>
    /// 空、海面、アバターを照らす環境光を設定します。
    /// 引数は地理原点（Transform）。返り値はありません。
    /// </summary>
    static void Environment(Transform root)
    {
        RenderSettings.skybox=Store(new Material(Shader.Find("Toyosu/HarbourSky")),"都心の夜空");
        RenderSettings.ambientMode=AmbientMode.Trilight;
        RenderSettings.ambientSkyColor=new Color(.36f,.40f,.51f);
        RenderSettings.ambientEquatorColor=new Color(.27f,.29f,.34f);
        RenderSettings.ambientGroundColor=new Color(.19f,.17f,.17f);
        RenderSettings.fog=false;
        var water=new ToyosuMesh();
        water.Quad(new Vector3(-7000,0,-7000),new Vector3(-7000,0,7000),new Vector3(7000,0,7000),new Vector3(7000,0,-7000),Vector3.up);
        var material=new Material(Shader.Find("Toyosu/HarbourWater"));
        material.SetTexture("_Shore",AssetDatabase.LoadAssetAtPath<Texture2D>(Textures+"湾岸の反射色.png"));
        material.SetTexture("_Ripple",AssetDatabase.LoadAssetAtPath<Texture2D>(Textures+"湾の細波.png"));
        water.Save(root,"潮の流れる東京湾",Store(material,"湾岸灯火の映り込み"));
    }

    /// <summary>
    /// SDKの初期位置、視野距離、定員を設定します。
    /// 引数は地理原点（Transform）、再生成前のワールド識別子（string）。返り値はありません。
    /// </summary>
    static void Descriptor(Transform root,string worldId)
    {
        var worldAsset=AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VRCWorld.prefab");
        var world=(GameObject)PrefabUtility.InstantiatePrefab(worldAsset);
        PrefabUtility.UnpackPrefabInstance(world,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
        world.transform.SetParent(root,false); world.transform.localPosition=Vector3.zero;
        var descriptor=world.GetComponent<VRCSceneDescriptor>();
        if (!string.IsNullOrEmpty(worldId)) world.GetComponent<VRC.Core.PipelineManager>().blueprintId=worldId;
        var spawns=new List<Transform>();
        foreach(float z in new[]{-17f,-13.8f,-10.6f,-7.4f,-4.2f,-1f,2.2f,5.4f})
        {
            var spot=new GameObject("遊歩道の合流地点 "+(spawns.Count+1)).transform;
            spot.SetParent(world.transform,false);
            spot.SetPositionAndRotation(new Vector3(-4.7f+z*.09f,2.04f,z),Quaternion.Euler(0,236,0));
            spawns.Add(spot);
        }
        descriptor.spawns=spawns.ToArray();
        descriptor.spawnRadius=.55f;
        descriptor.RespawnHeightY=-2;
        var reference=new GameObject("湾岸眺望の参照カメラ").AddComponent<Camera>();
        reference.transform.SetParent(world.transform,false);
        reference.enabled=false;
        reference.clearFlags=CameraClearFlags.Skybox;
        reference.nearClipPlane=.03f; reference.farClipPlane=14000;
        descriptor.ReferenceCamera=reference.gameObject;
        var settings=new SerializedObject(descriptor);
        var capacity=settings.FindProperty("capacity");
        if(capacity!=null) capacity.intValue=64;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Windows版の制作シーンを生成し、同じシーンを次回の初期画面に設定します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/測量資料からシーンを再生成")]
    public static void Generate()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!AssetDatabase.IsValidFolder("Assets/Toyosu/生成物")) AssetDatabase.CreateFolder("Assets/Toyosu","生成物");
        string worldId=null;
        if (File.Exists(ScenePath))
        {
            var saved=EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            var existing=Object.FindObjectsOfType<VRC.Core.PipelineManager>(true).FirstOrDefault(p=>p.gameObject.scene==saved);
            if(existing) worldId=existing.blueprintId;
        }
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if (!UpdateLayers.AreLayersSetup()) UpdateLayers.SetupEditorLayers();
        if (!UpdateLayers.IsCollisionLayerMatrixSetup()) UpdateLayers.SetupCollisionLayerMatrix();
        var root=new GameObject("豊洲ぐるり公園 北西角").transform;
        Footlights.Clear();
        Environment(root);
        new ToyosuTerrace(root).Build();
        ToyosuSkyline.Build(root);
        ToyosuGarden.Build(root);
        ToyosuPhotoHorizon.Build(root);
        Illuminate(root);
        ToyosuWaterReflection.Bake(root);
        ToyosuShowPanel.Build(root);
        Descriptor(root,worldId);
        if (!EditorSceneManager.SaveScene(scene,ScenePath)) throw new IOException("シーンを保存できませんでした。");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(ScenePath,true)};
        AssetDatabase.SaveAssets();
        Debug.Log("測量・着席・夜景シーンを保存しました。");
    }

    // ----------------------------------------

    /// <summary>
    /// 座席からの眺望と、海側から見上げた段床を画像に保存します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    public static void Preview()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Directory.CreateDirectory("Build");
        var cam=new GameObject("検証用カメラ").AddComponent<Camera>();
        cam.clearFlags=CameraClearFlags.Skybox; cam.farClipPlane=14000; cam.nearClipPlane=.04f;
        var target=new RenderTexture(1600,900,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB) { antiAliasing=4 };
        target.Create(); cam.targetTexture=target;
        try
        {
            Capture(cam,target,new Vector3(1.4f,4.92f,-7),new Vector3(-180,4,-137),59,"座席からの眺望");
            Capture(cam,target,new Vector3(-3.2f,3.60f,4.4f),new Vector3(-7.9f,3.15f,-14),73,"夜のベンチ");
            Capture(cam,target,new Vector3(-16f,11.5f,10),new Vector3(3,3,-11),66,"段床と広場");
            var lookout=new Vector3(4.2f,5.87f,-11f);
            var bridge=lookout+Quaternion.Euler(1.3f,241,0)*Vector3.forward*1600;
            Capture(cam,target,lookout,bridge,26,"レインボーブリッジと水面");
            Capture(cam,target,new Vector3(6,6.94f,-31),new Vector3(42,5,-71),51,"南端の階段と植え込み");
            Capture(cam,target,new Vector3(8,6.94f,13),new Vector3(43,5,43),51,"北端の階段と植え込み");
            var northEdge=new Vector3(8.193f,3.032f,15.222f);
            Capture(cam,target,northEdge,northEdge+Quaternion.Euler(6.128f,56.775f,-.777f)*Vector3.forward,79.894f,"北東の遊歩道と段端");
            var southEdge=new Vector3(11.75f,6.92f,-27.60f);
            Capture(cam,target,southEdge,southEdge+Quaternion.Euler(12,196,0)*Vector3.forward,79,"南西の広場と足元");
            var panel=GameObject.Find(ToyosuShowPanel.RailName).transform;
            var panelEye=panel.position-panel.forward*1.62f+Vector3.up*.67f;
            Capture(cam,target,panelEye,panel.position,43,"斜め柵の上映操作盤");
            var firePlate=GameObject.Find(ToyosuShowPanel.FireRailName).transform;
            Capture(cam,target,firePlate.position-firePlate.forward*1.62f+Vector3.up*.67f,firePlate.position,43,"斜め柵の花火スイッチ");
            var plaque=GameObject.Find("制作資料の銘板").transform;
            var plaqueEye=plaque.position-plaque.forward*.65f+Vector3.up*1.55f;
            Capture(cam,target,plaqueEye,plaque.position,40,"階段上部の床にある制作資料");
            var boardsCenter=(panel.position+firePlate.position)*.5f;
            Capture(cam,target,boardsCenter-panel.forward*3.0f+Vector3.up*.95f,boardsCenter,44,"上段広場の二枚の操作盤");
            var upperWalk=new Vector3(9,6.94f,-6);
            Capture(cam,target,upperWalk,upperWalk+Quaternion.Euler(-2,78,0)*Vector3.forward*450,36,"公園から見た豊洲市場");
            Capture(cam,target,upperWalk,upperWalk+Quaternion.Euler(-2.8f,65,0)*Vector3.forward*450,19,"市場の銀色外装と窓");
            // 比較写真は園内より北にある豊洲大橋西側の歩道から南を向いています。
            var marketReference=new Vector3(530.7f,18.8f,614.2f);
            ToyosuWaterReflection.AtMarket(cam,new Vector3(453,.32f,494),()=>
                Capture(cam,target,marketReference,new Vector3(367.3f,22.6f,218.8f),13,"資料照合用・豊洲大橋から見た市場"));
            var edge=new Vector3(-8.1f,3.64f,-19);
            Capture(cam,target,edge,edge+Quaternion.Euler(-2,297,0)*Vector3.forward*1200,20,"外縁から東京タワー方面");
            var northQuay=new Vector3(-6.8f,3.68f,6);
            Capture(cam,target,northQuay,northQuay+Quaternion.Euler(-1.8f,33,0)*Vector3.forward*1200,19.5f,"豊洲大橋とスカイツリー");
            Capture(cam,target,northQuay,northQuay+Quaternion.Euler(-3.85f,22.54f,0)*Vector3.forward*1200,8,"スカイツリーの塔頂");
            Capture(cam,target,upperWalk,upperWalk+Quaternion.Euler(-3,131,0)*Vector3.forward*1300,27,"有明の住棟");
            CaptureFireworks(cam,target,lookout);
            var sea=Object.FindObjectsOfType<MeshRenderer>().First(r=>r.sharedMaterial && r.sharedMaterial.shader.name=="Toyosu/HarbourWater");
            var smooth=new Material(sea.sharedMaterial);
            var original=sea.sharedMaterial;
            try
            {
                smooth.SetFloat("_WaveStrength",0);
                sea.sharedMaterial=smooth;
                Capture(cam,target,lookout,bridge,26,"平水時の反射検証","Logs");
            }
            finally { sea.sharedMaterial=original; Object.DestroyImmediate(smooth); }
        }
        finally { cam.targetTexture=null; RenderTexture.active=null; Object.DestroyImmediate(cam.gameObject); target.Release(); Object.DestroyImmediate(target); }
    }

    /// <summary>
    /// 上演終盤の同じ瞬間を空・水面ともに描画し、座席からの写真を保存します。
    /// 引数は撮影カメラ（Camera）、描画先（RenderTexture）、視点（Vector3）。返り値はありません。
    /// </summary>
    private static void CaptureFireworks(Camera cam,RenderTexture target,Vector3 lookout)
    {
        var show=Object.FindObjectOfType<ToyosuFireworkShow>();
        const float time=267.46f;
        var restorations=new List<Action>();
        Vector3 glow=Vector3.zero, weightedPosition=Vector3.zero;
        float weight=0;
        try
        {
            for(int i=0;i<show.burstTimes.Length;i++)
            {
                float age=time-show.burstTimes[i];
                if(age < -2.4f || age>6.5f) continue;
                var r=show.shells[i%show.shells.Length];
                var original=r.sharedMaterial; var pos=r.transform.position;
                var moment=new Material(original);
                moment.SetFloat("_Age",age); moment.SetVector("_Shape",show.shapes[i]); moment.SetColor("_Tint",show.colors[i]);
                r.transform.position=show.centers[i]; r.sharedMaterial=moment; r.enabled=true;
                restorations.Add(()=>{r.enabled=false;r.sharedMaterial=original;r.transform.position=pos;Object.DestroyImmediate(moment);});
                if(age<0) continue;
                float light=Mathf.Exp(-age*.87f)*Mathf.Min(1,age*18)*show.shapes[i].x/80;
                Color color=show.colors[i]; glow+=new Vector3(color.r,color.g,color.b)*light;
                weightedPosition+=show.centers[i]*light; weight+=light;
            }
            var sea=Object.FindObjectsOfType<MeshRenderer>().Single(s=>s.sharedMaterial==show.water);
            var water=new Material(show.water);
            water.SetVector("_FireworkLight",new Vector4(glow.x,glow.y,glow.z,weight));
            if(weight>0) water.SetVector("_FireworkOrigin",weightedPosition/weight);
            sea.sharedMaterial=water;
            restorations.Add(()=>{sea.sharedMaterial=show.water;Object.DestroyImmediate(water);});
            Capture(cam,target,lookout,ToyosuFireworks.Launch+Vector3.up*225,39,"座席からのお台場花火");
        }
        finally { foreach(var restore in restorations) restore(); }
    }

    /// <summary>
    /// 指定した視点から色管理済みのPNGを書き出します。
    /// 引数はカメラ（Camera）、描画先（RenderTexture）、視点と注視点（Vector3）、縦画角（float）、名前と出力先（string）。
    /// 返り値はありません。
    /// </summary>
    static void Capture(Camera cam,RenderTexture target,Vector3 from,Vector3 to,float fov,string name,string directory="Build")
    {
        cam.transform.SetPositionAndRotation(from,Quaternion.LookRotation(to-from));
        cam.fieldOfView=fov;
        cam.Render();
        RenderTexture.active=target;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
        image.Apply();
        File.WriteAllBytes(Path.Combine(directory,name+".png"),image.EncodeToPNG());
        Object.DestroyImmediate(image);
    }
}

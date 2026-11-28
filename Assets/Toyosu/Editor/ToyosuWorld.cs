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
        var coast=new List<float>{-7000};
        for (int p=-160;p<=112;p+=2) coast.Add(p);
        coast.Add(7000);
        var vertices=new Vector3[coast.Count*coast.Count];
        var triangles=new List<int>(6*(coast.Count-1)*(coast.Count-1));
        for (int iz=0;iz<coast.Count;iz++)
            for (int ix=0;ix<coast.Count;ix++)
            {
                int i=iz*coast.Count+ix;
                vertices[i]=new Vector3(coast[ix],0,coast[iz]);
                if (ix==0 || iz==0) continue;
                int southwest=i-coast.Count-1;
                triangles.AddRange(new[]{southwest,i-1,i,southwest,i,southwest+1});
            }
        var grid=new Mesh{vertices=vertices};
        grid.SetTriangles(triangles,0);
        grid.RecalculateNormals();
        water.Append(grid);
        Object.DestroyImmediate(grid);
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
        ToyosuBridgeUndersides.Build(root);
        ToyosuGarden.Build(root);
        ToyosuNorthShore.Build(root);
        ToyosuPromenadeFixtures.Build(root);
        ToyosuShoreStructures.Build(root);
        ToyosuPhotoHorizon.Build(root);
        Illuminate(root);
        ToyosuWaterReflection.Bake(root);
        ToyosuShowPanel.Build(root);
        var videos=root.GetComponentsInChildren<ToyosuVideoController>(true).OrderBy(video=>video.roomId).ToArray();
        ToyosuParkPickups.Build(root);
        ToyosuTentServices.Build(root,videos);
        ToyosuParkGuideBuilder.Build(root);
        Descriptor(root,worldId);
        if (!EditorSceneManager.SaveScene(scene,ScenePath)) throw new IOException("シーンを保存できませんでした。");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(ScenePath,true)};
        AssetDatabase.SaveAssets();
        Debug.Log("測量・着席・夜景シーンを保存しました。");
    }

    // ----------------------------------------

    /// <summary>
    /// 延長した遊歩道の三地点から、歩行者の目の高さで湾と橋を撮影します。
    /// 引数はありません。返り値はありません（void）。画像はBuildフォルダーに保存します。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/拡張した遊歩道を撮影")]
    public static void PreviewWaterfront()
    {
        EditorSceneManager.OpenScene(ScenePath);
        Physics.SyncTransforms();
        Directory.CreateDirectory("Build");
        var camera=new GameObject("延長園路の撮影カメラ").AddComponent<Camera>();
        var target=new RenderTexture(1440,810,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){antiAliasing=4};
        try
        {
            target.Create();
            camera.targetTexture=target;
            camera.clearFlags=CameraClearFlags.Skybox;
            camera.nearClipPlane=.04f;
            camera.farClipPlane=14000f;
            var north=ToyosuWalkArea.NorthQuay;
            var along=(north[1]-north[0]).normalized;
            var right=Vector3.Cross(Vector3.up,along);
            var bridge=north[0]+along*691f+right*4f;
            Photograph(bridge,along-right*.28f,"遊歩道から見た豊洲大橋");
            var park=north[north.Length-1]-along*30f+right*2.7f;
            Photograph(park,-along-right*.16f,"豊洲公園側から見た水辺");
            Photograph(park,along+right*.14f,"豊洲公園へ向かう終端");
            var south=ToyosuTentRoom.Origin+ToyosuTentRoom.Along*313f+ToyosuTentRoom.Inland*5.4f;
            Photograph(south,-ToyosuTentRoom.Along-ToyosuTentRoom.Inland*.23f,"富士見橋側から見た遊歩道");
            CaptureMarket(camera,target);
        }
        finally
        {
            camera.targetTexture=null;
            RenderTexture.active=null;
            Object.DestroyImmediate(camera.gameObject);
            target.Release();
            Object.DestroyImmediate(target);
        }

        /// <summary>
        /// 描画された遊歩道の支持面から1.62mの目線で園路を撮ります。
        /// 引数 point・direction（Vector3）は路上位置と視線、name（string）は画像名です。返り値はありません（void）。
        /// </summary>
        void Photograph(Vector3 point,Vector3 direction,string name)
        {
            if(!Physics.Raycast(point+Vector3.up*7f,Vector3.down,out var hit,8f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                throw new InvalidDataException("園路の撮影位置に足場がありません。"+name);
            var eye=hit.point+Vector3.up*1.62f;
            Capture(camera,target,eye,eye+direction*80f-Vector3.up*2.4f,64f,name);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 豊洲市場を先端広場と豊洲大橋西側の歩道から撮影し、同じ画角で各版を照合します。
    /// 引数 camera（Camera）は撮影用カメラ、target（RenderTexture）は描画先です。返り値はありません（void）。
    /// </summary>
    private static void CaptureMarket(Camera camera,RenderTexture target)
    {
        var upperWalk=new Vector3(9,6.94f,-6);
        Capture(camera,target,upperWalk,upperWalk+Quaternion.Euler(-2,78,0)*Vector3.forward*450,36,"公園から見た豊洲市場");
        Capture(camera,target,upperWalk,upperWalk+Quaternion.Euler(-2.8f,65,0)*Vector3.forward*450,19,"市場の銀色外装と窓");
        var marketReference=new Vector3(530.7f,18.8f,614.2f);
        ToyosuWaterReflection.AtMarket(camera,new Vector3(453,.32f,494),()=>
            Capture(camera,target,marketReference,new Vector3(367.3f,22.6f,218.8f),13,"資料照合用・豊洲大橋から見た市場"));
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
            ToyosuTerrace.StairPhoto(out var stairEye,out var stairFocus);
            Capture(cam,target,stairEye,stairFocus,64,"小階段の正面と蹴込みの足元灯");
            Capture(cam,target,new Vector3(-16f,11.5f,10),new Vector3(3,3,-11),66,"段床と広場");
            Capture(cam,target,new Vector3(-5.65f,3.58f,10.65f),new Vector3(-9.34f,2.73f,13.35f),66,"海側の柵の上桟と足元");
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
            Capture(cam,target,panelEye,panel.position,43,"上段西側の柵の上映操作盤");
            var firePlate=GameObject.Find(ToyosuShowPanel.FireRailName).transform;
            Capture(cam,target,firePlate.position-firePlate.forward*1.62f+Vector3.up*.67f,firePlate.position,43,"斜め柵の花火スイッチ");
            var plaque=GameObject.Find("制作資料の銘板").transform;
            var plaqueEye=plaque.position-plaque.forward*.65f+Vector3.up*1.55f;
            Capture(cam,target,plaqueEye,plaque.position,40,"階段上部の床にある制作資料");
            var entry=GameObject.Find(ToyosuShowPanel.InputRailName).transform;
            var boardsCenter=(panel.position+entry.position)*.5f;
            Capture(cam,target,boardsCenter-panel.forward*3.35f+Vector3.up*.82f,boardsCenter,47,"西側の柵の再生とプレイリスト");
            var tent=ToyosuTentRoom.Get(0);
            var room=tent.Root;
            var inside=room.TransformPoint(new Vector3(-3.2f,1.3f,1.5f));
            var rooms=Object.FindObjectOfType<ToyosuTentRooms>();
            try
            {
                rooms.DisplayRoom(0,true,false);
                Capture(cam,target,room.TransformPoint(new Vector3(-2.1f,1.43f,-3.4f)),tent.Controls.position,69,"談話室の室内");
                rooms.DisplayRoom(0,true,true);
                Capture(cam,target,inside,inside-room.forward*12f+room.right*.8f,72,"テントの室内から見た東京湾");
            }
            finally {rooms.DisplayRoom(0,false,false);}
            Capture(cam,target,room.TransformPoint(new Vector3(-5f,3.9f,-12f)),ToyosuTentRoom.Get(1).Root.position+Vector3.up*1.2f,66,"海側から見た二つのテント");
            for(int i=0;i<2;i++)
            {
                var entrance=ToyosuTentRoom.Get(i).Root;
                Capture(cam,target,entrance.TransformPoint(new Vector3(-2.15f,1.48f,-7.2f)),
                    entrance.TransformPoint(new Vector3(1.05f,.02f,-4.1f)),60,$"テント{i+1}の入口と舗装");
            }
            var sparklers=GameObject.Find(ToyosuShowPanel.SparklerRailName).transform;
            ToyosuParkPickups.PreviewSparks(sparklers,(from,to)=>Capture(cam,target,from,to,52,"金色に広がるススキ花火"));
            Capture(cam,target,firePlate.position-firePlate.forward*6.9f+Vector3.up*1.25f,firePlate.position,46,"南西の柵の花火とＶペン");
            var quay=ToyosuTentRoom.Origin+ToyosuTentRoom.Along*40f+ToyosuTentRoom.Inland*5f+Vector3.up*3.60f;
            Capture(cam,target,quay,quay-ToyosuTentRoom.Along*105f+ToyosuTentRoom.Inland*4f,62,"台場側の端から見た遊歩道");
            var wingAlong=new Vector3(.635f,0,-.773f);var wingInland=new Vector3(.773f,0,.635f);
            var wingOrigin=new Vector3(7.5f,0,-37.5f);
            Capture(cam,target,wingOrigin+wingAlong*8.55f-wingInland*1.35f+Vector3.up*3.66f,
                wingOrigin+wingAlong*16.1f+wingInland*1.8f+Vector3.up*3.10f,67,"坂道の下の開口と折返し");
            Capture(cam,target,wingOrigin+wingAlong*8.35f+wingInland*9.25f+Vector3.up*7.06f,
                wingOrigin+wingAlong*16.3f+wingInland*5.4f+Vector3.up*4.60f,65,"坂道の上の開口と園路");
            var lowWalk=new Vector3(7.5f,0,-37.5f)+wingAlong*15f+wingInland*2.8f+Vector3.up*3.62f;
            Capture(cam,target,lowWalk,lowWalk+wingInland*5.8f-wingAlong*4.1f+Vector3.up*.42f,76,"テント南西の園路から見た階段と擁壁");
            var guardEye=ToyosuTentRoom.Origin+ToyosuTentRoom.Along*(375.35f-1.32f)+ToyosuTentRoom.Inland*5.7f+Vector3.up*3.58f;
            Capture(cam,target,guardEye,guardEye+ToyosuTentRoom.Along*5f+ToyosuTentRoom.Inland*2.1f-Vector3.up*.36f,72,"富士見橋手前の通行端");
            CaptureMarket(cam,target);
            var upperWalk=new Vector3(9,6.94f,-6);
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
                sea.sharedMaterial=smooth;
                smooth.SetFloat("_WaveTime",13);
                var shoreEye=new Vector3(2.6f,5.48f,-16);
                var waves=new Vector3(-36f,.04f,-9f);
                Capture(cam,target,shoreEye,waves,11,"護岸の白波");
                smooth.SetFloat("_FoamStrength",0);
                Capture(cam,target,shoreEye,waves,11,"同じ波頭の泡なし比較","Logs");
                smooth.SetFloat("_WaveStrength",0);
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
    internal static void Capture(Camera cam,RenderTexture target,Vector3 from,Vector3 to,float fov,string name,string directory="Build")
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

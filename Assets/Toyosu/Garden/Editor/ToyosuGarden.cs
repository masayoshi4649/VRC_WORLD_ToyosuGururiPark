using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>ワールドのシーンから実測園内環境を組み込むための入口です。</summary>
public static class ToyosuGarden
{
    internal const string UpperWalkway="先端の上段園路に続く実測の芝面";
    const string AssetPath = "Assets/Toyosu/Garden/園内の測量模型.toyosugarden";

    /// <summary>
    /// 芝法面・石段・植樹ますの描画メッシュを、同じ位置に歩行面を作るために取得します。
    /// 引数はありません。返り値は園内の接地する材質のメッシュ一覧（IEnumerable&lt;MeshFilter&gt;）です。
    /// </summary>
    internal static IEnumerable<MeshFilter> WalkingSurfaces()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath);
        if (prefab == null) throw new FileNotFoundException("園内の測量模型が読み込まれていません。", AssetPath);
        foreach (var surface in prefab.GetComponentsInChildren<MeshFilter>())
        {
            if (surface.name == "法面と広場の芝" || surface.name == "翼端の一般階段・スロープ・縁石" ||
                surface.name == "植えます・枝・調度") yield return surface;
        }
    }

    /// <summary>
    /// 園内の結合メッシュから歩ける一般階段とスロープ・植ます縁を選び、施設の梁と屋根を分離します。
    /// 引数は部材名（string）、三角形の三隅（Vector3）です。返り値は歩行面に含む場合true（bool）です。
    /// </summary>
    internal static bool Supports(string name,Vector3 a,Vector3 b,Vector3 c)
    {
        if(name=="植えます・枝・調度")
            return Mathf.Abs(a.y-5.516f)<.002f && Mathf.Abs(b.y-5.516f)<.002f && Mathf.Abs(c.y-5.516f)<.002f;
        if(name!="翼端の一般階段・スロープ・縁石") return true;
        var center=(a+b+c)/3f;
        if(center.y>=5.9f)return false;
        var south=center-new Vector3(7.5f,0,-37.5f);var north=center-new Vector3(12.8f,0,19.7f);
        return OnWing(south.x*.635f-south.z*.773f,south.x*.773f+south.z*.635f) ||
            OnWing(north.x*.77f+north.z*.638f,north.x*.638f-north.z*.77f);
    }

    /// <summary>
    /// 測量点から判明した翼端の階段帯の内側かを判定します。
    /// 引数は翼に沿う距離・奥行き（float）です。返り値は範囲内のときtrue（bool）です。
    /// </summary>
    static bool OnWing(float along,float inland)
    {
        return along>=-2f && along<=84f && inland>=-1f && inland<=9f;
    }

    // ----------------------------------------

    /// <summary>
    /// 園内の測量模型と写真から復元した園灯を指定の親の直下に配置します。
    /// 引数はワールドの親（Transform）です。
    /// 返り値はありません。
    /// </summary>
    public static void Build(Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath);
        if (prefab == null) throw new FileNotFoundException("園内の測量模型が読み込まれていません。", AssetPath);
        var garden=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
        var structure=garden.transform.Find("翼端の一般階段・スロープ・縁石").GetComponent<MeshFilter>();
        var measured=new ToyosuMesh();var source=structure.sharedMesh;
        var points=source.vertices;var faces=source.triangles;
        for(int i=0;i<faces.Length;i+=3)
        {
            var a=points[faces[i]];var b=points[faces[i+1]];var c=points[faces[i+2]];
            if(Mathf.Max(a.y,Mathf.Max(b.y,c.y))<5.8f || ToyosuTerrace.Clearance(a)<0 ||
                ToyosuTerrace.Clearance(b)<0 || ToyosuTerrace.Clearance(c)<0)continue;
            measured.Quad(a,b,c,c,Vector3.Cross(b-a,c-a));
        }
        measured.Save(parent,"赤枠内にあるキャビン外装の当たり",null,true);
        var extension=AssetDatabase.LoadAssetAtPath<GameObject>(ToyosuShoreImporter.Source);
        if(!extension) throw new FileNotFoundException("南東の護岸と園路を読み込めません。",ToyosuShoreImporter.Source);
        var southern=(GameObject)PrefabUtility.InstantiatePrefab(extension,parent);
        JoinUpperGarden(garden,southern);
        ToyosuTentRoom.Build(parent);
    }

    /// <summary>
    /// 背なしベンチのある先端上段で、南東地盤にまたがる芝と道に同一の測量色・芝生分布を使います。
    /// 引数は園内の測量模型と南東地盤の実体（GameObject）。返り値はありません（void）。
    /// </summary>
    static void JoinUpperGarden(GameObject garden,GameObject southern)
    {
        var native=garden.transform.Find("園路と背後の施設").GetComponent<MeshRenderer>().sharedMaterial;
        var filter=southern.transform.Find(ToyosuShoreImporter.Ground).GetComponent<MeshFilter>();
        var terrain=filter.sharedMesh;
        var indices=terrain.triangles;var vertices=terrain.vertices;
        var remaining=new List<int>();var gardenFaces=new List<int>();
        for(int i=0;i<indices.Length;i+=3)
        {
            var p=(vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3f-ToyosuTentRoom.Origin;
            // 赤枠の先端と南東の測量帯の重なり。談話室とテント前は別の舗装範囲です。
            bool upper=Vector3.Dot(p,ToyosuTentRoom.Along)<18.0f && Vector3.Dot(p,ToyosuTentRoom.Inland)>43.5f;
            var target=upper ? gardenFaces : remaining;
            target.Add(indices[i]);target.Add(indices[i+1]);target.Add(indices[i+2]);
        }
        if(gardenFaces.Count==0 || remaining.Count==0)throw new InvalidDataException("上段ベンチ脇の地表の取合いがありません。");
        var coast=Object.Instantiate(terrain);
        coast.SetTriangles(remaining,0);
        filter.sharedMesh=ToyosuWorld.Store(coast,"先端広場を分けた南東護岸の描画面");
        // どちらも元の地盤と同じ頂点で張るため、ベンチの接地高と歩行面は同一です。
        var panel=new Mesh();
        var mapped=new Dictionary<int,int>();
        var partVertices=new List<Vector3>();var normals=new List<Vector3>();var uv=new List<Vector2>();
        var colors=new List<Color32>();
        var sourceNormals=terrain.normals;
        for(int i=0;i<gardenFaces.Count;i++)
        {
            int source=gardenFaces[i];
            if(!mapped.TryGetValue(source,out int index))
            {
                index=partVertices.Count;mapped.Add(source,index);
                var p=vertices[source];
                partVertices.Add(p);normals.Add(sourceNormals[source]);colors.Add(new Color32(255,255,255,255));
                uv.Add(new Vector2((p.x+20f)/155f,(p.z+110f)/190f));
            }
            gardenFaces[i]=index;
        }
        panel.SetVertices(partVertices);panel.SetNormals(normals);panel.SetUVs(0,uv);panel.SetColors(colors);
        panel.SetTriangles(gardenFaces,0);
        var join=new GameObject(UpperWalkway);
        join.transform.SetParent(filter.transform.parent,false);
        join.AddComponent<MeshFilter>().sharedMesh=ToyosuWorld.Store(panel,"先端の芝と園路をつなぐ地表");
        join.AddComponent<MeshRenderer>().sharedMaterial=native;
    }
}

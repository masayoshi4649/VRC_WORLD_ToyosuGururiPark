using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>ワールドのシーンから実測園内環境を組み込むための入口です。</summary>
public static class ToyosuGarden
{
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
        PrefabUtility.InstantiatePrefab(extension,parent);
        ToyosuTentRoom.Build(parent);
    }
}

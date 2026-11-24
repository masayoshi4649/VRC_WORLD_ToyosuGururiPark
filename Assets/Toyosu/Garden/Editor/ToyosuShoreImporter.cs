using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>南東護岸の地盤点と表層点を分け、広場と地物の実測メッシュを読み込みます。</summary>
[ScriptedImporter(3,"toyosushore")]
public sealed class ToyosuShoreImporter : ScriptedImporter
{
    internal const string Source = "Assets/Toyosu/Garden/南東護岸の実測.toyosushore";
    internal const string Ground = "南東護岸の地表";
    const string Photo = "Assets/Toyosu/Garden/南東護岸の地表色.jpg";
    const string Paving = "Assets/Toyosu/仕上げ/石の骨材.png";
    const string Grass = "Assets/Toyosu/Garden/園路の芝.jpg";
    const string ShaderAsset = "Assets/Toyosu/Garden/南東護岸の地表.shader";

    /// <summary>
    /// 値の範囲と並びを検証して地盤・樹冠・施設の地物を登録します。
    /// 引数はインポート先（AssetImportContext）です。返り値はありません。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        context.DependsOnArtifact(ShaderAsset);context.DependsOnArtifact(Photo);context.DependsOnArtifact(Grass);context.DependsOnArtifact(Paving);
        var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderAsset);
        var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Photo);
        if(!shader || !texture)throw new InvalidDataException("南東護岸の描画材を読み込めません。");
        var root=new GameObject("東京都点群から復元した南東護岸");
        using(var reader=new BinaryReader(File.OpenRead(context.assetPath)))
        {
            if(reader.ReadUInt32()!=0x31535954)throw new InvalidDataException("南東護岸の地形形式が異なります。");
            for(int i=0;i<2;i++)
            {
                var mesh=Read(reader,i!=0);
                var mat=new Material(shader){name=mesh.name,mainTexture=texture};
                mat.SetTexture("_Paving",AssetDatabase.LoadAssetAtPath<Texture2D>(Paving));
                mat.SetTexture("_Grass",AssetDatabase.LoadAssetAtPath<Texture2D>(Grass));mat.SetFloat("_Ground",i==0?1f:0f);
                var obj=new GameObject(mesh.name);obj.transform.SetParent(root.transform,false);
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=obj.AddComponent<MeshRenderer>();renderer.sharedMaterial=mat;renderer.shadowCastingMode=ShadowCastingMode.Off;
                context.AddObjectToAsset("地物"+i,mesh);context.AddObjectToAsset("表面"+i,mat);
            }
            if(reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException("南東護岸の地形に未読のデータがあります。");
        }
        context.AddObjectToAsset("測量帯",root);context.SetMainObject(root);
    }

    /// <summary>
    /// 測量の頂点・RGB・三角形を読み、実地の縦横比で撮影色を投影します。
    /// 引数は読み手（BinaryReader）、表層色を持つか（bool）。返り値は描画メッシュ（Mesh）です。
    /// </summary>
    static Mesh Read(BinaryReader reader,bool surface)
    {
        int n=reader.ReadInt32(),m=reader.ReadInt32();
        if(n<=0 || m<3 || m%3!=0 || n>2000000 || m>9000000)throw new InvalidDataException("南東護岸の頂点数が不正です。");
        var vertices=new Vector3[n];var indices=new int[m];var colors=new Color32[n];var uv=new Vector2[n];
        for(int i=0;i<n;i++)
        {
            vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
            var rel=vertices[i]-ToyosuTentRoom.Origin;
            uv[i]=new Vector2((Vector3.Dot(rel,ToyosuTentRoom.Along)+1f)/377.35f,(Vector3.Dot(rel,ToyosuTentRoom.Inland)+1f)/62.45f);
        }
        for(int i=0;i<n;i++) colors[i]=surface?new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),255):new Color32(255,255,255,255);
        for(int i=0;i<m;i++)indices[i]=reader.ReadInt32();
        var mesh=new Mesh {name=surface?"南東の施設と樹冠":Ground,indexFormat=n>65535?IndexFormat.UInt32:IndexFormat.UInt16,
            vertices=vertices,colors32=colors,uv=uv,triangles=indices};mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }

    /// <summary>
    /// シーン生成時に、同じ地盤の頂点を歩ける床にも使用するため取得します。
    /// 引数はありません。返り値は共通地盤のメッシュ（Mesh）です。
    /// </summary>
    internal static Mesh FloorMesh()
    {
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        if(!prefab)throw new InvalidDataException("南東護岸の測量結果が読み込まれていません。");
        return prefab.transform.Find(Ground).GetComponent<MeshFilter>().sharedMesh;
    }
}

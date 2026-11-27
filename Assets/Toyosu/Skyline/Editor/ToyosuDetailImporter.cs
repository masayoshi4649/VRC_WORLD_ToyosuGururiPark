using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// PLATEAU の地物別夜景を写真の外装ＵＶ・元の三角形と共に取り込みます。
/// </summary>
[ScriptedImporter(2, "toyosudetail")]
public sealed class ToyosuDetailImporter : ScriptedImporter
{
    private const string ShaderPath = "Assets/Toyosu/Skyline/地物別の夜景.shader";
    private const string HaloPath = "Assets/Toyosu/Garden/園灯の光芒.shader";

    /// <summary>
    /// 地物別の材質を共有し、描画範囲を建物ごとに分離した静的オブジェクトを登録します。
    /// 引数 context（AssetImportContext 型）は登録先です。返り値は void 型です。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        context.DependsOnSourceAsset(ShaderPath);
        context.DependsOnSourceAsset(HaloPath);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        var root = new GameObject("実外装の市場と住宅、豊洲大橋、東京スカイツリー");
        using (var stream = new GZipStream(File.OpenRead(context.assetPath), CompressionMode.Decompress))
        using (var reader = new BinaryReader(new BufferedStream(stream)))
        {
            if (reader.ReadUInt32() != 0x31445954) throw new InvalidDataException("地物別模型の形式が一致しません。");
            int textureCount = reader.ReadInt32();
            int groups = reader.ReadInt32();
            var materials = new List<Material>();
            for (int i = -1; i < textureCount; i++)
            {
                var material = new Material(shader) { name = i < 0 ? "橋・鉄塔と無写真面" : "測量外装 " + i };
                if (i >= 0)
                {
                    string path = Path.GetDirectoryName(context.assetPath).Replace('\\', '/') + "/外装" + i + ".png";
                    context.DependsOnSourceAsset(path);
                    material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    if (!material.mainTexture) throw new InvalidDataException("測量外装を読み込めません。" + path);
                    material.SetFloat("_Textured", 1f);
                }
                materials.Add(material);
                context.AddObjectToAsset("material" + (i+1), material);
            }
            var halo = new Material(AssetDatabase.LoadAssetAtPath<Shader>(HaloPath)) { name = "市場遊歩道の園灯の光芒" };
            context.AddObjectToAsset("quayHalo", halo);
            for (int index = 0; index < groups; index++) ReadGroup(context, root.transform, reader, materials, halo, index);
        }
        context.AddObjectToAsset("root", root);
        context.SetMainObject(root);
    }

    // ----------------------------------------

    /// <summary>
    /// 元の外装座標・位置・法線と実寸の局所座標を保持したメッシュを作成します。
    /// 引数 context（AssetImportContext 型）は登録先、root（Transform 型）は親、reader（BinaryReader 型）は原形状、
    /// materials（List&lt;Material&gt; 型）は材質列、halo（Material 型）は園灯の光芒、index（int 型）は区画の番号です。返り値は void 型です。
    /// </summary>
    private static void ReadGroup(AssetImportContext context, Transform root, BinaryReader reader,
        List<Material> materials, Material halo, int index)
    {
        int image = reader.ReadInt32();
        byte kind = reader.ReadByte();
        int count = checked(reader.ReadInt32()*3);
        var positions = new Vector3[count];
        var normal = new Vector3[count];
        var uv = new Vector2[count];
        var facade = new Vector2[count];
        var color = new Color32[count];
        var indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            indices[i] = i;
            color[i] = new Color32(kind, 0, 0, 255);
        }
        if (image >= 0)
            for (int i = 0; i < count; i++)
                uv[i] = new Vector2(reader.ReadUInt16()/65535f, 1f-reader.ReadUInt16()/65535f);
        if (kind == 2 && ReplacedPierWall(positions)) return;
        if (kind == 20)
        {
            Vector2[] corners = { Vector2.zero, Vector2.right, Vector2.one, Vector2.zero, Vector2.one, Vector2.up };
            for (int i = 0; i < count; i++) uv[i] = corners[i % 6];
        }
        for (int i = 0; i < count; i += 3)
        {
            Vector3 n = Vector3.Cross(positions[i+1]-positions[i], positions[i+2]-positions[i]).normalized;
            float angle = Mathf.Round(Mathf.Atan2(n.x, n.z)*180/Mathf.PI)*Mathf.PI/180;
            for (int j = i; j < i+3; j++)
            {
                normal[j] = n;
                facade[j] = new Vector2(positions[j].x*Mathf.Cos(angle)-positions[j].z*Mathf.Sin(angle), positions[j].y);
            }
        }
        string title = kind == 2 ? "市場と供給処理施設" : kind == 3 ? "有明・晴海・豊洲の高層住宅" :
            kind == 4 ? "湾岸の業務・商業施設" : kind == 5 ? "東京スカイツリー" :
            kind <= 9 ? "豊洲大橋" : kind <= 13 ? "豊洲市場・海側外壁" : kind == 16 ? "高層住宅の各階外縁" :
            kind == 21 ? "市場正面の供給処理施設" : kind == 22 ? "市場前面の小施設" :
            kind >= 18 ? "市場正面の庇と護岸の白色灯" : "高層住宅の屋上灯";
        var mesh = new Mesh { name = title + " " + index, indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = positions;
        mesh.normals = normal;
        mesh.uv = uv;
        mesh.uv2 = facade;
        mesh.colors32 = color;
        mesh.triangles = indices;
        mesh.UploadMeshData(true);
        context.AddObjectToAsset("mesh" + index, mesh);
        var item = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
        item.transform.SetParent(root, false);
        item.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = item.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = kind == 20 ? halo : materials[image+1];
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.lightProbeUsage = LightProbeUsage.Off;
    }
    // ----------------------------------------

    /// <summary>
    /// 下段園路を塞いでいた市場桟橋の旧簡略壁を、輪郭と下端・天端の実座標で識別します。
    /// 引数は都市模型の一部材の世界座標（Vector3[]）です。返り値は現地断面に置き換える部材か（bool）です。
    /// </summary>
    private static bool ReplacedPierWall(Vector3[] points)
    {
        var axis = new Vector2(103.05f,85.4f).normalized;
        var normal = new Vector2(axis.y,-axis.x);
        bool bottom=false, top=false;
        foreach (var p in points)
        {
            var relative=new Vector2(p.x+9.35f,p.z-13.55f);
            float s=Vector2.Dot(relative,axis),d=Vector2.Dot(relative,normal);
            if(s<271.3f || s>276.9f || d< -3.2f || d>11.5f || p.y<-.1f || p.y>6.42f)return false;
            bottom|=p.y<.2f;
            top|=p.y>6f;
        }
        return top && bottom;
    }
}


/// <summary>
/// 公開航空写真から切り出した大判の外装は、遠景の縮小にも対応する解像度で取り込みます。
/// </summary>
internal sealed class ToyosuDetailTextureImporter : AssetPostprocessor
{
    /// <summary>
    /// 地物外装に限り、4096画素を上限とし、遠方の屋根や水平目地のちらつきを抑えます。
    /// 引数はありません。返り値は void 型です。
    /// </summary>
    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith("Assets/Toyosu/Skyline/地物の外装/外装", StringComparison.Ordinal)) return;
        var texture = (TextureImporter)assetImporter;
        texture.maxTextureSize = 4096;
        texture.mipmapEnabled = true;
        // アルファは撮影当時の陰影から抽出した開口の面積率。遠景の縮小でも保存する。
        texture.alphaSource = TextureImporterAlphaSource.FromInput;
        texture.alphaIsTransparency = false;
        texture.sRGBTexture = true;
        texture.anisoLevel = 2;
        texture.filterMode = FilterMode.Trilinear;
        texture.wrapMode = TextureWrapMode.Clamp;
    }
}


using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 豊洲の建築の写真面、現地で採寸したドックのトラス、建物の外縁を読み込みます。
/// </summary>
[ScriptedImporter(2, "toyosuport")]
public sealed class ToyosuPortImporter : ScriptedImporter
{
    internal const string Folder = "Assets/Toyosu/Skyline/豊洲の街並み/";
    internal const string Model = Folder + "豊洲のドックと建築.toyosuport";
    internal const string RootName = "豊洲の造船ドック・商業街区と市場";
    internal const string EastName = "豊洲大橋から新豊洲へ続く沿岸の建物";
    internal const string EastModel = Folder + EastName + ".toyosuport";
    private const string PhotoShader = "Assets/Toyosu/Skyline/地物別の夜景.shader";
    private const string FittingShader = "Assets/Toyosu/Skyline/ドックの鋼材と市場の屋根.shader";

    /// <summary>
    /// 圧縮模型を建物ごとの描画領域に分け、写真の実ＵＶと金物の灯色を再現します。
    /// 引数 context（AssetImportContext型）はインポート先。返り値はありません（void）。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        context.DependsOnSourceAsset(PhotoShader);
        context.DependsOnSourceAsset(FittingShader);
        Shader photo = AssetDatabase.LoadAssetAtPath<Shader>(PhotoShader);
        Shader metal = AssetDatabase.LoadAssetAtPath<Shader>(FittingShader);
        if (photo == null || metal == null) throw new InvalidDataException("豊洲の建築用の材質を読み込めません。");
        var root = new GameObject(context.assetPath == Model ? RootName : Path.GetFileNameWithoutExtension(context.assetPath));
        var materials = new Dictionary<string, Material>();
        using (var input = new GZipStream(File.OpenRead(context.assetPath), CompressionMode.Decompress))
        using (var reader = new BinaryReader(new BufferedStream(input)))
        {
            if (reader.ReadUInt32() != 0x31505954) throw new InvalidDataException("豊洲の建築模型の形式が異なります。");
            int groups = reader.ReadInt32();
            for (int group = 0; group < groups; group++)
            {
                string label = ReadName(reader);
                string texture = ReadName(reader);
                int kind = reader.ReadByte();
                string key = kind + "_" + texture;
                if (!materials.TryGetValue(key, out Material material))
                {
                    bool facade = kind == 3 || kind == 4 || (kind >= 23 && kind <= 29);
                    Shader surface = kind == 9 ? Shader.Find("Sprites/Default") : facade ? photo : metal;
                    if (!surface) throw new InvalidDataException("市場の歩廊に使うガラス材質を読み込めません。");
                    material = new Material(surface) { name = texture.Length > 0 ? texture :
                        kind == 1 ? "クレーンの演色照明" : kind == 2 ? "建物の縁を照らす灯" : "ドックと市場の外装材" };
                    if (texture.Length > 0)
                    {
                        string path = Folder + texture + (kind == 5 || kind == 6 || (kind >= 24 && kind <= 29) ? ".jpg" : ".png");
                        context.DependsOnSourceAsset(path);
                        material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                        if (!material.mainTexture) throw new InvalidDataException("建築物の測量写真がありません。" + path);
                    }
                    if (kind == 9)
                    {
                        material.name = "市場の歩廊の透けるガラス";
                        material.SetColor("_Color", new Color(.32f,.47f,.49f,.22f));
                    }
                    else if (facade) material.SetFloat("_Textured", 1f);
                    else material.SetFloat("_Mode", kind);
                    context.AddObjectToAsset("material-" + key, material);
                    materials.Add(key, material);
                }
                ReadMesh(reader, context, root.transform, material, label, texture.Length > 0, kind, group);
            }
        }
        context.AddObjectToAsset("root", root);
        context.SetMainObject(root);
    }

    // ----------------------------------------

    /// <summary>
    /// ＵＴＦ８の長さ付き地物名を復元します。
    /// 引数 reader（BinaryReader型）は入力。返り値（string型）は模型中の名称です。
    /// </summary>
    private static string ReadName(BinaryReader reader)
    {
        int length = reader.ReadUInt16();
        return Encoding.UTF8.GetString(reader.ReadBytes(length));
    }

    /// <summary>
    /// 実寸メッシュの面法線、採寸した断面の色、航空写真の貼付座標を登録します。
    /// 引数 reader（BinaryReader型）は入力、context（AssetImportContext型）は登録先、parent（Transform型）は親、
    /// material（Material型）は材質、label（string型）は名称、textured（bool型）は写真の有無、kind・group（int型）は種別と順番です。
    /// 返り値はありません（void）。
    /// </summary>
    private static void ReadMesh(BinaryReader reader, AssetImportContext context, Transform parent, Material material,
        string label, bool textured, int kind, int group)
    {
        int count = reader.ReadInt32();
        if (count < 3 || count % 3 != 0 || count > 3000000)
            throw new InvalidDataException("建築模型の三角形数が不正です。" + label);
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var colors = new Color32[count];
        var indices = new int[count];
        var uv = textured ? new Vector2[count] : null;
        var facade = kind == 3 || kind == 4 || (kind >= 23 && kind <= 29) ? new Vector2[count] : null;
        for (int i = 0; i < count; i++)
            positions[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        if (textured)
            for (int i = 0; i < count; i++)
                uv[i] = new Vector2(reader.ReadUInt16()/65535f, 1f-reader.ReadUInt16()/65535f);
        for (int i = 0; i < count; i += 3)
        {
            Vector3 normal = Vector3.Cross(positions[i + 1] - positions[i], positions[i + 2] - positions[i]).normalized;
            Vector2 tangent = new Vector2(normal.z, -normal.x).normalized;
            Color32 color = textured ? new Color32((byte)kind, 0, 0, 255) :
                new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
            for (int j = i; j < i + 3; j++)
            {
                colors[j] = color;
                normals[j] = normal;
                indices[j] = j;
                if (facade != null)
                    facade[j] = new Vector2(positions[j].x * tangent.x + positions[j].z * tangent.y, positions[j].y);
            }
        }
        var mesh = new Mesh { name = label, indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = positions;
        mesh.normals = normals;
        mesh.colors32 = colors;
        if (uv != null) mesh.uv = uv;
        if (facade != null) mesh.uv2 = facade;
        mesh.triangles = indices;
        bool solid = (kind >= 24 && kind <= 28) || label.StartsWith("沿岸の足場・");
        mesh.UploadMeshData(!solid);
        context.AddObjectToAsset("group-" + group, mesh);
        var item = new GameObject(label, typeof(MeshFilter), typeof(MeshRenderer));
        item.transform.SetParent(parent, false);
        item.GetComponent<MeshFilter>().sharedMesh = mesh;
        // 園路側へ出入りできる新豊洲の実寸の壁・屋根とプレイヤーの衝突面を一致させます。
        if (solid) item.AddComponent<MeshCollider>().sharedMesh = mesh;
        MeshRenderer renderer = item.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }
}

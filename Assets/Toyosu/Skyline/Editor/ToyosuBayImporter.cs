using System;
using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 公開都市データを量子化した区画から静的な東京湾の表示モデルを取り込みます。
/// </summary>
[ScriptedImporter(5, "toyosubay")]
public sealed class ToyosuBayImporter : ScriptedImporter
{
    private const string ShaderPath = "Assets/Toyosu/Skyline/湾岸の夜景.shader";
    private const string AtlasPath = "Assets/Toyosu/Skyline/窓と外装.png";
    private const string ShorePath = "Assets/Toyosu/Skyline/市場正面の護岸.jpg";
    private const string ParkPath = "Assets/Toyosu/Skyline/北東護岸の地盤範囲.png";
    private const string DockPath = "Assets/Toyosu/Skyline/ドック広場の地盤範囲.png";

    /// <summary>
    /// 都市模型の全区画と共有材質を、シーンから参照可能なメッシュとして登録します。
    /// 引数 context（AssetImportContext 型）はインポート対象です。
    /// 返り値は void 型です。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        context.DependsOnSourceAsset(ShaderPath);
        context.DependsOnSourceAsset(AtlasPath);
        context.DependsOnSourceAsset(ShorePath);
        context.DependsOnArtifact(ParkPath);
        context.DependsOnArtifact(DockPath);
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        Texture2D atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
        if (shader == null || atlas == null)
            throw new InvalidDataException("湾岸の夜景シェーダーまたは外装テクスチャを読み込めません。");

        var material = new Material(shader) { name = "対岸の外装と橋梁灯" };
        material.SetTexture("_MainTex", atlas);
        material.SetTexture("_MarketShore", AssetDatabase.LoadAssetAtPath<Texture2D>(ShorePath));
        material.SetTexture("_ParkGround", AssetDatabase.LoadAssetAtPath<Texture2D>(ParkPath));
        var dockGround = AssetDatabase.LoadAssetAtPath<Texture2D>(DockPath);
        if (!dockGround) throw new InvalidDataException("ドック広場に重なる旧地形を切り取る実測マスクがありません。");
        material.SetTexture("_DockGround", dockGround);
        material.SetTexture("_PhotoCoverage", BuildCoverage(context));
        context.AddObjectToAsset("night", material);
        var root = new GameObject("東京湾の地形・建物・橋梁");
        using (var file = File.OpenRead(context.assetPath))
        using (var compressed = new GZipStream(file, CompressionMode.Decompress))
        using (var reader = new BinaryReader(new BufferedStream(compressed)))
        {
            if (reader.ReadUInt32() != 0x32425954)
                throw new InvalidDataException("都市模型の形式が一致しません。");
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
                ReadDistrict(reader, context, root.transform, material, index);
        }
        context.AddObjectToAsset("model", root);
        context.SetMainObject(root);
    }

    // ----------------------------------------

    /// <summary>
    /// 現地写真4枚の各経度の最大アルファ値をまとめ、空や塔上端まで有効な方位マスクを作ります。
    /// 引数 context（AssetImportContext 型）は写真データの依存関係と生成物を登録する先です。
    /// 返り値は Texture2D 型の真北始まり・時計回りの1次元マスクです。
    /// </summary>
    private static Texture2D BuildCoverage(AssetImportContext context)
    {
        const int columns = 512;
        var opacity = new byte[4 * columns];
        for (int sector = 0; sector < 4; sector++)
        {
            string path = "Assets/Toyosu/Textures/対岸の夜景" + sector + ".png";
            context.DependsOnSourceAsset(path);
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                if (!source.LoadImage(File.ReadAllBytes(path)))
                    throw new InvalidDataException("対岸写真の有効範囲を読み取れません。" + path);
                Color32[] pixels = source.GetPixels32();
                for (int x = 0; x < source.width; x++)
                {
                    int target = sector * columns + x * columns / source.width;
                    for (int y = 0; y < source.height && opacity[target] < 255; y++)
                    {
                        byte alpha = pixels[y * source.width + x].a;
                        if (alpha > opacity[target]) opacity[target] = alpha;
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
        }
        var coverage = new Texture2D(opacity.Length, 1, TextureFormat.R8, false, true)
        {
            name = "対岸の実写が覆う方位", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
        };
        coverage.SetPixelData(opacity, 0);
        coverage.Apply(false, true);
        context.AddObjectToAsset("coverage", coverage);
        return coverage;
    }

    // ----------------------------------------

    /// <summary>
    /// 区画原点と三角形を展開し、屋根・外装・橋梁に対応する表示属性を設定します。
    /// 引数 reader（BinaryReader 型）は入力、context（AssetImportContext 型）は登録先です。
    /// 引数 root（Transform 型）は親、material（Material 型）は材質、index（int 型）は区画番号です。
    /// 返り値は void 型です。
    /// </summary>
    private static void ReadDistrict(BinaryReader reader, AssetImportContext context, Transform root,
        Material material, int index)
    {
        var center = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        int faces = reader.ReadInt32();
        int count = checked(faces * 3);
        var vertices = new Vector3[count];
        var normals = new Vector3[count];
        var colors = new Color32[count];
        var uvs = new Vector2[count];
        var indices = new int[count];
        for (int i = 0; i < count; i++)
        {
            vertices[i] = new Vector3(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()) / 30f;
            indices[i] = i;
        }
        var oldShed=new Bounds(new Vector3(34.191f,7.459f,-40.599f),new Vector3(2.82f,2.82f,2.36f));
        for (int i = 0; i < count; i += 3)
        {
            byte kind = reader.ReadByte();
            // 点群から作り直したテント2を横切る旧小屋の孤立した壁三面だけを除く。
            if (index==59 && kind==0 && oldShed.Contains(vertices[i]+center) &&
                oldShed.Contains(vertices[i+1]+center) && oldShed.Contains(vertices[i+2]+center))
                indices[i+1]=indices[i+2]=indices[i];
            Vector3 normal = Vector3.Cross(vertices[i + 1] - vertices[i], vertices[i + 2] - vertices[i]).normalized;
            // 隣り合うほぼ垂直な外壁の窓目地を合わせるため、壁面方位を約2度単位に丸めます。
            float angle = Mathf.Round(Mathf.Atan2(normal.x, normal.z) * 90f / Mathf.PI) * Mathf.PI / 90f;
            var tangent = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
            for (int j = i; j < i + 3; j++)
            {
                Vector3 world = vertices[j] + center;
                normals[j] = normal;
                colors[j] = new Color32(kind, 0, 0, 255);
                uvs[j] = new Vector2((world.x * tangent.x + world.z * tangent.y) / (39 + kind % 4 * 3),
                    world.y / (50 + kind % 3 * 3));
            }
        }

        var mesh = new Mesh { name = "湾岸街区 " + index, indexFormat = count > 65535 ?
            IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.colors32 = colors;
        mesh.uv = uvs;
        mesh.triangles = indices;
        mesh.UploadMeshData(true);
        context.AddObjectToAsset("district-" + index, mesh);
        var district = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
        district.transform.SetParent(root, false);
        district.transform.localPosition = center;
        district.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = district.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }
}

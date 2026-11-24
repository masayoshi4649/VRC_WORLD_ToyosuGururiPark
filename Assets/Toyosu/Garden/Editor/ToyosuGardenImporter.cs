using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>東京都の航空レーザー測量から抽出した園路、植栽、照明を保存するインポーターです。</summary>
[ScriptedImporter(3, "toyosugarden")]
internal sealed class ToyosuGardenImporter : ScriptedImporter
{
    const string DirectoryPath = "Assets/Toyosu/Garden/";
    const string ShaderPath = DirectoryPath + "園内の測量色.shader";
    const string GlowPath = DirectoryPath + "園灯の光芒.shader";
    const string TexturePath = DirectoryPath + "園路の測量色.jpg";

    const string FoliageShaderPath = DirectoryPath + "小枝の葉.shader";
    const string GlassShaderPath = DirectoryPath + "キャビンの夜の窓.shader";
    const string GrassPath = DirectoryPath + "園路の芝.jpg";
    const string GrassMaskPath = DirectoryPath + "園内の芝生分布.png";

    static readonly string[] Names =
    {
        "園路と背後の施設", "植えます・枝・調度", "手すり・灯柱・点状ブロック", "乳白色の照明カバー",
        "法面と広場の芝", "階段脇の刈り込み", "翼端の一般階段・スロープ・縁石", "植栽の小枝",
        "枝分かれと樹皮", "木製ベンチと卓", "日よけの織布", "キャビンのガラスと自販機"
    };

    static readonly string[] SurfaceImages =
    {
        TexturePath, null, null, null, GrassPath, DirectoryPath + "段端の生垣.jpg",
        "Assets/Toyosu/仕上げ/石の骨材.png", DirectoryPath + "実葉色の小枝.png",
        DirectoryPath + "園木の樹皮.jpg", DirectoryPath + "木製卓の木目.jpg", DirectoryPath + "天幕の織り地.jpg", null
    };

    /// <summary>
    /// 園内の材質別の測量メッシュと灯位置をUnityのプレハブに変換します。
    /// 引数は読み込み中のファイル情報（AssetImportContext）です。
    /// 返り値はありません。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        var shader = ReadDependency<Shader>(context, ShaderPath);
        var leafShader = ReadDependency<Shader>(context, FoliageShaderPath);
        var glassShader = ReadDependency<Shader>(context, GlassShaderPath);
        var mask = ReadDependency<Texture2D>(context, GrassMaskPath);
        var textures = new Texture2D[SurfaceImages.Length];
        for (int index = 0; index < textures.Length; index++)
        {
            if (SurfaceImages[index] != null)
                textures[index] = ReadDependency<Texture2D>(context, SurfaceImages[index]);
        }
        context.DependsOnArtifact(GlowPath);
        var root = new GameObject("測量に基づく園内環境");
        using (var reader = new BinaryReader(File.OpenRead(context.assetPath)))
        {
            const int signature = 0x33475954;
            if (reader.ReadInt32() != signature || reader.ReadInt32() != Names.Length)
                throw new InvalidDataException("園内の測量模型の形式を認識できませんでした。");

            for (int part = 0; part < Names.Length; part++)
            {
                var mesh = ReadMesh(reader, Names[part]);
                var material = new Material(part == 7 ? leafShader : part == 11 ? glassShader : shader) { name = Names[part] };
                if (textures[part] != null) material.mainTexture = textures[part];
                if (part != 7 && part != 11) material.SetFloat("_Glow", part == 3 ? 2.2f : .045f);
                if (part == 0)
                {
                    material.SetTexture("_GrassMask", mask);
                    material.SetTexture("_GrassDetail", textures[4]);
                }
                context.AddObjectToAsset("mesh" + part, mesh);
                context.AddObjectToAsset("mat" + part, material);

                var child = new GameObject(Names[part]);
                child.transform.SetParent(root.transform, false);
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = child.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }

            int lights = reader.ReadInt32();
            var centers = new Vector3[lights];
            for (int index = 0; index < lights; index++)
            {
                var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                centers[index] = position + Vector3.up * 4.385f;
                if (new Vector2(position.x, position.z).magnitude < 43f)
                    AddPromenadeLight(root.transform, position, index);
            }
            AddLampGlows(context, root.transform, centers);
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException("園内の測量模型に未読のデータがあります。");
        }
        context.AddObjectToAsset("園内", root);
        context.SetMainObject(root);
    }

    // ----------------------------------------

    /// <summary>
    /// シェーダーまたは写真を読み込み、再インポートの依存関係を明示します。
    /// 引数は読み込み先（AssetImportContext）とパス（string）です。
    /// 返り値は指定型 T（UnityEngine.Object の派生型）のアセットです。
    /// </summary>
    static T ReadDependency<T>(AssetImportContext context, string path) where T : UnityEngine.Object
    {
        context.DependsOnArtifact(path);
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null) throw new InvalidDataException("園内の描画素材を読み込めませんでした。" + path);
        return asset;
    }

    // ----------------------------------------
    /// <summary>
    /// 園灯の光芒を一枚の描画メッシュにまとめ、測量模型へ組み込みます。
    /// 引数はインポート先（AssetImportContext）、親（Transform）、灯中心の配列（Vector3[]）です。
    /// 返り値はありません。
    /// </summary>
    static void AddLampGlows(AssetImportContext context, Transform parent, Vector3[] centers)
    {
        var vertices = new Vector3[centers.Length * 4];
        var coordinates = new Vector2[vertices.Length];
        var indices = new int[centers.Length * 6];
        var uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
        var face = new[] { 0, 1, 2, 0, 2, 3 };
        for (int lamp = 0; lamp < centers.Length; lamp++)
        {
            for (int k = 0; k < uv.Length; k++)
            {
                coordinates[lamp * 4 + k] = uv[k];
                vertices[lamp * 4 + k] = centers[lamp] + (Vector3)((uv[k] * 2 - Vector2.one) * .88f);
            }
            for (int k = 0; k < face.Length; k++) indices[lamp * 6 + k] = lamp * 4 + face[k];
        }
        var mesh = new Mesh { name = "園灯の光芒", vertices = vertices, uv = coordinates, triangles = indices };
        mesh.RecalculateBounds();
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(GlowPath);
        if (shader == null) throw new InvalidDataException("園灯の光芒のシェーダーを読み込めませんでした。");
        var material = new Material(shader) { name = "園灯の光芒" };
        context.AddObjectToAsset("光芒の描画面", mesh);
        context.AddObjectToAsset("光芒の描画材", material);
        var child = new GameObject(mesh.name);
        child.transform.SetParent(parent, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = child.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    // ----------------------------------------
    /// <summary>
    /// 頂点の実標高、測量色、画像座標と三角形をメッシュに復元します。
    /// 引数はデータの読み込み元（BinaryReader）、表示名（string）です。
    /// 返り値はUnityの描画メッシュ（Mesh）です。
    /// </summary>
    static Mesh ReadMesh(BinaryReader reader, string name)
    {
        int count = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        if (count <= 0 || indexCount <= 0 || indexCount % 3 != 0)
            throw new InvalidDataException("測量メッシュの頂点数または三角形数が不正です。");

        var vertices = new Vector3[count];
        var colors = new Color32[count];
        var coordinates = new Vector2[count];
        var indices = new int[indexCount];
        for (int i = 0; i < count; i++)
            vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        for (int i = 0; i < count; i++)
            colors[i] = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
        for (int i = 0; i < count; i++)
            coordinates[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        for (int i = 0; i < indexCount; i++) indices[i] = reader.ReadInt32();

        var mesh = new Mesh
        {
            name = name,
            indexFormat = count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16,
            vertices = vertices,
            colors32 = colors,
            uv = coordinates,
            triangles = indices
        };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ----------------------------------------

    /// <summary>
    /// ベンチ両翼の灯から下段の遊歩道へ柔らかい光を落とします。
    /// 引数は親（Transform）、柱脚の実座標（Vector3）、番号（int）です。
    /// 返り値はありません。
    /// </summary>
    static void AddPromenadeLight(Transform parent, Vector3 basePosition, int index)
    {
        var lamp = new GameObject("遊歩道を照らす灯 " + (index + 1));
        lamp.transform.SetParent(parent, false);
        lamp.transform.localPosition = basePosition + Vector3.up * 4.32f;
        lamp.transform.localRotation = Quaternion.Euler(90, 0, 0);
        var light = lamp.AddComponent<Light>();
        light.type = LightType.Spot;
        light.spotAngle = 139;
        light.range = 19;
        light.intensity = 2.25f;
        light.color = new Color(1f, .925f, .77f);
        light.shadows = LightShadows.None;
    }
}



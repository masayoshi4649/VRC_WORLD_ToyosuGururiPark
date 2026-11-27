using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>北西角から豊洲公園までの実測地形を区画ごとに読み、表示する地面をそのまま歩行面にします。</summary>
[ScriptedImporter(3, "toyosunorth")]
public sealed class ToyosuNorthShore : ScriptedImporter
{
    const string DirectoryPath = "Assets/Toyosu/Garden/";
    const string Source = DirectoryPath + "北東護岸の測量模型.toyosunorth";
    static readonly Vector2 Origin = new Vector2(-9.35f, 13.55f);
    static readonly Vector2 Along = (new Vector2(93.7f, 98.95f) - Origin).normalized;
    static readonly Vector2 Inland = new Vector2(Along.y, -Along.x);

    /// <summary>
    /// 全区画に共通の地表材と樹冠材を作り、地表と当たり判定を同じ頂点で読み込みます。
    /// 引数はインポート情報（AssetImportContext）です。返り値はありません。
    /// </summary>
    public override void OnImportAsset(AssetImportContext context)
    {
        var shader = Dependency<Shader>(context, DirectoryPath + "北東護岸の地表.shader");
        var floor = new Material(shader) { name = "北東護岸の実測舗装と芝" };
        floor.mainTexture = Dependency<Texture2D>(context, DirectoryPath + "北東護岸の地表色.jpg");
        floor.SetTexture("_Paving", Dependency<Texture2D>(context, "Assets/Toyosu/仕上げ/石の骨材.png"));
        floor.SetTexture("_WalkPhoto", Dependency<Texture2D>(context, "Assets/Toyosu/Textures/護岸の舗装.png"));
        floor.SetTexture("_Grass", Dependency<Texture2D>(context, DirectoryPath + "園路の芝.jpg"));
        var leaves = new Material(floor) { name = "北東の樹木と小施設の測量色" };
        leaves.SetFloat("_Ground", 0f);
        context.DependsOnSourceAsset("Assets/Toyosu/Editor/ToyosuPromenadeFixtures.UpperLights.cs");
        var upperLamps = ToyosuPromenadeFixtures.UpperLampLookup();
        context.AddObjectToAsset("市場上段の園灯位置", upperLamps);
        floor.SetTexture("_UpperLampSites", upperLamps);
        context.AddObjectToAsset("地表材", floor);
        context.AddObjectToAsset("樹冠材", leaves);
        var root = new GameObject("豊洲公園までの北東護岸");
        using (var reader = new BinaryReader(File.OpenRead(context.assetPath)))
        {
            if (reader.ReadUInt32() != 0x314e5954)
                throw new InvalidDataException("北東護岸の測量模型を識別できません。");
            int count = reader.ReadInt32();
            if (count < 1 || count > 128)
                throw new InvalidDataException("北東護岸の区画数が不正です。");
            for (int i = 1; i <= count; i++)
            {
                ReadPart(reader, context, root.transform, "北東護岸の地表・" + i, floor, true);
                ReadPart(reader, context, root.transform, "北東の樹木と小施設・" + i, leaves, false);
            }
            if (reader.BaseStream.Position < reader.BaseStream.Length)
                ReadPart(reader, context, root.transform, "市場の荷揚げ桟橋と接続路", leaves, false, true);
            if (reader.BaseStream.Position < reader.BaseStream.Length)
                ReadTrees(reader, context, root.transform, count, leaves);
            if (reader.BaseStream.Position != reader.BaseStream.Length)
                throw new InvalidDataException("北東護岸の測量模型に未読の区画があります。");
        }
        context.AddObjectToAsset("北東護岸", root);
        context.SetMainObject(root);
    }

    // ----------------------------------------

    /// <summary>
    /// 材質と画像が改訂されたときに再取り込みするため依存関係を登録します。
    /// 引数はインポート情報（AssetImportContext）とファイルパス（string）です。
    /// 返り値は指定した型の素材（T）です。
    /// </summary>
    static T Dependency<T>(AssetImportContext context, string path) where T : Object
    {
        context.DependsOnArtifact(path);
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!asset) throw new FileNotFoundException("護岸の描画素材が見つかりません。", path);
        return asset;
    }

    /// <summary>
    /// 測量点から作った区画の頂点、色、三角形を読み、地表には同一形状のコライダーを配置します。
    /// 引数は読み手（BinaryReader）、インポート情報（AssetImportContext）、親（Transform）、
    /// 表示名（string）、描画材（Material）、地面かどうか（bool）、立体施設の衝突を付けるか（bool）です。返り値はありません。
    /// </summary>
    static void ReadPart(BinaryReader reader, AssetImportContext context, Transform parent, string name,
        Material material, bool ground, bool solid = false)
    {
        int vertexCount = reader.ReadInt32();
        int indexCount = reader.ReadInt32();
        if (vertexCount == 0 && indexCount == 0 && !ground) return;
        if (vertexCount < 3 || vertexCount > 200000 || indexCount < 3 || indexCount > 1000000 || indexCount % 3 != 0)
            throw new InvalidDataException(name + "の測点・面数が不正です。");

        var points = new Vector3[vertexCount];
        var uv = new Vector2[vertexCount];
        var colors = new Color32[vertexCount];
        var faces = new int[indexCount];
        for (int i = 0; i < points.Length; i++)
        {
            var p = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            points[i] = p;
            var relative = new Vector2(p.x, p.z) - Origin;
            uv[i] = new Vector2(Vector2.Dot(relative, Along) / 1864f, Vector2.Dot(relative, Inland) / 86f);
            colors[i] = new Color32(255, 255, 255, 255);
        }
        if (!ground)
            for (int i = 0; i < colors.Length; i++)
                colors[i] = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
        for (int i = 0; i < faces.Length; i++)
        {
            faces[i] = reader.ReadInt32();
            if (faces[i] < 0 || faces[i] >= vertexCount) throw new InvalidDataException(name + "の頂点番号が不正です。");
        }

        // ----------------------------------------

        var mesh = new Mesh { name = name, indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.vertices = points;
        mesh.uv = uv;
        mesh.colors32 = colors;
        mesh.triangles = faces;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        context.AddObjectToAsset(name, mesh);
        var section = new GameObject(name);
        section.transform.SetParent(parent, false);
        section.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = section.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        if (ground || solid) section.AddComponent<MeshCollider>().sharedMesh = mesh;
    }

    // ----------------------------------------

    /// <summary>
    /// 既存の広場の樹木から枝・葉の形を各一本分だけ取り出します。
    /// 引数は元メッシュ（Mesh）、葉を間引くか（bool）です。返り値は根を原点に揃えたメッシュ（Mesh）です。
    /// </summary>
    static Mesh TreeTemplate(Mesh source, bool leaves)
    {
        var origins = source.vertices;
        var texture = source.uv;
        var tint = source.colors32;
        var oldFaces = source.triangles;
        var remap = new Dictionary<int, int>();
        var barkCells = new Dictionary<Vector3Int, int>();
        var points = new List<Vector3>();
        var uv = new List<Vector2>();
        var colors = new List<Color32>();
        var faces = new List<int>();
        var basePoint = new Vector3(14f, 5.43f, -5.9f);
        for (int f = 0; f < oldFaces.Length; f += 3)
        {
            var pos = (origins[oldFaces[f]] + origins[oldFaces[f + 1]] + origins[oldFaces[f + 2]]) / 3f - basePoint;
            if (pos.x * pos.x + pos.z * pos.z > 2.55f || pos.y < -.04f || pos.y > 3f) continue;
            if (leaves && (f / 6) % 4 != 0) continue;
            int first = faces.Count;
            for (int i = f; i < f + 3; i++)
            {
                int original = oldFaces[i];
                if (!remap.TryGetValue(original, out int index))
                {
                    var local = origins[original] - basePoint;
                    var cell = Vector3Int.RoundToInt(local * 20f);
                    if (leaves || !barkCells.TryGetValue(cell, out index))
                    {
                        index = points.Count;
                        points.Add(local);
                        uv.Add(texture[original]);
                        colors.Add(tint[original]);
                        if (!leaves) barkCells.Add(cell, index);
                    }
                    remap.Add(original, index);
                }
                faces.Add(index);
            }
            if (faces[first] == faces[first + 1] || faces[first + 1] == faces[first + 2] || faces[first + 2] == faces[first])
                faces.RemoveRange(first, 3);
        }
        if (faces.Count == 0) throw new InvalidDataException("広場の樹形を取り出せません。");
        var mesh = new Mesh();
        mesh.SetVertices(points);
        mesh.SetUVs(0, uv);
        mesh.SetColors(colors);
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ----------------------------------------

    /// <summary>
    /// 遠くからも幹と葉の輪郭が読めるよう、基準樹の実寸内に頂部、枝張り、根元を置きます。
    /// 引数は最遠方の表示か（bool）。返り値は頂点色を持つ簡略樹（Mesh）です。
    /// </summary>
    static Mesh DistantTree(bool far)
    {
        var points = new List<Vector3>();
        var faces = new List<int>();
        var colors = new List<Color32>();
        /*
         * 一段分の幹または樹冠の輪郭を追加します。引数は標高・半径（float）、辺の数（int）、
         * 回転角（float）、色（Color32）です。返り値はありません。
         */
        void Ring(float y, float radius, int sides, float phase, Color32 color)
        {
            for (int i = 0; i < sides; i++)
            {
                float angle = i * Mathf.PI * 2f / sides + phase;
                float r = radius * (1f + .10f * Mathf.Sin(angle * 3f + y));
                points.Add(new Vector3(r * Mathf.Cos(angle) + .04f * y, y, r * Mathf.Sin(angle)));
                colors.Add(color);
            }
        }
        /*
         * 上下二つの断面に外周の三角形を張ります。
         * 引数は上下の開始番号と辺の数（いずれもint）です。返り値はありません。
         */
        void Join(int lower, int upper, int sides)
        {
            for (int i = 0; i < sides; i++)
            {
                int next = (i + 1) % sides;
                faces.AddRange(new[] { lower + i, upper + i, lower + next, lower + next, upper + i, upper + next });
            }
        }

        // ----------------------------------------

        int trunk = far ? 3 : 5;
        Ring(0f, .075f, trunk, .1f, new Color32(89, 73, 56, 255));
        Ring(1.28f, .04f, trunk, .1f, new Color32(97, 87, 65, 255));
        Join(0, trunk, trunk);
        int sides = far ? 4 : 7;
        int first = points.Count;
        Ring(.82f, .22f, sides, 0f, new Color32(50, 65, 40, 255));
        Ring(1.42f, .83f, sides, .15f, new Color32(64, 82, 46, 255));
        if (!far) Ring(1.93f, .64f, sides, -.05f, new Color32(73, 92, 51, 255));
        Join(first, first + sides, sides);
        int highest = first + sides;
        if (!far)
        {
            Join(highest, highest + sides, sides);
            highest += sides;
        }
        int tip = points.Count;
        points.Add(new Vector3(.10f, 2.33f, -.04f));
        colors.Add(new Color32(91, 108, 65, 255));
        for (int i = 0; i < sides; i++)
            faces.AddRange(new[] { highest + i, tip, highest + (i + 1) % sides });
        var mesh = new Mesh();
        mesh.SetVertices(points);
        mesh.SetColors(colors);
        mesh.SetUVs(0, new List<Vector2>(new Vector2[points.Count]));
        mesh.SetTriangles(faces, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ----------------------------------------

    /// <summary>
    /// 一本の樹形を区画内の各測量位置に結合し、距離別の描画物として登録します。
    /// 引数はインポート情報（AssetImportContext）、区画（Transform）、名前（string）、樹形（Mesh）、
    /// 材質（Material）、木立の各変換（CombineInstance[]）です。返り値は区画の描画部品（Renderer）です。
    /// </summary>
    static Renderer TreeSection(AssetImportContext context, Transform section, string name, Mesh template,
        Material material, CombineInstance[] trees)
    {
        for (int tree = 0; tree < trees.Length; tree++) trees[tree].mesh = template;
        var mesh = new Mesh { name = name, indexFormat = template.vertexCount * trees.Length > 65535
            ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.CombineMeshes(trees, true, true);
        context.AddObjectToAsset(name, mesh);
        var item = new GameObject(name);
        item.transform.SetParent(section, false);
        item.AddComponent<MeshFilter>().sharedMesh = mesh;
        var render = item.AddComponent<MeshRenderer>();
        render.sharedMaterial = material;
        render.shadowCastingMode = ShadowCastingMode.Off;
        return render;
    }

    // ----------------------------------------

    /// <summary>
    /// 樹冠位置に広場と同じ樹皮・透過葉を配置し、区画ごとに結合します。
    /// 引数は読み手（BinaryReader）、インポート情報（AssetImportContext）、親（Transform）、区画数（int）、遠景材（Material）です。
    /// 返り値はありません。
    /// </summary>
    static void ReadTrees(BinaryReader reader, AssetImportContext context, Transform parent, int count, Material distantMaterial)
    {
        var garden = Dependency<GameObject>(context, DirectoryPath + "園内の測量模型.toyosugarden");
        var names = new[] { "枝分かれと樹皮", "植栽の小枝" };
        var templates = new Mesh[4];
        var materials = new Material[4];
        try
        {
            for (int i = 0; i < names.Length; i++)
            {
                var source = garden.transform.Find(names[i]);
                templates[i] = TreeTemplate(source.GetComponent<MeshFilter>().sharedMesh, i == 1);
                materials[i] = source.GetComponent<MeshRenderer>().sharedMaterial;
            }
            templates[2] = DistantTree(false);
            templates[3] = DistantTree(true);
            materials[2] = distantMaterial;
            materials[3] = distantMaterial;
            for (int section = 1; section <= count; section++)
            {
                int treeCount = reader.ReadInt32();
                if (treeCount < 0 || treeCount > 1500) throw new InvalidDataException("区画内の樹木数が不正です。");
                if (treeCount == 0) continue;
                var trees = new CombineInstance[treeCount];
                for (int tree = 0; tree < treeCount; tree++)
                {
                    var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    float radius = reader.ReadSingle();
                    float height = reader.ReadSingle();
                    var rotation = Quaternion.Euler(0f, reader.ReadSingle(), 0f);
                    trees[tree].transform = Matrix4x4.TRS(position, rotation, new Vector3(radius, height, radius));
                }
                var group = new GameObject("北東の木立・" + section).AddComponent<LODGroup>();
                group.transform.SetParent(parent, false);
                var versions = new[] { names[0], names[1], "中距離の立木", "遠距離の立木" };
                var renderers = new Renderer[templates.Length];
                for (int kind = 0; kind < templates.Length; kind++)
                    renderers[kind] = TreeSection(context, group.transform, "北東の" + versions[kind] + "・" + section,
                        templates[kind], materials[kind], trees);
                group.SetLODs(new[] {
                    new LOD(.64f, new[] { renderers[0], renderers[1] }),
                    new LOD(.17f, new[] { renderers[2] }),
                    new LOD(.038f, new[] { renderers[3] })
                });
                group.RecalculateBounds();
                group.size = Mathf.Clamp(group.size, 45f, 90f);
            }
        }
        finally
        {
            foreach (var template in templates) if (template) DestroyImmediate(template);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 豊洲公園までの実測地形と樹冠のプレハブを制作シーンに配置します。
    /// 引数はシーン内の親（Transform）です。返り値はありません。
    /// </summary>
    public static void Build(Transform parent)
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        if (!source) throw new FileNotFoundException("北東護岸の測量模型が読み込まれていません。", Source);
        PrefabUtility.InstantiatePrefab(source, parent);
    }
}

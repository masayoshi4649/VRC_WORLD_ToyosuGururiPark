using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class ToyosuPhotoHorizon
{
    private const string PhotoDirectory = "Assets/Toyosu/Textures";
    private const string MaterialDirectory = PhotoDirectory + "/対岸の描画";
    private const int Columns = 96;
    private const int Rows = 8;
    private const float Radius = 600f;

    /// <summary>
    /// 海上から見える対岸の実写を真方位に合わせて配置する。
    /// 引数 parent（Transform）は地理原点、東を正のＸ、北を正のＺとする親。
    /// 返り値はない（void）。
    /// </summary>
    public static void Build(Transform parent)
    {
        if (!AssetDatabase.IsValidFolder(MaterialDirectory))
            AssetDatabase.CreateFolder(PhotoDirectory, "対岸の描画");

        var group = new GameObject("対岸に灯る窓と橋（現地撮影）");
        group.transform.SetParent(parent, false);
        for (int sector = 0; sector < 4; sector++)
        {
            string photoPath = PhotoDirectory + "/対岸の夜景" + sector + ".png";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(photoPath);
            if (texture == null)
                throw new System.IO.FileNotFoundException("対岸の実写が見つかりません", photoPath);

            var mesh = SaveOrUpdate(CreateSurface(sector), MaterialDirectory + "/方位" + sector + ".asset");
            var material = new Material(Shader.Find("Toyosu/PhotographicHorizon")) { mainTexture = texture };
            material = SaveOrUpdate(material, MaterialDirectory + "/実写" + sector + ".mat");
            var panel = new GameObject("方位 " + (90 * sector) + " 度からの眺望");
            panel.transform.SetParent(group.transform, false);
            panel.isStatic = true;
            panel.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = panel.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
        }
    }

    // ----------------------------------------
    /// <summary>
    /// 既存の参照を保ち、再生成できるメッシュや材質を保存する。
    /// 引数 content（T）は新しい内容、path（string）はプロジェクト内の資産パス。
    /// 返り値（T）は保存済みの Unity オブジェクト。
    /// </summary>
    private static T SaveOrUpdate<T>(T content, string path) where T : Object
    {
        var existing = AssetDatabase.LoadAssetAtPath<T>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(content, path);
            return content;
        }
        EditorUtility.CopySerialized(content, existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(content);
        return existing;
    }

    // ----------------------------------------
    /// <summary>
    /// 水平線をまたぐ円筒面を作り、緯度方向の画角に応じた高さでＵＶを割り付ける。
    /// 引数 sector（int）は真北から時計回りに区切った９０度単位の番号。
    /// 返り値（Mesh）は水際と建物頂部を載せる面。
    /// </summary>
    private static Mesh CreateSurface(int sector)
    {
        int stride = Columns + 1;
        var vertices = new Vector3[stride * (Rows + 1)];
        var uv = new Vector2[vertices.Length];
        var indices = new int[Columns * Rows * 6];
        int next = 0;
        for (int row = 0; row <= Rows; row++)
        {
            float v = (float)row / Rows;
            float height = Mathf.Tan(Mathf.Lerp(-0.60f, 14f, v) * Mathf.Deg2Rad) * Radius;
            for (int col = 0; col <= Columns; col++)
            {
                float u = (float)col / Columns;
                float heading = (sector + u) * Mathf.PI * 0.5f;
                int index = row * stride + col;
                vertices[index] = new Vector3(Mathf.Sin(heading) * Radius, height, Mathf.Cos(heading) * Radius);
                uv[index] = new Vector2(u, v);
                if (row == Rows || col == Columns) continue;
                indices[next++] = index;
                indices[next++] = index + stride;
                indices[next++] = index + 1;
                indices[next++] = index + 1;
                indices[next++] = index + stride;
                indices[next++] = index + stride + 1;
            }
        }
        var mesh = new Mesh { name = "海から見た対岸" + sector, vertices = vertices, uv = uv, triangles = indices };
        mesh.RecalculateBounds();
        return mesh;
    }
}



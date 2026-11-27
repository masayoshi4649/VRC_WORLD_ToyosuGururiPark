using System.IO;
using UnityEngine;

internal static partial class ToyosuPromenadeFixtures
{
    // 沿岸距離・陸向き距離・灯頭天端の標高（m）。幅0.6～0.8mの平たい笠が近接する点を抽出。
    // 樹冠と重なる陸側列は、17分前後の映像と対応し、灯頭の高さが揃う地点に絞っています。
    static readonly Vector3[] UpperSeaward =
    {
        new Vector3(456f,22f,10.43f), new Vector3(508f,22f,10.37f),
        new Vector3(562.3f,22.2f,10.37f), new Vector3(707.8f,22.3f,10.34f),
        new Vector3(754.6f,22.4f,10.27f)
    };
    static readonly Vector3[] UpperLandward =
    {
        new Vector3(286f,33f,10.32f), new Vector3(315.3f,33.1f,10.38f),
        new Vector3(374.2f,33.5f,10.54f), new Vector3(394.2f,33.5f,10.51f),
        new Vector3(447.4f,33.5f,10.58f), new Vector3(464.7f,33.5f,10.59f),
        new Vector3(579.1f,33.7f,10.65f), new Vector3(609.1f,33.5f,10.54f),
        new Vector3(663.3f,34.1f,10.64f)
    };

    /// <summary>
    /// 市場上段の両列の園灯を測量地盤に接地し、灯頭を点群の天端標高に合わせます。
    /// 引数 origin・axis（Vector3型）は測線の基点と沿岸方向、terrain（MeshCollider[]型）は地盤、
    /// poles・lenses・halos（ToyosuMesh型）は既存の柱、発光面、光芒の出力先です。返り値はありません。
    /// </summary>
    static void UpperLights(Vector3 origin, Vector3 axis, MeshCollider[] terrain,
        ToyosuMesh poles, ToyosuMesh lenses, ToyosuMesh halos)
    {
        var inland = Vector3.Cross(Up, axis);
        foreach (var row in new[] { UpperSeaward, UpperLandward })
        {
            foreach (var site in row)
            {
                var foot = origin + axis * site.x + inland * site.y;
                foot.y = Ground(terrain, foot);
                float height = site.z - foot.y;
                if (height < 3.8f || height > 5.4f) throw new InvalidDataException($"市場上段の園灯の柱高が測点と一致しません。測線 {site.x}m、高さ {height}m");
                Lamp(foot, axis, inland, poles, lenses, halos, height - .245f, .37f);
            }
        }
    }

    // ----------------------------------------
    /// <summary>
    /// 測線に沿って各列の最寄りの園灯座標を記録し、地表の淡い照りを同じ実物位置に合わせます。
    /// 引数はありません。返り値（Texture2D型）は沿岸１ｍごとの両列の最近点を保持する線形画像です。
    /// </summary>
    internal static Texture2D UpperLampLookup()
    {
        const int width = 1024;
        var texture = new Texture2D(width, 1, TextureFormat.RGBAFloat, false, true) {
            name = "市場上段の両列の園灯位置", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point
        };
        var locations = new Color[width];
        for (int i = 0; i < width; i++)
        {
            Vector3 seaward = NearestUpperLamp(UpperSeaward, i + .5f);
            Vector3 landward = NearestUpperLamp(UpperLandward, i + .5f);
            locations[i] = new Color(seaward.x, seaward.y, landward.x, landward.y);
        }
        texture.SetPixelData(locations, 0);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>
    /// 一列の灯具から沿岸方向で一番近い一基を探します。
    /// 引数 row（Vector3[]型）は測点の列、s（float型）は沿岸距離。返り値（Vector3型）は最寄りの灯具測点です。
    /// </summary>
    static Vector3 NearestUpperLamp(Vector3[] row, float s)
    {
        Vector3 nearest = row[0];
        foreach (var site in row)
            if (Mathf.Abs(site.x - s) < Mathf.Abs(nearest.x - s)) nearest = site;
        return nearest;
    }
}

using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>先端の折れ点を回り、富士見橋手前から豊洲公園まで続く歩行区域です。</summary>
internal static class ToyosuWalkArea
{
    static readonly JObject Survey = JObject.Parse(File.ReadAllText("Survey/海辺の歩行区域.json"));
    internal static readonly Vector3[] Boundary = Points(Survey["歩行外周"]);
    internal static readonly Vector3[] NorthQuay = Points(Survey["北東の護岸"]);
    static readonly Vector3[] Coast = Points(Survey["全区間の護岸"]);
    internal static readonly Vector3[][] AdditionalCells = Survey["先端部の追加床区画"].Select(Points).ToArray();

    /// <summary>
    /// 東距・北距をUnityの地表位置に変換します。
    /// 引数 pairs（JToken）は平面座標の配列です。返り値（Vector3[]）は高さゼロの折線です。
    /// </summary>
    static Vector3[] Points(JToken pairs)
    {
        return pairs.Select(p => new Vector3((float)p[0], 0f, (float)p[1])).ToArray();
    }

    /// <summary>
    /// 護岸の全折線上で指定した位置に最も近い点までの水平距離を求めます。
    /// 引数 point（Vector3）は測定位置です。返り値（float）はメートル単位の距離です。
    /// </summary>
    internal static float QuayDistance(Vector3 point)
    {
        point.y = 0f;
        float nearest = float.PositiveInfinity;
        for (int i = 1; i < Coast.Length; i++)
        {
            var start = Coast[i - 1];
            var edge = Coast[i] - start;
            float t = Mathf.Clamp01(Vector3.Dot(point - start, edge) / edge.sqrMagnitude);
            nearest = Mathf.Min(nearest, (point - start - edge * t).sqrMagnitude);
        }
        return Mathf.Sqrt(nearest);
    }
}

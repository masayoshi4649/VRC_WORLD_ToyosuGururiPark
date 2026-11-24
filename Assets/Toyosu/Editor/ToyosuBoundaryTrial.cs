using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>測量した歩行境界の内外と、開いたシーンの物理床を照合します。</summary>
public static class ToyosuBoundaryTrial
{
    const string FloorName = "赤枠内の歩行面";
    const float Spacing = .40f;
    const float Margin = .15f;

    /// <summary>
    /// 陸地・海面・境界両側へ鉛直にレイを飛ばし、床の欠けとはみ出しを検出します。
    /// 引数はありません。返り値は void 型です。不一致の測量座標を添えて例外を送出します。
    /// </summary>
    public static void Verify()
    {
        var floors = UnityEngine.Object.FindObjectsOfType<MeshCollider>()
            .Where(collider => collider.name == FloorName).ToArray();
        if (floors.Length != 1 || !floors[0].enabled || floors[0].isTrigger || floors[0].sharedMesh == null)
            throw new InvalidDataException("シーンに有効な「赤枠内の歩行面」のメッシュコライダーが一つ必要です。");

        var floor = floors[0];
        var boundary = ToyosuTerrace.Boundary;
        Physics.SyncTransforms();
        var bounds = floor.bounds;
        float fromY = bounds.max.y + 2f;
        float rayLength = bounds.size.y + 4f;
        int landCount = 0;
        int outsideCount = 0;

        // ----------------------------------------

        // 赤枠西端までの海面も含め、東西・南北40 cm間隔の格子を調べます。
        float left = Mathf.Min(bounds.min.x, boundary.Min(point => point.x)) - 25f;
        float right = Mathf.Max(bounds.max.x, boundary.Max(point => point.x)) + 3f;
        float south = Mathf.Min(bounds.min.z, boundary.Min(point => point.z)) - 3f;
        float north = Mathf.Max(bounds.max.z, boundary.Max(point => point.z)) + 3f;
        for (int ix = Mathf.FloorToInt(left / Spacing); ix <= Mathf.CeilToInt(right / Spacing); ix++)
        {
            for (int iz = Mathf.FloorToInt(south / Spacing); iz <= Mathf.CeilToInt(north / Spacing); iz++)
                Probe(floor, new Vector3(ix * Spacing, fromY, iz * Spacing), rayLength, ref landCount, ref outsideCount);
        }

        // ----------------------------------------

        // 格子の軸と斜めに交わる細い欠けも拾うため、各辺の両側を別途たどります。
        for (int index = 0; index < boundary.Length; index++)
        {
            var start = boundary[index];
            var edge = boundary[(index + 1) % boundary.Length] - start;
            var inward = Vector3.Cross(Vector3.up, edge.normalized) * (Margin + .005f);
            int samples = Mathf.Max(1, Mathf.CeilToInt(edge.magnitude / Spacing));
            for (int indexOnEdge = 0; indexOnEdge < samples; indexOnEdge++)
            {
                var point = start + edge * ((indexOnEdge + .5f) / samples);
                point.y = fromY;
                Probe(floor, point + inward, rayLength, ref landCount, ref outsideCount);
                Probe(floor, point - inward, rayLength, ref landCount, ref outsideCount);
            }
        }
        int visibleCount = VerifyHeights(floor);
        Debug.Log($"歩行範囲の物理検査を完了しました。陸側 {landCount} 点、海面を含む範囲外 {outsideCount} 点、描画面と床高の照合 {visibleCount} 点。");
    }

    // ----------------------------------------

    /// <summary>
    /// 表示メッシュと実際の足元を独立な鉛直レイで比較し、芝・舗装の貫通や浮いた段を検出します。
    /// 引数は公開用の歩行床（MeshCollider）です。返り値は照合した地点数（int）です。
    /// </summary>
    static int VerifyHeights(MeshCollider floor)
    {
        var names = new HashSet<string> { "段床の長尺板", "上段の広場", "遊歩道の舗装", "石の横断帯",
            "護岸の石", "園路と背後の施設", "法面と広場の芝", "翼端の一般階段・スロープ・縁石", "植えます・枝・調度" };
        var renderers = UnityEngine.Object.FindObjectsOfType<MeshFilter>().Where(part => names.Contains(part.name)).ToArray();
        if (renderers.Length != names.Count) throw new InvalidDataException("歩行面の見た目を照合する描画メッシュが不足しています。");
        var temporary = new List<GameObject>();
        var surfaces = new List<MeshCollider>();
        Mesh border = null;
        try
        {
            foreach (var part in renderers)
            {
                var child = new GameObject(part.name) { hideFlags = HideFlags.HideAndDontSave };
                temporary.Add(child);
                child.transform.SetParent(part.transform, false);
                var query = child.AddComponent<MeshCollider>();
                var mesh = part.sharedMesh;
                if (part.name == "植えます・枝・調度")
                {
                    // 什器も同居する材質から、植ます天端の水平な面だけを取り出します。
                    border = new Mesh { name = "植樹ますの天端照合用" };
                    var vertices = mesh.vertices;
                    var indices = mesh.triangles;
                    var rims = new List<int>();
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        if (Enumerable.Range(0, 3).All(k => Mathf.Abs(vertices[indices[i+k]].y - 5.516f) < .002f))
                            rims.AddRange(new[] { indices[i], indices[i+1], indices[i+2] });
                    }
                    border.vertices = vertices;
                    border.SetTriangles(rims, 0);
                    mesh = border;
                }
                query.sharedMesh = mesh;
                surfaces.Add(query);
            }
            Physics.SyncTransforms();
            int count = 0;
            var bounds = floor.bounds;
            var below = new Vector3(0f, -1f, 0f);
            for (float x = bounds.min.x + .037f; x < bounds.max.x; x += .23f)
            {
                for (float z = bounds.min.z + .061f; z < bounds.max.z; z += .23f)
                {
                    var point = new Vector3(x, 17f, z);
                    if (ToyosuTerrace.Clearance(point) < .035f) continue;
                    var ray = new Ray(point, below);
                    float highest = float.NegativeInfinity;
                    string name = "";
                    foreach (var surface in surfaces)
                    {
                        if (surface.Raycast(ray, out var hit, 20f) && hit.normal.y > .55f && hit.point.y > highest)
                        {
                            highest = hit.point.y;
                            name = surface.name;
                        }
                    }
                    if (!floor.Raycast(ray, out var support, 20f) || Mathf.Abs(highest-support.point.y) > .035f)
                        throw new InvalidDataException($"足元の描画と衝突が一致しません。東 {x:F3} m、北 {z:F3} m、{name} の描画高 {highest:F3} m、歩行床高 {support.point.y:F3} m。");
                    count++;
                }
            }
            return count;
        }
        finally
        {
            foreach (var item in temporary) UnityEngine.Object.DestroyImmediate(item);
            if (border) UnityEngine.Object.DestroyImmediate(border);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 一点の測量座標を実際の床に対する下向きレイで検査します。
    /// 引数は床（MeshCollider）、発射位置（Vector3）、長さ（float）、内外の検査数（ref int）です。
    /// 返り値は void 型です。検査済みの地点だけを内外いずれかに数えます。
    /// </summary>
    static void Probe(MeshCollider floor, Vector3 origin, float rayLength, ref int landCount, ref int outsideCount)
    {
        float clearance = ToyosuTerrace.Clearance(origin);
        if (Mathf.Abs(clearance) < Margin) return;
        bool inside = clearance > 0f;
        bool hit = floor.Raycast(new Ray(origin, Vector3.down), out var contact, rayLength);
        if (inside && (!hit || contact.normal.y < .55f))
            throw new InvalidDataException($"陸側の歩行面が欠けています。東 {origin.x:F3} m、北 {origin.z:F3} m、境界から内側 {clearance:F3} m。");
        if (!inside && hit)
            throw new InvalidDataException($"歩行面が範囲外にあります。東 {origin.x:F3} m、北 {origin.z:F3} m、境界から外側 {-clearance:F3} m、床標高 {contact.point.y:F3} m。");
        if (inside) landCount++;
        else outsideCount++;
    }
}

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
        VerifyExtension(floor);
        ToyosuWaterfrontTrial.Verify();
        ToyosuBarrierTrial.Verify(floor);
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
            "護岸の石", ToyosuShoreImporter.Ground, ToyosuGarden.UpperWalkway, "談話室の床シート", "園路と背後の施設", "法面と広場の芝", "翼端の一般階段・スロープ・縁石", "植えます・枝・調度" };
        var renderers = UnityEngine.Object.FindObjectsOfType<MeshFilter>().Where(part => names.Contains(part.name)).ToArray();
        if (renderers.Select(r=>r.name).Distinct().Count()!=names.Count || renderers.Count(r=>r.name=="談話室の床シート")!=2) throw new InvalidDataException("歩行面の見た目を照合する描画メッシュが不足しています。");
        var temporary = new List<GameObject>();
        var surfaces = new List<MeshCollider>();
        var selectedMeshes=new List<Mesh>();
        try
        {
            foreach (var part in renderers)
            {
                var child = new GameObject(part.name) { hideFlags = HideFlags.HideAndDontSave };
                temporary.Add(child);
                child.transform.SetParent(part.transform, false);
                var query = child.AddComponent<MeshCollider>();
                var mesh = part.sharedMesh;
                if (part.name=="植えます・枝・調度" || part.name=="翼端の一般階段・スロープ・縁石")
                {
                    // 什器も同居する材質から、植ます天端の水平な面だけを取り出します。
                    var border = new Mesh { name = "一般階段および植樹ますの天端の照合用",indexFormat=mesh.indexFormat };
                    selectedMeshes.Add(border);
                    var vertices = mesh.vertices;
                    var indices = mesh.triangles;
                    var rims = new List<int>();
                    for (int i = 0; i < indices.Length; i += 3)
                    {
                        if(ToyosuGarden.Supports(part.name,vertices[indices[i]],vertices[indices[i+1]],vertices[indices[i+2]]))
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
            var sheets=renderers.Where(r=>r.name=="談話室の床シート").Select(r=>r.transform).ToArray();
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
                        if (surface.Raycast(ray, out var hit, 20f) && hit.normal.y > .0001f && hit.point.y > highest)
                        {
                            highest = hit.point.y;
                            name = surface.name;
                        }
                    }
                    if(!floor.Raycast(ray,out var support,20f) || Mathf.Abs(highest-support.point.y)>.035f)
                    {
                        // 共有メッシュと物理面の別々のワールド変換は、段差の稜線上では数十µm違う面に当たることがあります。
                        // シートの四辺から0.5mm以内に限り、両側2mmの位置で実描画・支持面を照合します。
                        bool edge=false;
                        foreach(var sheet in sheets)
                        {
                            var local=sheet.InverseTransformPoint(point);
                            if(Mathf.Abs(local.x)>6.1005f || Mathf.Abs(local.z)>4.1005f)continue;
                            bool end=Mathf.Abs(Mathf.Abs(local.z)-4.1f)<.0005f;
                            bool side=Mathf.Abs(Mathf.Abs(local.x)-6.1f)<.0005f;
                            if(!end && !side)continue;
                            var offset=((end?sheet.forward*Mathf.Sign(local.z):Vector3.zero)+(side?sheet.right*Mathf.Sign(local.x):Vector3.zero)).normalized*.002f;
                            edge=SameFloor(floor,surfaces,point-offset) && SameFloor(floor,surfaces,point+offset);
                            if(edge)break;
                        }
                        if(!edge)throw new InvalidDataException($"足元の描画と衝突が一致しません。東 {x:F3} m、北 {z:F3} m、{name} の描画高 {highest:F3} m、歩行床高 {support.point.y:F3} m。");
                    }
                    count++;
                }
            }
            return count;
        }
        finally
        {
            foreach (var item in temporary) UnityEngine.Object.DestroyImmediate(item);
            foreach(var mesh in selectedMeshes)UnityEngine.Object.DestroyImmediate(mesh);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 床シートの端を挟む同一座標で、表示面と物理床をそれぞれ鉛直レイで照合します。
    /// 引数は歩行床（MeshCollider）、表示面（List&lt;MeshCollider&gt;）、測定点（Vector3）です。返り値は一致するときtrue（bool）です。
    /// </summary>
    static bool SameFloor(MeshCollider floor,List<MeshCollider> surfaces,Vector3 point)
    {
        var ray=new Ray(point,Vector3.down);float high=float.NegativeInfinity;
        foreach(var surface in surfaces)
            if(surface.Raycast(ray,out var visible,20f) && visible.normal.y>.0001f)high=Mathf.Max(high,visible.point.y);
        return floor.Raycast(ray,out var support,20f) && Mathf.Abs(high-support.point.y)<=.035f;
    }

    /// <summary>
    /// 元の測量区画にある南東護岸、二室の入口と全面のシートを検査し、新しい床との重複を調べます。
    /// 引数は既存の精密測量区画の歩行床（MeshCollider）です。返り値はありません（void）。
    /// </summary>
    static void VerifyExtension(MeshCollider floor)
    {
        float previous=2f;
        for(float s=2f;s<ToyosuTerrace.WalkingEnd-.15f;s+=.35f)
        {
            var along=ToyosuTentRoom.Origin+ToyosuTentRoom.Along*s;
            var inland=ToyosuTentRoom.Inland;
            var route=along+inland*(4.8f+s*.00215f);
            var ray=new Ray(route+Vector3.up*12,Vector3.down);
            if(!floor.Raycast(ray,out var hit,15) || hit.normal.y<.90f || Mathf.Abs(previous-hit.point.y)>.10f)
                throw new InvalidDataException($"南東護岸の通路が沿岸 {s:F2} m、東 {route.x:F3}、北 {route.z:F3} で途切れています。");
            previous=hit.point.y;
            if(floor.Raycast(new Ray(along+inland*(-.40f+s*.00215f)+Vector3.up*12,Vector3.down),out var sea,15))
                throw new InvalidDataException($"沿岸 {s:F2} m の海側に歩行床が出ています。");
        }
        foreach(float s in new[]{ToyosuTerrace.WalkingEnd+.16f,43f,50f,75f,120f,250f,374f})
            for(float n=.5f;n<59f;n+=1.45f)
            {
                var p=ToyosuTentRoom.Origin+ToyosuTentRoom.Along*s+ToyosuTentRoom.Inland*n;
                if(floor.Raycast(new Ray(p+Vector3.up*20f,Vector3.down),out var outside,24f))
                    throw new InvalidDataException($"既存の精密床が延伸区間に重複しています。沿岸 {s:F2} m、奥行 {n:F2} m。");
            }

        // ----------------------------------------
        for(int index=0;index<2;index++)
        {
            var room=ToyosuTentRoom.Get(index);
            if(!room.Interior.isTrigger || room.Interior.size.x<11.8f || room.Interior.size.z<7.8f)
                throw new InvalidDataException($"談話テント {index+1} の室内寸法が異なります。");
            for(float x=-5.8f;x<5.9f;x+=.35f)
                for(float z=-3.8f;z<3.9f;z+=.35f)
                {
                    var p=room.Root.TransformPoint(new Vector3(x,.4f,z));
                    if(!floor.Raycast(new Ray(p,Vector3.down),out var hit,.5f) || Mathf.Abs(hit.point.y-room.Root.position.y)>.012f)
                        throw new InvalidDataException($"談話テント {index+1} の床に欠けか貫通があります。{p}");
                }
            foreach(var wall in room.Root.GetComponentsInChildren<BoxCollider>().Where(c=>c.name=="入口脇の側幕" || c.name=="奥幕の当たり" || c.name=="側幕の当たり"))
                foreach(float x in new[]{-.94f,0f,.94f})
                {
                    var from=room.Root.TransformPoint(new Vector3(x,.96f,-5.0f));
                    if(wall.Raycast(new Ray(from,room.Root.forward),out var hit,2.7f))
                        throw new InvalidDataException($"談話テント {index+1} の入口が {wall.name} で塞がれています。");
                }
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
        if (inside && (!hit || contact.normal.y <= .0001f))
            throw new InvalidDataException($"陸側の歩行面が欠けています。東 {origin.x:F3} m、北 {origin.z:F3} m、境界から内側 {clearance:F3} m。");
        if (!inside && hit)
            throw new InvalidDataException($"歩行面が範囲外にあります。東 {origin.x:F3} m、北 {origin.z:F3} m、境界から外側 {-clearance:F3} m、床標高 {contact.point.y:F3} m。");
        if (inside) landCount++;
        else outsideCount++;
    }
}

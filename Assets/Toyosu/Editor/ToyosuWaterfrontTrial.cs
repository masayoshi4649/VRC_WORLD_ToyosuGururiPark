using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Components;

/// <summary>富士見橋側の折れ点から豊洲公園側の終端まで、公開シーンの実際の当たり判定で歩行します。</summary>
internal static class ToyosuWaterfrontTrial
{
    /// <summary>
    /// 遊歩道の中心を通り、実スポーンから南東端に進んで北東端まで往復する道順を作ります。
    /// 引数はありません。返り値は通過点を順に収めた一覧（List&lt;Vector3&gt;）です。
    /// </summary>
    private static List<Vector3> Route()
    {
        var quay = ToyosuWalkArea.NorthQuay;
        var spawn = Object.FindObjectOfType<VRCSceneDescriptor>().spawns[0];
        var southCorner = ToyosuTentRoom.Origin + ToyosuTentRoom.Inland * 4.8f;
        const float southDistance = 375.35f - 2f;
        var southEnd = southCorner + ToyosuTentRoom.Along * southDistance
            + ToyosuTentRoom.Inland * (southDistance * .00215f);
        var route = new List<Vector3> { spawn.position, southCorner, southEnd, southCorner };
        var northPath = new List<Vector3>();
        float length = 0f;
        for (int i = 0; i < quay.Length; i++)
        {
            var approach = (quay[i] - quay[Mathf.Max(0, i - 1)]).normalized;
            var departure = (quay[Mathf.Min(i + 1, quay.Length - 1)] - quay[i]).normalized;
            if (i == 0) approach = departure;
            if (i == quay.Length - 1) departure = approach;
            var inward = Vector3.Cross(Vector3.up, (approach + departure).normalized);
            var center = quay[i] + inward * (2.6f / Vector3.Dot(inward, Vector3.Cross(Vector3.up, approach)));
            if (i == quay.Length - 1) center -= approach * 2f;
            northPath.Add(center);
            if (i > 0) length += Vector3.Distance(quay[i], quay[i - 1]);
        }
        var toyosuPark = new Vector3(1453.364f, 0f, 1169.760f);
        if (northPath.Count < 2 || Mathf.Abs(length - 1882.1f) > 20f
            || Vector3.Distance(quay[quay.Length - 1], toyosuPark) > 10f)
            throw new InvalidDataException("豊洲公園側の終端までの護岸が不足しています。");
        route.AddRange(northPath);
        for (int i = northPath.Count - 2; i >= 0; i--) route.Add(northPath[i]);
        route.Add(spawn.position);
        return route;
    }

    // ----------------------------------------

    /// <summary>
    /// 歩行中の足元でトリガーを除いた物理床に接地していることを調べます。
    /// 引数は足付近の位置（Vector3）と許容する床の高低差（float、m）です。返り値はありません（void）。
    /// </summary>
    private static void CheckGround(Vector3 feet, float tolerance)
    {
        if (!Physics.Raycast(feet + Vector3.up * .66f, Vector3.down, out var hit, 1.5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            || hit.normal.y < .70f || Mathf.Abs(hit.point.y - feet.y) > tolerance)
            throw new InvalidDataException($"遊歩道の足元が途切れています。東{feet.x:F2}、北{feet.z:F2}、足裏高{feet.y:F2}m。");
    }

    /// <summary>
    /// 新しい外周を東西方向に横切り、両端のすぐ外と内側全面で、歩行地形の有無を調べます。
    /// 引数はありません。返り値はありません（void）。橋、柵、樹冠、施設の屋根は判定対象から外します。
    /// </summary>
    private static void CheckFootprint()
    {
        var floors = Object.FindObjectsOfType<MeshCollider>().Where(c =>
            c.name == "赤枠内の歩行面" || c.name == "先端の両翼と護岸を結ぶ歩行面"
            || c.name == "富士見橋手前までの実測地盤" || c.name.StartsWith("北東護岸の地表・", System.StringComparison.Ordinal)).ToArray();
        if (floors.Length < 4 || floors.Any(c => !c.enabled || c.isTrigger || !c.sharedMesh))
            throw new InvalidDataException("拡張区間で歩行者を支える地盤が不足しています。");
        foreach (var floor in floors.Where(c => c.name.StartsWith("北東護岸の地表・", System.StringComparison.Ordinal)))
        {
            var visible = floor.GetComponent<MeshFilter>();
            if (!visible || visible.sharedMesh != floor.sharedMesh || !floor.GetComponent<MeshRenderer>().enabled)
                throw new InvalidDataException(floor.name + "の表示と実際の地形が一致していません。");
        }
        var outline = ToyosuWalkArea.Boundary;
        var crossings = new List<float>();
        float north = outline.Max(p => p.z);
        int count = 0;
        for (float z = outline.Min(p => p.z) + .37f; z < north; z += 3f)
        {
            crossings.Clear();
            for (int i = 0; i < outline.Length; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Length];
                if ((a.z > z) != (b.z > z))
                    crossings.Add(a.x + (b.x - a.x) * ((z - a.z) / (b.z - a.z)));
            }
            crossings.Sort();
            for (int j = 0; j + 1 < crossings.Count; j += 2)
            {
                float west = crossings[j], east = crossings[j + 1];
                for (float x = west + .65f; x < east - .4f; x += 2.5f)
                {
                    ProbeFootprint(floors, x, z, true);
                    count++;
                }
                if (j == 0 || west - crossings[j - 1] > 1.3f) ProbeFootprint(floors, west - .65f, z, false);
                if (j + 2 == crossings.Count || crossings[j + 2] - east > 1.3f) ProbeFootprint(floors, east + .65f, z, false);
            }
        }
        Debug.Log($"遊歩道と芝地の外周内を{count}地点で確認し、各横断の外側に歩行床がないことを検査しました。");
    }

    /// <summary>
    /// 指定した平面位置で地形専用の三角形にレイを当て、屋根や取付物による誤検出を避けます。
    /// 引数は地形（MeshCollider[]）、東・北距（float）、路面を期待するか（bool）です。返り値はありません（void）。
    /// </summary>
    private static void ProbeFootprint(MeshCollider[] floors, float x, float z, bool inside)
    {
        var ray = new Ray(new Vector3(x, 25f, z), Vector3.down);
        foreach (var floor in floors)
        {
            if (!floor.Raycast(ray, out var hit, 26f) || hit.normal.y <= .001f) continue;
            if (inside) return;
            throw new InvalidDataException($"歩行地形が拡張外周を越えています。{floor.name}、東{x:F3}、北{z:F3}m。");
        }
        if (inside) throw new InvalidDataException($"拡張外周の内側に歩行地形がありません。東{x:F3}、北{z:F3}m。");
    }

    // ----------------------------------------

    /// <summary>
    /// 保存されたワールドで人の寸法の身体を順次移動し、旧境界を越え、道の両脇にも路面があることを確かめます。
    /// 引数はありません。返り値はありません（void）。通行できない位置で例外を送出します。
    /// </summary>
    internal static void Verify()
    {
        CheckFootprint();
        var route = Route();
        var actor = new GameObject("豊洲公園と富士見橋側を往復する歩行者") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            actor.transform.position = route[0];
            var body = actor.AddComponent<CharacterController>();
            body.height = 1.70f;
            body.radius = .25f;
            body.center = Vector3.up * .85f;
            body.stepOffset = .23f;
            body.slopeLimit = 48f;
            body.skinWidth = .015f;
            body.minMoveDistance = 0f;
            Physics.SyncTransforms();

            // ----------------------------------------
            float walked = 0f;
            int crossSections = 0;
            const float stride = .20f;
            for (int i = 1; i < route.Count; i++)
            {
                var leg = Vector3.ProjectOnPlane(route[i] - route[i - 1], Vector3.up);
                var side = Vector3.Cross(Vector3.up, leg.normalized);
                int limit = Mathf.CeilToInt(leg.magnitude / stride) + 32;
                for (int step = 0; step < limit; step++)
                {
                    var before = actor.transform.position;
                    var delta = Vector3.ProjectOnPlane(route[i] - before, Vector3.up);
                    if (delta.magnitude < .045f) break;
                    body.Move(Vector3.ClampMagnitude(delta, stride));
                    body.Move(Vector3.down * .18f);
                    var feet = actor.transform.position;
                    CheckGround(feet, .12f);
                    if (step % 5 == 0)
                    {
                        CheckGround(feet - side * 1.0f, .22f);
                        CheckGround(feet + side * 1.0f, .22f);
                        crossSections++;
                    }
                    walked += Vector3.ProjectOnPlane(feet - before, Vector3.up).magnitude;
                    if (step + 1 == limit && Vector3.ProjectOnPlane(route[i] - feet, Vector3.up).magnitude >= .045f)
                        throw new InvalidDataException($"遊歩道の第{i}区間が塞がれています。東{feet.x:F2}、北{feet.z:F2}m。");
                }
            }
            Debug.Log($"スポーンから富士見橋側、豊洲公園側の両終端を通って戻りました。物理歩行{walked:F1}m、路面の横断検査{crossSections}地点。");
        }
        finally
        {
            Object.DestroyImmediate(actor);
        }
    }
}

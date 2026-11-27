using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

/// <summary>夜の走行映像と測量色を基に、北東護岸の柵・浮環・腰掛けと両岸の園灯を配置します。</summary>
internal static partial class ToyosuPromenadeFixtures
{
    const float RailInset = .18f;
    const float LampSpacing = 26f;
    static readonly Vector3 Up = Vector3.up;
    internal const string BenchSeatPrefix = "水辺の独立ベンチ ";
    internal static readonly float[][] BenchSites=JObject.Parse(File.ReadAllText("Survey/護岸の立体園路.json"))
        ["下段の独立ベンチ"].ToObject<float[][]>();

    /// <summary>
    /// 既存の護岸柵の先から豊洲公園までを実測水際に沿ってつなぎます。
    /// 引数 root（Transform）は測量原点の親です。返り値はありません。
    /// </summary>
    internal static void Build(Transform root)
    {
        var coast = ToyosuWalkArea.NorthQuay;
        var axis = (coast[1] - coast[0]).normalized;
        var terrain = root.GetComponentsInChildren<MeshCollider>()
            .Where(c => c.name.StartsWith("北東護岸の地表・", System.StringComparison.Ordinal)).ToArray();
        if (terrain.Length == 0) throw new InvalidDataException("北東護岸の設備の接地に使う測量地形がありません。");
        Physics.SyncTransforms();
        var fenceRoot = new GameObject("北東護岸の実物柵").transform;
        fenceRoot.SetParent(root, false);
        var template = new Dictionary<int, GameObject>();
        var steel = ToyosuWorld.SurfaceMaterial("塗装鋼の柵");
        steel.enableInstancing = true;
        var fixtures = new ToyosuMesh();
        var planks = new ToyosuMesh();
        var lenses = new ToyosuMesh();
        var halos = new ToyosuMesh();
        var orange = new ToyosuMesh();
        var white = new ToyosuMesh();

        // ----------------------------------------
        // 各折れ点で両側の上桟を同一点に合わせ、既存柵の最後の支柱を共用します。
        for (int i = 1; i < coast.Length - 1; i++)
        {
            var edge = (coast[i + 1] - coast[i]).normalized;
            var right = Vector3.Cross(Up, edge);
            var a = RailPoint(coast, i);
            var b = RailPoint(coast, i + 1);
            float length = Vector3.Distance(a, b);
            int bays = Mathf.Max(1, Mathf.RoundToInt(length / 2f));
            for (int first = 0; first < bays; first += 8)
            {
                int count = Mathf.Min(8, bays - first);
                var start = Vector3.Lerp(a, b, (float)first / bays);
                var end = Vector3.Lerp(a, b, (float)(first + count) / bays);
                // 終端の横断線ではその手前の地表を採り、連結点の水平位置を保ちます。
                start.y = i == 1 && first == 0 ? 2f : Ground(terrain, start + edge * .002f);
                end.y = Ground(terrain, end - edge * .002f);
                if (!template.TryGetValue(count, out var source))
                {
                    source = FencePanel(count).Save(fenceRoot, "北東護岸の格子柵・" + count + "区画", steel, true);
                    template.Add(count, source);
                }
                else source = Object.Instantiate(source, fenceRoot);
                var direction = end - start;
                source.name = "護岸柵　" + Mathf.RoundToInt(Vector3.Dot(start - coast[0], axis)) + "m";
                source.transform.SetPositionAndRotation(start, Quaternion.LookRotation(direction, Up));
                source.transform.localScale = new Vector3(1f, 1f, direction.magnitude / (2f * count));
            }

            // ----------------------------------------
            // 設備間隔は映像からの近似。直線方向の距離を共通にし、二つの護岸の折れでも列を保ちます。
            float s0 = Vector3.Dot(coast[i] - coast[0], axis);
            float s1 = Vector3.Dot(coast[i + 1] - coast[0], axis);
            if (s1 <= s0) continue;
            for (int k = Mathf.CeilToInt(s0 / LampSpacing); k * LampSpacing < s1; k++)
            {
                var shore = Vector3.Lerp(coast[i], coast[i + 1], (k * LampSpacing - s0) / (s1 - s0));
                var basePoint = shore + right * 9f;
                // 豊洲公園寄りでは細い下段に面した擁壁の灯を使います。市場桟橋へ渡る上空通路は空けます。
                float station = k * LampSpacing;
                if (station >= 1538f && station <= 1740f)
                    WallLamp(shore, edge, right, terrain, fixtures, lenses, halos);
                else if (station < 251f || station > 270f)
                {
                    if (station > 1538f) basePoint = shore + right * 3.8f;
                    basePoint.y = Ground(terrain, basePoint);
                    Lamp(basePoint, edge, right, fixtures, lenses, halos);
                }
                // 02分30秒、05分15秒、06分15秒の浮環。柵の陸側へ掛けます。
                if (k % 6 == 2)
                {
                    var ring = shore + right * (RailInset + .095f);
                    ring.y = Ground(terrain, ring) + .68f;
                    Lifebuoy(ring, edge, orange, white);
                }
            }
        }

        // ----------------------------------------
        UpperLights(coast[0], axis, terrain, fixtures, lenses, halos);

        // ----------------------------------------
        // 07分15秒の芝階段の豊洲側、08分07秒と08分37秒の桟橋両側に芝下のベンチが並んでいます。
        var inland=Vector3.Cross(Up,axis);
        var benchSeats=new GameObject("遊歩道の独立ベンチの着席位置").transform;
        benchSeats.SetParent(root,false);
        for(int i=0;i<BenchSites.Length;i++)
        {
            var site=BenchSites[i];
            var foot=coast[0]+axis*site[0]+inland*site[1];
            foot.y=Ground(terrain,foot);
            Bench(foot,axis,inland,fixtures,planks);
            for(int slot=0;slot<2;slot++)
                ToyosuTerrace.Seat(benchSeats,BenchSeatName(i,slot),BenchSeat(foot,axis,inland,slot),-inland,.46f);
        }
        fixtures.Save(root, "北東護岸の園灯とベンチの脚", steel, true);
        var benchWood=new Material(ToyosuWorld.SurfaceMaterial("段床の長尺板"));
        benchWood.SetColor("_Color",new Color(.53f,.62f,.67f));
        planks.Save(root, "芝法面下のベンチの板", ToyosuWorld.Store(benchWood,"法面下のベンチの濃色板"), true);
        orange.Save(root, "北東護岸の救命浮環", ToyosuWorld.SurfaceMaterial("救命浮環"));
        white.Save(root, "北東護岸の浮環の反射帯", ToyosuWorld.SurfaceMaterial("浮環の反射帯"));
        var lamp = new Material(Shader.Find("Toyosu/ParkFinish"));
        lamp.SetColor("_Color", new Color(.96f, .95f, .86f));
        lamp.SetFloat("_Emission", 1.65f);
        var lampMaterial = ToyosuWorld.Store(lamp, "北東護岸の白色園灯");
        lenses.Save(root, "北東護岸の園灯の発光面", lampMaterial);
        var glow = new Material(Shader.Find("豊洲/園灯の光芒"));
        glow.SetFloat("_Promenade",1f);
        var glowMaterial = ToyosuWorld.Store(glow, "北東護岸の園灯の光芒");
        halos.Save(root, "北東護岸の園灯の光芒", glowMaterial);
        SouthLights(root, steel, lampMaterial, glowMaterial);
    }

    // ----------------------------------------

    /// <summary>
    /// 護岸の笠石の陸側へ柵を寄せ、角では二つの辺のオフセット線の交点を返します。
    /// 引数 coast（Vector3[]）は水際、index（int）は頂点番号です。返り値（Vector3）は柵の平面位置です。
    /// </summary>
    static Vector3 RailPoint(Vector3[] coast, int index)
    {
        var incoming = (coast[index] - coast[index - 1]).normalized;
        var outgoing = index + 1 == coast.Length ? incoming : (coast[index + 1] - coast[index]).normalized;
        var normal = Vector3.Cross(Up, (incoming + outgoing).normalized);
        return coast[index] + normal * (RailInset / Vector3.Dot(normal, Vector3.Cross(Up, incoming)));
    }

    /// <summary>
    /// 園灯や柵が擁壁や橋桁の上に浮かないよう、実測の歩行地表だけで接地高を求めます。
    /// 引数 terrain（MeshCollider[]）は地形区画、point（Vector3）は平面位置です。返り値（float）は標高です。
    /// </summary>
    static float Ground(MeshCollider[] terrain, Vector3 point)
    {
        var ray = new Ray(new Vector3(point.x, 24f, point.z), Vector3.down);
        foreach (var patch in terrain)
        {
            if (patch.bounds.IntersectRay(ray) && patch.Raycast(ray, out var hit, 32f))
                return hit.point.y;
        }
        throw new InvalidDataException("護岸の実測地表に設備を接地できません。位置 " + point);
    }

    /// <summary>
    /// 既存の実測柵と同じ高さ・格子幅を持つ部材を、複数の区間で共用できるよう原点から生成します。
    /// 引数 count（int）は二メートルの区画数です。返り値（ToyosuMesh）は描画と衝突で共用する格子です。
    /// </summary>
    static ToyosuMesh FencePanel(int count)
    {
        var metal = new ToyosuMesh();
        var forward = Vector3.forward;
        var right = Vector3.right;
        var end = forward * (count * 2f);
        metal.Tube(Up * 1.10f, end + Up * 1.10f, .031f, 8);
        foreach (float h in new[] { .115f, .96f })
            metal.Box(end * .5f + Up * h, right * .019f, Up * .017f, end * .5f);
        for (int i = 0; i < count; i++)
        {
            var post = forward * ((i + 1) * 2f);
            metal.Box(post + Up * .55f, right * .031f, Up * .55f, forward * .032f);
            metal.Box(post + Up * .021f, right * .065f, Up * .021f, forward * .073f);
            for (int bar = 1; bar < 15; bar++)
                metal.Box(forward * (2f * (i + bar / 15f)) + Up * .535f,
                    right * .011f, Up * .423f, forward * .009f);
        }
        return metal;
    }

    // ----------------------------------------

    /// <summary>
    /// 南東の測量色に写る柱と影から、下段の裾と上段の芝際を約30m間隔で照らす園灯を補います。
    /// 引数 root（Transform）は親、steel・lamp・glow（Material）は支柱・灯具・光芒の共用材です。返り値はありません。
    /// </summary>
    static void SouthLights(Transform root, Material steel, Material lamp, Material glow)
    {
        var ground = root.GetComponentsInChildren<MeshCollider>().Where(c =>
            c.name == "富士見橋手前までの実測地盤" || c.name == "赤枠内の歩行面" || c.name == "先端の両翼と護岸を結ぶ歩行面").ToArray();
        var poles = new ToyosuMesh();
        var lenses = new ToyosuMesh();
        var halos = new ToyosuMesh();
        // 既存下段の最後の柱は沿岸96.7m。中央の大階段の正面は測量色でも下段の列が途切れます。
        var lower = new[] { 105f, 135f, 225f, 255f, 285f, 315f, 345f, 374.6f };
        var positions = new List<Vector2>();
        foreach (float distance in lower)
            positions.Add(new Vector2(distance, 10.4f + distance * .00215f));
        for (float distance = 60f; distance <= 360f; distance += 30f)
            positions.Add(new Vector2(distance, 21.03f + distance * .00265f));
        foreach (var point in positions)
        {
            var foot = ToyosuTentRoom.Origin + ToyosuTentRoom.Along * point.x + ToyosuTentRoom.Inland * point.y;
            foot.y = Ground(ground, foot);
            Lamp(foot, ToyosuTentRoom.Along, ToyosuTentRoom.Inland, poles, lenses, halos);
        }
        poles.Save(root, "富士見橋側の上下の園灯の柱", steel, true);
        lenses.Save(root, "富士見橋側の上下の園灯の発光面", lamp);
        halos.Save(root, "富士見橋側の上下の園灯の光芒", glow);
    }

    // ----------------------------------------

    /// <summary>
    /// 走行映像04分15秒と07分15秒の陸側の園灯を、末広がりの白いカバーと平たい笠で組み立てます。
    /// 引数 foot・along・right（Vector3）は柱脚、護岸方向、陸向き、steel・lens・halo（ToyosuMesh）は出力先、
    /// shaftHeight・radius（float）は柱脚から発光面下端までの高さと笠の半径です。返り値はありません。
    /// </summary>
    static void Lamp(Vector3 foot, Vector3 along, Vector3 right, ToyosuMesh steel, ToyosuMesh lens, ToyosuMesh halo,
        float shaftHeight = 4.34f, float radius = .29f)
    {
        var top = foot + Up * shaftHeight;
        steel.Tube(foot, top, .071f, 8);
        for (int i = 0; i < 10; i++)
        {
            float a = i * Mathf.PI / 5f, b = (i + 1) * Mathf.PI / 5f;
            var u = along * Mathf.Cos(a) + right * Mathf.Sin(a);
            var v = along * Mathf.Cos(b) + right * Mathf.Sin(b);
            var rim = top + Up * .20f;
            lens.Quad(top + u * .11f, top + v * .11f, rim + v * (radius-.02f), rim + u * (radius-.02f), u + v);
            steel.Quad(rim + u * radius, rim + v * radius, rim + Up * .045f, rim + Up * .045f, Up);
        }
        Glow(top + Up * .12f, halo);
    }

    /// <summary>
    /// 走行映像03分15秒の壁付灯を、低い遊歩道から約2m上の測量断面に取り付けます。
    /// 引数 shore・along・right（Vector3）は水際と横断の基準、terrain（MeshCollider[]）は地表、steel・lens・halo（ToyosuMesh）は出力先です。返り値はありません。
    /// </summary>
    static void WallLamp(Vector3 shore, Vector3 along, Vector3 right, MeshCollider[] terrain,
        ToyosuMesh steel, ToyosuMesh lens, ToyosuMesh halo)
    {
        var road = shore + right * 3.8f;
        road.y = Ground(terrain, road);
        float target = road.y + 2.18f;
        float previous = road.y;
        for (float offset = 4.05f; offset <= 15f; offset += .25f)
        {
            float height = Ground(terrain, shore + right * offset);
            if (height >= target)
            {
                float face = offset - .25f + .25f * Mathf.InverseLerp(previous, height, target);
                var bracket = shore + right * face + Up * target;
                var head = bracket - right * .28f;
                steel.Box((head + bracket) * .5f, along * .04f, Up * .04f, right * .16f);
                steel.Box(head, along * .15f, Up * .047f, right * .11f);
                var diffuser = head - Up * .055f;
                lens.Box(diffuser, along * .135f, Up * .023f, right * .098f);
                Glow(diffuser, halo);
                return;
            }
            previous = height;
        }
        Lamp(road, along, right, steel, lens, halo);
    }

    /// <summary>
    /// 遠くから見える園灯の光芒を、左右の目から同じ灯心に見える共有シェーダーへ渡します。
    /// 引数 center（Vector3）は発光位置、halo（ToyosuMesh）は出力先です。返り値はありません。
    /// </summary>
    static void Glow(Vector3 center, ToyosuMesh halo)
    {
        var x = Vector3.right * .88f;
        var y = Up * .88f;
        halo.Quad(center - x - y, center + x - y, center + x + y, center - x + y, Vector3.forward, 1, 1);
    }

    /// <summary>
    /// 二本の脚で座面と背板を支えるベンチを、通路と平行に置きます。
    /// 引数 foot・along・right（Vector3）は接地位置・長手・陸向き、steel・wood（ToyosuMesh）は脚と板です。返り値はありません。
    /// </summary>
    static void Bench(Vector3 foot, Vector3 along, Vector3 right, ToyosuMesh steel, ToyosuMesh wood)
    {
        foreach (float offset in new[] { -.62f, .62f })
        {
            var leg = foot + along * offset;
            steel.Box(leg+Up*.025f,along*.048f,Up*.025f,right*.235f);
            steel.Tube(leg-right*.175f+Up*.044f,leg-right*.095f+Up*.391f,.028f,8);
            steel.Tube(leg+right*.178f+Up*.044f,leg+right*.118f+Up*.391f,.028f,8);
            steel.Box(leg+Up*.388f,along*.046f,Up*.022f,right*.218f);
            steel.Tube(leg + right * .19f + Up * .36f, leg + right * .26f + Up * .85f, .025f, 8);
        }
        for (int i = 0; i < 4; i++)
            wood.Box(foot + Up * .43f + right * ((i - 1.5f) * .111f), along * .93f, Up * .03f, right * .051f);
        for (int i = 0; i < 3; i++)
            wood.Box(foot + right * (.202f + i * .012f) + Up * (.62f + i * .085f), along * .93f, Up * .036f, right * .027f);
    }

    /// <summary>
    /// 独立ベンチの位置番号と座る側から、一意の座席名を作ります。
    /// 引数はベンチ番号・席番号（int、ゼロ始まり）。返り値は座席名（string）です。
    /// </summary>
    static string BenchSeatName(int bench,int slot) => BenchSeatPrefix+(bench+1).ToString("00")+"・"+(slot+1)+"番";

    /// <summary>
    /// 二人の腰を90cm離し、正面からの操作と膝先に余裕のある２枚目の板に合わせます。
    /// 引数は接地位置・長手・陸向き（Vector3）、席番号（int）。返り値は座面の世界位置（Vector3）です。
    /// </summary>
    static Vector3 BenchSeat(Vector3 foot,Vector3 axis,Vector3 inland,int slot) =>
        foot+axis*(slot==0 ? -.46f : .46f)-inland*.0555f+Up*.46f;

    /// <summary>
    /// 全独立ベンチの２席の間隔・向き・座面位置を歩道の設計位置と照合します。
    /// 引数はシーンにある該当の座席（Transform[]）。返り値はありません（void）。
    /// </summary>
    internal static void VerifyBenches(Transform[] seats)
    {
        if(seats.Length!=BenchSites.Length*2)throw new InvalidDataException("下段遊歩道のベンチが二人掛けになっていません。");
        var map=seats.ToDictionary(s=>s.name);
        var axis=(ToyosuWalkArea.NorthQuay[1]-ToyosuWalkArea.NorthQuay[0]).normalized;
        var inland=Vector3.Cross(Up,axis);
        for(int i=0;i<BenchSites.Length;i++)
        {
            var site=BenchSites[i];
            var foot=ToyosuWalkArea.NorthQuay[0]+axis*site[0]+inland*site[1];
            for(int slot=0;slot<2;slot++)
            {
                var expected=BenchSeat(foot,axis,inland,slot);
                if(!map.TryGetValue(BenchSeatName(i,slot),out var s) || Vector3.Angle(s.forward,-inland)>.15f ||
                    Vector3.ProjectOnPlane(s.position-expected,Up).magnitude>.012f)
                    throw new InvalidDataException(BenchSeatName(i,slot)+"が実際の板の位置または向きと一致しません。");
            }
        }
    }

    /// <summary>
    /// 海側の縦格子に映る橙色の浮環と四つの反射帯を連ねます。
    /// 引数 center・along（Vector3）は中心・護岸方向、orange・white（ToyosuMesh）は色別の出力先です。返り値はありません。
    /// </summary>
    static void Lifebuoy(Vector3 center, Vector3 along, ToyosuMesh orange, ToyosuMesh white)
    {
        for (int i = 0; i < 32; i++)
        {
            float a = i * Mathf.PI / 16f, b = (i + 1) * Mathf.PI / 16f;
            var p = center + .225f * (along * Mathf.Cos(a) + Up * Mathf.Sin(a));
            var q = center + .225f * (along * Mathf.Cos(b) + Up * Mathf.Sin(b));
            (i % 8 < 2 ? white : orange).Tube(p, q, .060f, 8);
        }
    }
}

using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 湾岸の都市模型を公園の地理原点に配置します。
/// </summary>
public static class ToyosuSkyline
{
    /// <summary>
    /// 専用インポーターで生成した都市模型をシーンの親オブジェクトに追加します。
    /// 引数 parent（Transform 型）は現地座標の原点にある親です。
    /// 返り値は GameObject 型の遠景ルートです。
    /// </summary>
    public static GameObject Build(Transform parent)
    {
        const string path = "Assets/Toyosu/Skyline/湾岸の都市模型.toyosubay";
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (model == null)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        if (model == null)
            throw new InvalidDataException("湾岸の都市模型を読み込めません。");
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
        instance.name = model.name;
        const string detailPath = "Assets/Toyosu/Skyline/地物の外装/建物と橋の実形状.toyosudetail";
        var details = AssetDatabase.LoadAssetAtPath<GameObject>(detailPath);
        if (details == null)
        {
            AssetDatabase.ImportAsset(detailPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            details = AssetDatabase.LoadAssetAtPath<GameObject>(detailPath);
        }
        if (details == null) throw new InvalidDataException("市場・住宅・豊洲大橋とスカイツリーの実形状を読み込めません。");
        PrefabUtility.InstantiatePrefab(details, parent);
        var port = AssetDatabase.LoadAssetAtPath<GameObject>(ToyosuPortImporter.Model);
        if (port == null) throw new InvalidDataException("豊洲のドックと街区の詳細模型を読み込めません。");
        var portInstance = (GameObject)PrefabUtility.InstantiatePrefab(port, parent);
        portInstance.name = ToyosuPortImporter.RootName;
        var picnic = AssetDatabase.LoadAssetAtPath<GameObject>(ToyosuPortImporter.Folder + "先端広場の屋根と小施設.toyosuport");
        if (!picnic) throw new InvalidDataException("園の先端の天幕と小施設の実測模型がありません。");
        PrefabUtility.InstantiatePrefab(picnic,parent);
        var east = AssetDatabase.LoadAssetAtPath<GameObject>(ToyosuPortImporter.EastModel);
        if (!east) throw new InvalidDataException("豊洲大橋東の沿岸施設の全周模型がありません。");
        var eastInstance = (GameObject)PrefabUtility.InstantiatePrefab(east, parent);
        ToyosuCafeSeats.Build(parent,eastInstance);
        var edge = AssetDatabase.LoadAssetAtPath<GameObject>(ToyosuPortImporter.Folder + "園路の外縁にある施設.toyosuport");
        if (!edge) throw new InvalidDataException("富士見橋側・市場前・豊洲公園側の外縁施設を読み込めません。");
        PrefabUtility.InstantiatePrefab(edge, parent);
        return instance;
    }

    // ----------------------------------------

    /// <summary>
    /// 保存済みシーンでドックの高さと位置、商業棟の実形状、三つの市場屋根の測量色を照合します。
    /// 引数はありません。返り値はありません（void）。部品・写真・材質が失われた場合は検査に失敗します。
    /// </summary>
    public static void VerifyPort()
    {
        var port = GameObject.Find(ToyosuPortImporter.RootName);
        if (!port) throw new InvalidDataException("豊洲の造船ドックと市場の詳細模型がありません。");
        var parts = port.GetComponentsInChildren<MeshRenderer>();
        var jib = parts.FirstOrDefault(item => item.name == "造船所のクレーン・水平トラス腕" &&
            item.sharedMaterial && item.sharedMaterial.GetFloat("_Mode") == 1f);
        if (!jib || Mathf.Abs(jib.bounds.max.y-28.69f) > .35f ||
            Vector2.Distance(new Vector2(jib.bounds.center.x,jib.bounds.center.z),new Vector2(1349.8f,1420.1f)) > 2.4f ||
            new Vector2(jib.bounds.size.x,jib.bounds.size.z).magnitude < 30f)
            throw new InvalidDataException("ドッククレーンのトラス腕が点群の向き・長さ・標高と一致しません。");
        if (!parts.Any(item => item.name == "ドック入口の跳ね橋" && item.bounds.max.y > 16f) ||
            !parts.Any(item => item.name.Contains("04f60cd9") && item.sharedMaterial.shader.name == "豊洲/地物別の夜景" &&
                item.sharedMaterial.mainTexture &&
                item.GetComponent<MeshFilter>().sharedMesh.vertexCount > 1000))
            throw new InvalidDataException("ドックの跳ね橋またはららぽーとの外装写真付き模型がありません。");
        var walkway = parts.FirstOrDefault(item => item.name == "市場のタワーブリッジ・床桁と手すり");
        if (!walkway || Vector2.Distance(new Vector2(walkway.bounds.size.x,walkway.bounds.size.z),Vector2.zero) < 62f ||
            Mathf.Abs(walkway.bounds.max.y - 29.6f) > .5f ||
            !parts.Any(item => item.name == "市場のタワーブリッジ・金色の縁照明") ||
            !parts.Any(item => item.name == "市場のタワーブリッジ・透けるガラス手すり") ||
            !parts.Any(item => item.name == "仲卸棟の銀色の水平ルーバー" && item.bounds.size.x > 160f) ||
            !parts.Any(item => item.name == "ドックと豊洲公園の実測された園路と植栽地" && item.sharedMaterial.mainTexture) ||
            !parts.Any(item => item.name == "東京湾岸の広葉樹・実測樹冠") ||
            !parts.Any(item => item.name == "商業棟の公園側・庇下の照明とガラス入口"))
            throw new InvalidDataException("市場の高架歩廊の測量寸法、または旧造船所の足元にある部材を確認できません。");
        var shore = parts.FirstOrDefault(item => item.name == "直線護岸・水下まで連続する石張り");
        if (!shore || shore.bounds.min.y > -1f || shore.bounds.size.z < 455f ||
            !parts.Any(item => item.name == "豊洲公園の実測植込み・道路沿いの低木"))
            throw new InvalidDataException("豊洲公園の水際・植込みまたは岸壁の海面下までの閉じ方を確認できません。");
        var roofs = parts.Where(item => item.name.StartsWith("市場の緑化屋根・採光帯・設備面・")).ToArray();
        if (roofs.Length != 3 || roofs.Any(item => !item.sharedMaterial.mainTexture) ||
            !parts.Any(item => item.name == "水産仲卸売場棟の庇・横連窓・目地") ||
            parts.Count(item => item.name.StartsWith("塔屋の屋根縁・")) < 4)
            throw new InvalidDataException("三街区の屋根・市場の晴海運河側外壁・住宅の屋根照明を検証できません。");
        foreach (var part in parts)
            if (!part.sharedMaterial || !part.sharedMaterial.shader.isSupported)
                throw new InvalidDataException("建築景観の材質を描画できません。" + part.name);
        var picnic = GameObject.Find("先端広場の屋根と小施設");
        var openRoofs = picnic ? picnic.transform.Find("先端広場の四脚の日よけ・開いた白い布屋根") : null;
        var shade = picnic ? picnic.transform.Find("円形広場の実測された八角の日よけ") : null;
        if (!openRoofs || openRoofs.GetComponent<MeshFilter>().sharedMesh.vertexCount != 8*4*3 ||
            !shade || shade.GetComponent<MeshFilter>().sharedMesh.vertexCount != 8*3 ||
            picnic.GetComponentsInChildren<MeshCollider>().Count(item=>item.name.StartsWith("広場の常設小施設・")) != 3)
            throw new InvalidDataException("先端の開放天幕八基、円形広場の八角ひさし、常設小施設三棟が揃っていません。");
        var east = GameObject.Find(ToyosuPortImporter.EastName);
        var edge = GameObject.Find("園路の外縁にある施設");
        var edgeWalls = edge ? edge.GetComponentsInChildren<MeshCollider>() : null;
        if (edgeWalls == null || edgeWalls.Length != 14 || edgeWalls.Sum(wall => wall.sharedMesh.vertexCount / 3) != 318)
            throw new InvalidDataException("園路の外縁14地物の写真付きの屋根・側面が不足しています。");
        if (!east) throw new InvalidDataException("新豊洲の沿岸施設の全周模型がありません。");
        var walls = east.GetComponentsInChildren<MeshCollider>().Where(wall => !wall.name.StartsWith("沿岸の足場・")).ToArray();
        int eastFaces = walls.Sum(wall => wall.sharedMesh ? wall.sharedMesh.vertexCount / 3 : 0);
        if (eastFaces != 3607)
            throw new InvalidDataException($"沿岸の実写面数は{eastFaces}面、衝突区画は{walls.Length}個です。受取窓三棟と工房の軒の開口を反映した3607面を照合してください。");
        foreach (string landmark in new[] { "劇場・豊洲ピット", "展示施設・クレヴィアベース東京" })
        {
            var wall = walls.FirstOrDefault(part => part.name == landmark);
            float meters = wall && wall.sharedMesh ? wall.sharedMesh.bounds.size.y : 0f;
            float expected = landmark == "劇場・豊洲ピット" ? 20.27f : 15.83f;
            if (Mathf.Abs(meters - expected) > .20f)
                throw new InvalidDataException($"{landmark}の外壁高は{meters:F2}m、原典と測量からの期待値は{expected:F2}mです。");
        }
        foreach (var wall in walls)
            if (!wall.GetComponent<MeshRenderer>().sharedMaterial.mainTexture)
                throw new InvalidDataException("沿岸の実写外装画像がありません。" + wall.name);
        var eastParts = east.GetComponentsInChildren<MeshRenderer>();
        foreach (string member in new[] { "設備区画の基礎縁・金属建具・水切り", "豊洲ピットの立体館名板",
            "サイタブリアのテラス柱・木のバー", "沿岸の足場・サイタブリアのテラスと階段", "沿岸の足場・受取カウンター腰壁" })
            if (!eastParts.Any(part => part.name == member && part.GetComponent<MeshFilter>().sharedMesh))
                throw new InvalidDataException("沿岸施設の個別部材がありません。" + member);
        Debug.Log("豊洲の造船ドック・跳ね橋・住宅と商業街区・三街区の市場屋根と水際の外装を照合しました。");
    }
}


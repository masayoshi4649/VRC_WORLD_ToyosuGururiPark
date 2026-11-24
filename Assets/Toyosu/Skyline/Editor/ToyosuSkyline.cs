using System.IO;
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
        return instance;
    }
}


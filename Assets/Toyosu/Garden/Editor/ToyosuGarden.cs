using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>ワールドのシーンから実測園内環境を組み込むための入口です。</summary>
public static class ToyosuGarden
{
    const string AssetPath = "Assets/Toyosu/Garden/園内の測量模型.toyosugarden";

    /// <summary>
    /// 芝法面・石段・植樹ますの描画メッシュを、同じ位置に歩行面を作るために取得します。
    /// 引数はありません。返り値は園内の接地する材質のメッシュ一覧（IEnumerable&lt;MeshFilter&gt;）です。
    /// </summary>
    internal static IEnumerable<MeshFilter> WalkingSurfaces()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath);
        if (prefab == null) throw new FileNotFoundException("園内の測量模型が読み込まれていません。", AssetPath);
        foreach (var surface in prefab.GetComponentsInChildren<MeshFilter>())
        {
            if (surface.name == "法面と広場の芝" || surface.name == "翼端の一般階段・スロープ・縁石" ||
                surface.name == "植えます・枝・調度") yield return surface;
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 園内の測量模型と写真から復元した園灯を指定の親の直下に配置します。
    /// 引数はワールドの親（Transform）です。
    /// 返り値はありません。
    /// </summary>
    public static void Build(Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath);
        if (prefab == null) throw new FileNotFoundException("園内の測量模型が読み込まれていません。", AssetPath);
        PrefabUtility.InstantiatePrefab(prefab, parent);
    }
}

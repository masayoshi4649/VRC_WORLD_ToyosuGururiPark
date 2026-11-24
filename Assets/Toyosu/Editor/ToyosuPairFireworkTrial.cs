using System;
using UdonSharpEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>二人用の複製シーンへ花火の実機観測を取り付けます。</summary>
internal static class ToyosuPairFireworkTrial
{
    /// <summary>
    /// 花火の操作盤に計測器を接続します。
    /// 引数はSDKのローカル試験用の複製（Scene）です。返り値はvoidです。
    /// </summary>
    internal static void Attach(Scene scene)
    {
        var fireworks=UnityEngine.Object.FindObjectOfType<ToyosuFireworkShow>();
        if(!fireworks) throw new InvalidOperationException("二人で動作を調べる花火のスイッチがありません。");
        var host=new GameObject("二人での花火の記録");
        SceneManager.MoveGameObjectToScene(host,scene);
        var test=host.AddUdonSharpComponent<ToyosuPairFireworkWitness>();
        test.show=fireworks; test.state=UdonSharpEditorUtility.GetBackingUdonBehaviour(fireworks);
        UdonSharpEditorUtility.CopyProxyToUdon(test);
    }
}

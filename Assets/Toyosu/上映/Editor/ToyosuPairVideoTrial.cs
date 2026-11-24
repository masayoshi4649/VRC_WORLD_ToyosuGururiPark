using System;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.SDKBase;

/// <summary>二人実機上映の観測器を、ローカルビルド用に複製したシーンに設置します。</summary>
public static class ToyosuPairVideoTrial
{
    /// <summary>
    /// 両方の実機で同じ上映を計測する専用の同期オブジェクトを追加します。
    /// 引数 scene（Scene）は試験シーンです。返り値はvoidです。
    /// </summary>
    public static void Attach(Scene scene)
    {
        var control=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<ToyosuVideoController>(true)).Single(deck=>deck.roomId==0);
        if (!control.seek || !control.volume || !control.speaker)
            throw new InvalidOperationException("二人試験にはシークと個別音量を備えた再生盤が必要です。");
        var host=new GameObject("二人だけの上映実測");
        SceneManager.MoveGameObjectToScene(host,scene);
        var witness=host.AddUdonSharpComponent<ToyosuPairVideoWitness>();
        witness.control=control;
        witness.address=new VRCUrl("https://media.w3.org/2010/05/sintel/trailer.mp4");
        witness.secondAddress=new VRCUrl("https://media.w3.org/2010/05/sintel/trailer.mp4?toyosu=2");
        witness.capacityUrls=Enumerable.Range(1,63).Select(i=>new VRCUrl("https://media.w3.org/2010/05/sintel/trailer.mp4?容量検査="+i)).ToArray();
        UdonSharpEditorUtility.CopyProxyToUdon(witness);
        EditorUtility.SetDirty(witness);
    }
}

using System;
using System.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>テントの二人計測を公開シーンから分離してSDKのローカル起動に接続します。</summary>
internal static class ToyosuPairTentTrial
{
    /// <summary>
    /// 複製シーンだけに二人用計測器を配置します。引数 scene（Scene）はSDK試験シーンです。返り値はvoidです。
    /// </summary>
    internal static void Attach(Scene scene)
    {
        var rooms=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<ToyosuTentRooms>(true)).Single();
        if(rooms.rooms.Length!=2 || rooms.videos.Length!=3 || rooms.names.Length!=16)
            throw new InvalidOperationException("計測に使う二室の装置が接続されていません。");
        if(rooms.lockGates==null || rooms.lockGates.Length!=2 || rooms.lockGates.Any(gate=>!gate || gate.isTrigger) ||
            rooms.lockExits==null || rooms.lockExits.Length!=2 || rooms.lockExits.Any(exit=>!exit) ||
            rooms.lockLabels==null || rooms.lockLabels.Length!=2 || rooms.lockLabels.Any(label=>!label))
            throw new InvalidOperationException("施錠試験用の二室の入口衝突または退避位置が接続されていません。");
        var go=new GameObject("二人での談話室の検証");
        SceneManager.MoveGameObjectToScene(go,scene);
        var witness=go.AddUdonSharpComponent<ToyosuPairTentWitness>();
        witness.service=rooms;
        UdonSharpEditorUtility.CopyProxyToUdon(witness);
        EditorUtility.SetDirty(witness);
    }
}

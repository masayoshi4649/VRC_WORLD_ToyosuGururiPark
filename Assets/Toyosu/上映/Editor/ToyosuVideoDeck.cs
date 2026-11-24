using System;
using System.IO;
using UdonSharpEditor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Video.Components.AVPro;
using Object = UnityEngine.Object;

/// <summary>公式SDKのデコーダー・実画面・ステレオスピーカーを空の上映面に接続します。</summary>
public static class ToyosuVideoDeck
{
    const string Sample = "Packages/com.vrchat.worlds/Samples/UdonExampleScene/Prefabs/VideoPlayers/UdonSyncPlayer (AVPro).prefab";

    /// <summary>
    /// 空の画面をAVProの出力先にし、公式プレハブの音声をワールド全域で同音量にします。
    /// 引数 parent（Transform）はシーン親、picture（MeshRenderer）は画面、input（VRCUrlInputField）はURL欄、
    /// status（Text）は状態表示、roomId（int）は視聴室番号です。返り値（ToyosuVideoController）は操作盤に接続する制御です。
    /// </summary>
    public static ToyosuVideoController Build(Transform parent, MeshRenderer picture,VRCUrlInputField input,Text status,int roomId)
    {
        if (!parent || !picture || !picture.sharedMaterial || !input || !status)
            throw new ArgumentException("空の上映面、URL入力欄、状態欄を指定してください。");
        var sample=AssetDatabase.LoadAssetAtPath<GameObject>(Sample);
        if (!sample) throw new FileNotFoundException("SDKのAVPro動画プレハブがありません。",Sample);

        var unit=new GameObject(roomId==0 ? "空の上映・同期と再生" : "テント"+roomId+"の上映・同期と再生");
        unit.transform.SetParent(parent,false);
        var decoder=unit.AddComponent<VRCAVProVideoPlayer>();
        var config=new SerializedObject(decoder);
        config.FindProperty("autoPlay").boolValue=false;
        config.FindProperty("loop").boolValue=false;
        config.FindProperty("maximumResolution").intValue=1080;
        config.FindProperty("EnableAutomaticResync").boolValue=false;
        config.ApplyModifiedPropertiesWithoutUndo();

        // ----------------------------------------
        var screen=picture.gameObject.AddComponent<VRCAVProVideoScreen>();
        var output=new SerializedObject(screen);
        output.FindProperty("videoPlayer").objectReferenceValue=decoder;
        output.FindProperty("materialIndex").intValue=0;
        output.FindProperty("textureProperty").stringValue="_MainTex";
        output.FindProperty("useSharedMaterial").boolValue=true;
        output.ApplyModifiedPropertiesWithoutUndo();

        var speaker=Object.Instantiate(sample.GetComponentInChildren<VRCAVProVideoSpeaker>(true).gameObject,unit.transform);
        speaker.name=roomId==0 ? "上映音声・屋外ステレオ" : "上映音声・テント"+roomId+"専用";
        speaker.transform.localPosition=Vector3.zero;
        var routing=new SerializedObject(speaker.GetComponent<VRCAVProVideoSpeaker>());
        routing.FindProperty("videoPlayer").objectReferenceValue=decoder;
        routing.FindProperty("mode").enumValueIndex=0;
        routing.ApplyModifiedPropertiesWithoutUndo();
        var spatial=speaker.GetComponent<VRCSpatialAudioSource>();
        spatial.EnableSpatialization=false;
        spatial.Gain=0;
        var source=speaker.GetComponent<AudioSource>();
        source.spatialBlend=0;
        source.spatialize=false;
        source.dopplerLevel=0;
        source.panStereo=0;
        source.volume=.76f;
        source.mute=roomId!=0;

        // ----------------------------------------
        var control=unit.AddUdonSharpComponent<ToyosuVideoController>();
        var titleObject=new GameObject("配信元の曲名取得"); titleObject.transform.SetParent(unit.transform,false);
        var titles=titleObject.AddUdonSharpComponent<ToyosuVideoTitles>(); titles.deck=control; control.titleReader=titles;
        UdonSharpEditorUtility.CopyProxyToUdon(titles);
        control.decoder=decoder; control.picture=picture; control.roomId=roomId;
        picture.enabled=roomId==0;
        control.input=input; control.status=status; control.flipVideoY=true;
        UdonSharpEditorUtility.CopyProxyToUdon(control);
        EditorUtility.SetDirty(control);
        return control;
    }
}

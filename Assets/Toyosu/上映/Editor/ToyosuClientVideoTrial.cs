using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UdonSharpEditor;
using VRC.SDK3.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using Object = UnityEngine.Object;

/// <summary>公開用シーンを複製し、実機だけで動く上映試験を SDK のローカルクライアントで実行します。</summary>
public static class ToyosuClientVideoTrial
{
    const string ScenePath = "Assets/Toyosu/豊洲ぐるり公園.unity";
    const string Address = "https://www.youtube.com/watch?v=FTlR26Cf1gE";

    /// <summary>
    /// ローカル試験用の複製に測定器を配置し、Windows デスクトップ用のクライアントを一つ起動します。
    /// 引数はありません。返り値はvoidです。公開用ワールドと出力先は元の状態に保ちます。
    /// </summary>
    public static void Run() { RunTrial(false); }

    /// <summary>
    /// 二台のWindowsクライアントに花火・上映の同期を調べる検証ワールドを起動します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public static void RunPair() { RunTrial(true); }

    // ----------------------------------------

    /// <summary>
    /// 本番シーンの複製に必要な観測器を配置し、SDKへクライアント起動を依頼します。
    /// 引数は二人検証の指定（bool）です。返り値はvoidです。
    /// </summary>
    private static async void RunTrial(bool pair)
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        int clients=VRCSettings.NumClients;
        bool desktop=VRCSettings.ForceNoVR, watch=VRCSettings.WatchWorlds;
        var buildType=VRC_SdkBuilder.ActiveBuildType;
        var previous=VRCSdkControlPanel.window;
        VRCSdkControlPanel panel=null;
        bool hadPath=EditorPrefs.HasKey("VRC_installedClientPath");
        string previousPath=EditorPrefs.GetString("VRC_installedClientPath","");
        string previousBuild=SessionState.GetString("VRC.SDK3.Editor_patToLastBuild","");
        string previousSignature=SessionState.GetString("VRC.SDK3.Editor_worldSignatureLastBuild","");
        string temporary=AssetDatabase.GenerateUniqueAssetPath("Assets/Toyosu/上映/ローカル専用の上映計測.unity");
        bool copied=false;
        int exit=1;
        try
        {
            // SDKが設定した探索先を優先し、必要ならこのPCのSteamライブラリの正式な実行ファイルを使います。
            if (!File.Exists(previousPath))
            {
                string file=Environment.GetEnvironmentVariable("TOYOSU_TEST_CLIENT_PATH");
                if (string.IsNullOrEmpty(file)) file=@"S:\SteamLibrary\steamapps\common\VRChat\VRChat.exe";
                if (!File.Exists(file)) throw new FileNotFoundException("Windows版のVRChat実行ファイルを指定してください。",file);
                VRC.Core.SDKClientUtilities.SetVRCInstallPath(file);
            }
            if (!AssetDatabase.CopyAsset(ScenePath,temporary)) throw new IOException("上映用の一時シーンの複製に失敗しました。");
            copied=true;
            var scene=EditorSceneManager.OpenScene(temporary,OpenSceneMode.Single);
            var control=Object.FindObjectOfType<ToyosuVideoController>();
            if (!control) throw new InvalidOperationException("空の上映装置が見つかりません。");
            if(pair)
            {
                ToyosuPairFireworkTrial.Attach(scene);
                ToyosuPairVideoTrial.Attach(scene);
            }
            else
            {
                var host=new GameObject("ローカルだけの上映観測");
                var test=host.AddUdonSharpComponent<ToyosuLocalVideoWitness>();
                test.control=control; test.address=new VRCUrl(Address);
                test.speaker=control.GetComponentInChildren<AudioSource>(true);
                if (!test.speaker) throw new InvalidOperationException("実機で測定する上映スピーカーがありません。");
                UdonSharpEditorUtility.CopyProxyToUdon(test);
            }
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("上映の一時試験シーンを保存できません。");

            // ----------------------------------------
            if (!previous) panel=ScriptableObject.CreateInstance<VRCSdkControlPanel>();
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder) || !builder.IsValidBuilder(out _))
                throw new InvalidOperationException("VRChatのローカルビルダーを使用できません。");
            VRCSettings.NumClients=pair?2:1; VRCSettings.ForceNoVR=true; VRCSettings.WatchWorlds=false;
            VRC_SdkBuilder.ActiveBuildType=VRC_SdkBuilder.BuildType.Test;
            await builder.BuildAndTest();
            Debug.Log("実機上映の一時バンドルをビルドし、SDKへ新規クライアントの起動を要求しました。");
            exit=0;
        }
        catch (Exception error) { Debug.LogException(error); }
        finally
        {
            VRCSettings.NumClients=clients; VRCSettings.ForceNoVR=desktop; VRCSettings.WatchWorlds=watch;
            VRC_SdkBuilder.ActiveBuildType=buildType;
            SessionState.SetString("VRC.SDK3.Editor_patToLastBuild",previousBuild);
            SessionState.SetString("VRC.SDK3.Editor_worldSignatureLastBuild",previousSignature);
            if (hadPath) EditorPrefs.SetString("VRC_installedClientPath",previousPath); else EditorPrefs.DeleteKey("VRC_installedClientPath");
            if (panel) Object.DestroyImmediate(panel);
            if (previous) VRCSdkControlPanel.window=previous;
            if(copied)
            {
                EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
                AssetDatabase.DeleteAsset(temporary);
            }
            if (Application.isBatchMode) EditorApplication.Exit(exit);
        }
    }
}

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
    /// 一台の公式クライアントでYouTube二曲と直接MP4を入力し、曲名と一覧三行の描画を検査します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void RunTitles() { RunTrial(false,titles:true); }

    /// <summary>
    /// 二台のWindowsクライアントに花火・上映の同期を調べる検証ワールドを起動します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public static void RunPair() { RunTrial(true); }

    /// <summary>
    /// 二台でテントの内外を移動し、実音声設定、名簿、各端末の表示を計測します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public static void RunRooms() { RunTrial(true,true); }

    /// <summary>
    /// 公式クライアント一つを使い、VRChatの実アバターの着席姿勢と木段を比較します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    public static void RunSeats() { RunTrial(false,false,true); }

    /// <summary>
    /// 二人で三か所の壁掛けペンの筆跡と消去を検査します。引数はありません。返り値はvoidです。
    /// </summary>
    public static void RunPens() { RunTrial(true,false,false,true); }

    /// <summary>
    /// 二台の公式Windows端末で水辺案内の転移・人数表示を検査する試験室を開きます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void RunParkGuide() { RunTrial(true, guide: true); }

    // ----------------------------------------

    /// <summary>
    /// 本番シーンの複製に必要な観測器を配置し、SDKへクライアント起動を依頼します。
    /// 引数 pair・rooms・seats・pens・titles・guide（bool）は二人、テント、実着席、筆跡、曲名、水辺案内の検査指定です。返り値はvoidです。
    /// </summary>
    private static async void RunTrial(bool pair,bool rooms=false,bool seats=false,bool pens=false,bool titles=false,bool guide=false)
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
            var control=System.Array.Find(Object.FindObjectsOfType<ToyosuVideoController>(),deck=>deck.roomId==0);
            if (!control) throw new InvalidOperationException("空の上映装置が見つかりません。");
            if(guide)
            {
                ToyosuParkGuideBuilder.PreparePrograms();
                ToyosuParkGuideTrial.Verify();
                var service=Object.FindObjectOfType<ToyosuParkGuide>();
                if (!service || service.landings.Length != 14 || !service.tentRooms)
                    throw new InvalidOperationException("屋外とテントを含む案内図が試験室にありません。");
                var bench=ToyosuParkGuideTrial.FindBench(service);
                var witness=bench.gameObject.AddUdonSharpComponent<ToyosuGuidePairWitness>();
                witness.guide=service;
                witness.bench=bench;
                int zones=service.landings.Length;
                witness.siteAimLocal=new Vector3[zones];
                witness.countAimLocal=new Vector3[zones];
                for(int zone=0;zone<zones;zone++)
                {
                    var area=service.mapAreas[zone];
                    Vector2 pixel=service.MapPixel(service.landings[zone].position);
                    Vector3 site=service.marker.parent.TransformPoint(new Vector3(pixel.x,-pixel.y,0));
                    var label=service.mapCounts[zone].rectTransform;
                    Vector3 count=label.TransformPoint(label.rect.center);
                    witness.siteAimLocal[zone]=area.transform.InverseTransformPoint(site);
                    witness.countAimLocal[zone]=area.transform.InverseTransformPoint(count);
                }
                UdonSharpEditorUtility.CopyProxyToUdon(witness);
            }
            else if(pens)
            {
                var host=new GameObject("筆跡の二人実機測定");
                var witness=host.AddUdonSharpComponent<ToyosuPairPenWitness>();
                witness.pens=new ToyosuDrawingPen[9];
                foreach (var board in Object.FindObjectsOfType<ToyosuInkBoard>())
                    for (int i=0;i<3;i++) witness.pens[board.area*3+i]=board.pens[i];
                if (System.Array.Exists(witness.pens,pen=>!pen)) throw new InvalidOperationException("九本のペンが実機試験に接続されていません。");
                UdonSharpEditorUtility.CopyProxyToUdon(witness);
                var torches=Object.FindObjectsOfType<ToyosuHandSparkler>();
                if(torches.Length!=2)throw new InvalidOperationException("ススキ花火が二本そろっていません。");
                var fireTest=new GameObject("二人でのススキ花火の消火測定").AddUdonSharpComponent<ToyosuPairSparklerWitness>();
                fireTest.torch=torches[0];fireTest.untouched=torches[1];
                UdonSharpEditorUtility.CopyProxyToUdon(fireTest);
            }
            else if(seats) ToyosuSeatTrial.Attach(scene);
            else if(rooms) ToyosuPairTentTrial.Attach(scene);
            else if(pair)
            {
                ToyosuPairFireworkTrial.Attach(scene);
                ToyosuPairVideoTrial.Attach(scene);
            }
            else
            {
                var host=new GameObject("ローカルだけの上映観測");
                var test=host.AddUdonSharpComponent<ToyosuLocalVideoWitness>();
                test.control=control;
                if(titles)
                {
                    test.titleAddresses=new[]{new VRCUrl(Address),
                        new VRCUrl("https://www.youtube.com/watch?v=QoUay_eD0FE&list=RDQoUay_eD0FE&start_radio=1"),
                        new VRCUrl("https://download.blender.org/durian/trailer/sintel_trailer-1080p.mp4?source=toyosu-real-client-three-rows-and-filename")};
                    test.expectedNames=new[]{"お台場レインボー花火2022（晴海ふ頭公園）","ACE COMBAT 8: WINGS OF THEVE - Everflow [EXTENDED]"};
                    var camera=new GameObject("三行の文字を読み返すカメラ").AddComponent<Camera>();
                    camera.transform.SetParent(host.transform,false);camera.enabled=false;
                    camera.orthographic=true;camera.nearClipPlane=.02f;camera.farClipPlane=.58f;
                    camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                    camera.allowHDR=false;camera.allowMSAA=false;camera.stereoTargetEye=StereoTargetEyeMask.None;
                    test.titleCamera=camera;
                }
                else
                {
                    test.address=new VRCUrl(Address);test.speaker=control.GetComponentInChildren<AudioSource>(true);
                    if (!test.speaker) throw new InvalidOperationException("実機で測定する上映スピーカーがありません。");
                }
                UdonSharpEditorUtility.CopyProxyToUdon(test);
            }
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("上映の一時試験シーンを保存できません。");

            // ----------------------------------------
            if (!previous) panel=ScriptableObject.CreateInstance<VRCSdkControlPanel>();
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder) || !builder.IsValidBuilder(out _))
                throw new InvalidOperationException("VRChatのローカルビルダーを使用できません。");
            bool delayedJoin=pens || guide;
            VRCSettings.NumClients=pair && !delayedJoin?2:1; VRCSettings.ForceNoVR=true; VRCSettings.WatchWorlds=false;
            VRC_SdkBuilder.ActiveBuildType=VRC_SdkBuilder.BuildType.Test;
            var earlier=System.Array.ConvertAll(System.Diagnostics.Process.GetProcessesByName("VRChat"),p=>p.Id.ToString());
            await builder.BuildAndTest();
            if(delayedJoin)
            {
                // 点火・消火と初筆を待ち、公開版とは別のローカルバンドルを開いた公式クライアントだけを照合します。
                await System.Threading.Tasks.Task.Delay(25000);
                var bundle=SessionState.GetString("VRC.SDK3.Editor_patToLastBuild","");
                if(!File.Exists(bundle))throw new FileNotFoundException("後発用のSDKローカルファイルがありません。");
                string helper=Path.GetFullPath("Assets/Toyosu/上映/Editor/同じローカル部屋への後発参加.ps1");
                string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PowerShell/7/pwsh.exe");
                if(!File.Exists(shell))throw new FileNotFoundException("後発の起動に使用するPowerShell 7が見つかりません。",shell);
                var start=new System.Diagnostics.ProcessStartInfo
                {
                    FileName=shell,
                    Arguments="-NoProfile -NonInteractive -File \""+helper+"\" -Bundle \""+Path.GetFullPath(bundle)+"\" -Earlier \""+string.Join(",",earlier)+"\"",
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,StandardErrorEncoding=System.Text.Encoding.UTF8
                };
                using(var joining=System.Diagnostics.Process.Start(start))
                {
                    var reason=await joining.StandardError.ReadToEndAsync();
                    joining.WaitForExit();
                    if(joining.ExitCode!=0)throw new InvalidOperationException("後発のローカル参加に失敗しました。"+reason);
                }
            }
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

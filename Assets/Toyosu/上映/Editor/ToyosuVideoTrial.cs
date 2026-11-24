using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using VRC.SDK3.ClientSim;
using VRC.SDK3.Components;
using VRC.SDK3.Components.Video;
using VRC.SDK3.Video.Components.AVPro;
using VRC.SDKBase;
using VRC.Udon;
using Object=UnityEngine.Object;

/// <summary>上映操作と公式SDKの配線を検査し、エディターの実動画デコーダーで空の画面を撮ります。</summary>
public static class ToyosuVideoTrial
{
    const string Session="豊洲.空の動画検査";
    const string ProbeFile="Library/ToyosuVideoTrial/source.mp4";
    const string TestUrl="https://media.w3.org/2010/05/sintel/trailer.mp4";
    static UdonBehaviour controller;
    static MeshRenderer stage;
    static VideoPlayer probe;
    static Texture saved;
    static float savedFlip, savedGamma, savedMode, deadline, retryAfter;
    static int phase, revision, lastFrame;
    static string decodeError;

    /// <summary>
    /// ClientSimのAVProスタブでネットワーク操作を試し、実MP4の表示試験も開始します。
    /// 引数はありません。返り値はありません（void）。バッチでは検証結果を終了コードにします。
    /// </summary>
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Toyosu/豊洲ぐるり公園.unity",OpenSceneMode.Single);
        SessionState.SetBool(Session,true);
        Register();
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// ドメイン再読み込み後も実行中の検証を続けます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if (!SessionState.GetBool(Session,false)) return;
        deadline=(float)EditorApplication.timeSinceStartup+150; lastFrame=-1;
        EditorApplication.update-=Tick; EditorApplication.update+=Tick;
    }

    // ----------------------------------------

    /// <summary>
    /// 通常のＵｄｏｎ仮想マシンを段階的に操作します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup>deadline) throw new TimeoutException("上映試験の応答がありません。段階 "+phase);
            if (!EditorApplication.isPlaying || !ClientSimMain.HasInstance() || !Networking.IsNetworkSettled ||
                Networking.LocalPlayer == null || lastFrame==Time.frameCount) return;
            lastFrame=Time.frameCount;
            if (!controller)
            {
                var unit=GameObject.Find("空の上映・同期と再生");
                if (!unit) throw new InvalidDataException("保存済みシーンに上映装置がありません。");
                controller=unit.GetComponent<UdonBehaviour>();
            }
            if (!controller.HasDoneStart) return;
            if (phase==0)
            {
                VerifyWiring();
                var input=Read<VRCUrlInputField>("input");
                input.SetUrl(VRCUrl.Empty);controller.SendCustomEvent("PlayInput");
                if (!Read<Text>("status").text.Contains("入力")) throw new InvalidDataException("空欄時の案内がありません。");
                input.SetUrl(new VRCUrl(TestUrl));controller.SendCustomEvent("PlayInput");
                revision=Read<int>("revision");
                if (Read<int>("mode")!=1 || Read<VRCUrl>("url").Get()!=TestUrl || revision==0) throw new InvalidDataException("URLの上映要求が同期変数に届きません。");
                phase=1;
            }
            else if (phase==1 && Read<bool>("loading"))
            {
                controller.RunEvent("_onVideoError",("videoError",VideoError.RateLimited));
                retryAfter=Read<float>("nextLoad");
                if (Read<bool>("failed") || retryAfter-Time.realtimeSinceStartup<5 || Read<bool>("loading"))
                    throw new InvalidDataException("読み込み間隔エラーの再試行条件が一致しません。"+Read<Text>("status").text);
                phase=2;
            }
            else if (phase==2)
            {
                if (Read<bool>("loading") && Time.realtimeSinceStartup<retryAfter-.04f) throw new InvalidDataException("5秒以内に再送しました。");
                if (Read<int>("attempts")<2) return;
                controller.RunEvent("_onVideoError",("videoError",VideoError.AccessDenied));
                if (!Read<bool>("failed") || !Read<Text>("status").text.Contains("許可")) throw new InvalidDataException("配信元拒否の案内がありません。");
                controller.SendCustomEvent("PlayInput");
                if (Read<bool>("failed") || Read<int>("revision")!=revision) throw new InvalidDataException("同一URLのローカル再試行で同期状態が変わりました。");
                controller.SetProgramVariable("clockRunning",true);
                controller.SetProgramVariable("startMs",unchecked(Networking.GetServerTimeInMilliseconds()-17500));
                controller.SendCustomEvent("_onDeserialization");
                if (unchecked(Networking.GetServerTimeInMilliseconds()-Read<int>("startMs"))<17400) throw new InvalidDataException("途中参加時の時計を保持できません。");
                CheckTransport();
                controller.SendCustomEvent("StopPlayback");
                if (Read<int>("mode")!=0 || !VRCUrl.IsNullOrEmpty(Read<VRCUrl>("url"))) throw new InvalidDataException("共有停止を確認できません。");
                Debug.Log("上映の入力・同期要求・5秒以上の再試行間隔・エラー表示・途中参加時計・停止と2Dステレオ配線を確認しました。");
                StartProbe();phase=3;
            }
            else if (phase==3)
            {
                if (!string.IsNullOrEmpty(decodeError)) throw new InvalidDataException("MP4のデコードエラー。"+decodeError);
                if (!probe.isPrepared) return;
                if (!probe.isPlaying) probe.Play();
                if (probe.frame<24 || !probe.texture) return;
                CaptureFrame();Finish(0);
            }
        }
        catch(Exception error){ Debug.LogException(error); Finish(1); }
    }

    /// <summary>
    /// ＳＤＫがメディアの尺を知らせた後の同期操作と、この端末だけの音量を検査します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void CheckTransport()
    {
        var seek=Read<Slider>("seek");var volume=Read<Slider>("volume");
        var output=Read<AudioSource>("speaker");
        // ClientSimのAVProスタブに対し、デコーダーが通知する尺だけを与えて実際のUIイベントを使う。
        controller.SetProgramVariable("mediaLength",120f);
        controller.SendCustomEvent("TogglePlayback");
        float at=Read<float>("basePosition");
        if (!Read<bool>("paused") || Mathf.Abs(at-17.5f)>1.2f) throw new InvalidDataException("共有一時停止位置が違います。");
        int command=Read<int>("transportVersion");
        seek.value=.5f;
        if (!Read<bool>("pendingSeek")) throw new InvalidDataException("位置スライダーの操作がＵｄｏｎに届いていません。");
        controller.SetProgramVariable("seekAt",0f);
        controller.RunEvent("_update");
        if (!Read<bool>("paused") || Mathf.Abs(Read<float>("basePosition")-60)>.01f || Read<int>("transportVersion")!=command+1)
            throw new InvalidDataException("一時停止状態のシーク値が共有されません。");
        controller.SendCustomEvent("ForwardTen");controller.SendCustomEvent("BackTen");
        if (Mathf.Abs(Read<float>("basePosition")-60)>.02f) throw new InvalidDataException("10秒送り／戻しが一致しません。");
        controller.SendCustomEvent("TogglePlayback");
        if (Read<bool>("paused") || Mathf.Abs(Read<float>("basePosition")-60)>.02f) throw new InvalidDataException("同じ位置から再開できません。");
        command=Read<int>("transportVersion");
        float savedVolume=volume.value; volume.value=.31f;
        if (Mathf.Abs(output.volume-.31f)>.01f || Read<int>("transportVersion")!=command || Read<Text>("volumeText").text!="31%")
            throw new InvalidDataException("ローカル音量と表示が一致しません。");
        volume.value=savedVolume;
        Debug.Log("動画盤の一時停止17.5秒、シーク60秒、10秒送り戻し、同位置再開、手元音量31%を確認しました。");
    }

    /// <summary>
    /// 実行中のＵｄｏｎの変数を読み取ります。
    /// 引数 name（string）は変数名、返り値（T）は現在値です。
    /// </summary>
    static T Read<T>(string name) { return (T)controller.GetProgramVariable(name); }

    /// <summary>
    /// AVPro・画面の同一共有材質・全域ステレオ再生の接続先を実物で確認します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void VerifyWiring()
    {
        var decoder=Read<VRCAVProVideoPlayer>("decoder");
        stage=Read<MeshRenderer>("picture");
        var screen=stage.GetComponent<VRCAVProVideoScreen>();
        var speaker=controller.GetComponentInChildren<VRCAVProVideoSpeaker>();
        var audio=speaker.GetComponent<AudioSource>();
        if (!screen || !stage.sharedMaterial.HasProperty("_Mode") || screen.VideoPlayer!=decoder || !screen.UseSharedMaterial ||
            screen.MaterialIndex!=0 || screen.TextureProperty!="_MainTex" || speaker.VideoPlayer!=decoder ||
            speaker.Mode!=VRCAVProVideoSpeaker.ChannelMode.StereoMix || audio.spatialBlend!=0 || audio.spatialize ||
            speaker.GetComponent<VRCSpatialAudioSource>().EnableSpatialization)
            throw new InvalidDataException("共有材質・デコーダー・2Dスピーカーの構成に差があります。");
    }

    // ----------------------------------------

    /// <summary>
    /// 実際のMP4をUnity標準デコーダーで開きます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void StartProbe()
    {
        string local=Path.GetFullPath("Build/座席からのお台場花火.mp4");
        if(!File.Exists(local)) throw new FileNotFoundException("表示試験用の実動画がありません。",local);
        // Windows Media Foundation がファイルURLのパーセント符号化を文字列のまま扱うため、英数字のパスで開く。
        Directory.CreateDirectory(Path.GetDirectoryName(ProbeFile));
        File.Copy(local,ProbeFile,true);
        probe=new GameObject("検査専用・実フレーム").AddComponent<VideoPlayer>();
        probe.playOnAwake=false;probe.isLooping=true;probe.source=VideoSource.Url;probe.url=Path.GetFullPath(ProbeFile).Replace('\\','/');
        probe.renderMode=VideoRenderMode.APIOnly;probe.audioOutputMode=VideoAudioOutputMode.None;
        probe.errorReceived+=(sender,message)=>decodeError=message;
        probe.Prepare();
    }

    /// <summary>
    /// 実動画を舞台の材質に渡し、空に映った画素を同条件の消灯時と比較します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void CaptureFrame()
    {
        var mat=stage.sharedMaterial;
        saved=mat.mainTexture; savedFlip=mat.GetFloat("_FlipY"); savedGamma=mat.GetFloat("_VideoIsGamma"); savedMode=mat.GetFloat("_Mode");
        var cam=new GameObject("検査専用・空の上映カメラ").AddComponent<Camera>();
        var point=new Vector3(4.2f,5.87f,-11f);
        var frame=ToyosuDroneStage.ContentRect(probe.texture.width/(float)probe.texture.height);
        var focus=stage.transform.TransformPoint(new Vector3(frame.center.x,frame.center.y,0));
        cam.transform.SetPositionAndRotation(point,Quaternion.LookRotation(focus-point));
        cam.enabled=false;cam.nearClipPlane=.08f;cam.farClipPlane=14000;cam.fieldOfView=38;cam.clearFlags=CameraClearFlags.Skybox;
        cam.cullingMask &= ~LayerMask.GetMask("UI","InternalUI","UiMenu","PlayerLocal","HardwareObjects");
        var rt=new RenderTexture(960,540,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var tex=new Texture2D(960,540,TextureFormat.RGB24,false);var old=RenderTexture.active;
        try
        {
            cam.targetTexture=rt;rt.Create();int changed=0;
            mat.SetFloat("_Mode",0);cam.Render();RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,960,540),0,0,false);
            var before=tex.GetPixels32();
            mat.mainTexture=probe.texture;mat.SetFloat("_FlipY",0);
            // Unity標準デコーダーは色空間を変換済み。AVProの外部テクスチャ用のガンマ補正を重ねない。
            mat.SetFloat("_VideoIsGamma",0);mat.SetFloat("_Mode",1);
            cam.Render();RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,960,540),0,0,false);
            var after=tex.GetPixels32();
            // 空中央の比較範囲には常に動く海を含めない。
            for(int y=210;y<335;y++)for(int x=340;x<620;x++)
            {
                var a=before[y*960+x];var b=after[y*960+x];
                if(Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)>14)changed++;
            }
            if(changed<80) throw new InvalidDataException("海上の実動画明滅を確認できません。変化画素 "+changed);
            File.WriteAllBytes("Logs/空に上映したMP4の実フレーム.png",tex.EncodeToPNG());
            Debug.Log("Unityの実デコーダーから空の共有材質へ "+probe.texture.width+"×"+probe.texture.height+" の映像を表示。中央の変化 "+changed+" 画素。ClientSimではAVProはスタブのためYouTube実再生の判定対象外です。");
        }
        finally
        {
            mat.mainTexture=saved;mat.SetFloat("_FlipY",savedFlip);mat.SetFloat("_VideoIsGamma",savedGamma);mat.SetFloat("_Mode",savedMode);
            RenderTexture.active=old;cam.targetTexture=null;rt.Release();Object.DestroyImmediate(rt);Object.DestroyImmediate(tex);Object.DestroyImmediate(cam.gameObject);
        }
    }

    /// <summary>
    /// 検査用のオブジェクトを破棄します。
    /// 引数 code（int）は終了コード、返り値はvoidです。
    /// </summary>
    static void Finish(int code)
    {
        if(probe)Object.DestroyImmediate(probe.gameObject);
        EditorApplication.update-=Tick;SessionState.EraseBool(Session);
        if(Application.isBatchMode)EditorApplication.Exit(code);else EditorApplication.ExitPlaymode();
    }
}

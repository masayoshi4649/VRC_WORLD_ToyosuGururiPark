using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

/// <summary>実行中のワールドで金色の花火と波を収録し、座席へ届く音を重ねます。</summary>
public static class ToyosuFireworkMovie
{
    const string Session = "豊洲ぐるり公園.終盤を実時間収録";
    const string Work = "Library/豊洲の動画収録";
    const string Output = "Build/座席からのお台場花火.mp4";
    const int W = 960, H = 540, Rate = 24, Duration = 9, StartMs = 258750;
    static readonly Vector3 Seat = new Vector3(4.2f,5.87f,-11f);
    static UdonBehaviour show;
    static Camera camera;
    static RenderTexture target;
    static Texture2D pixels;
    static FileStream frames;
    static byte[] previous;
    static int next, distinct, serverStart, lastFrame;
    static int previousRate, previousVsync;
    static bool adjusted;
    static byte[] soundtrack;

    /// <summary>
    /// 落ち着いた座席視点でClientSimの上演を記録します。
    /// 引数はありません。返り値はありません（void）。バッチでは完了後に終了します。
    /// </summary>
    public static void Record()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("停止中のエディターから収録してください。");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Toyosu/豊洲ぐるり公園.unity", OpenSceneMode.Single);
        SessionState.SetBool(Session,true);
        SessionState.SetFloat(Session+"開始",(float)EditorApplication.timeSinceStartup);
        Register();
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// 再生開始でスクリプトが再読み込みされた後も収録指定を引き継ぎます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if (!SessionState.GetBool(Session,false)) return;
        lastFrame=-1;
        EditorApplication.update-=Tick;
        EditorApplication.update+=Tick;
    }

    // ----------------------------------------

    /// <summary>
    /// 実際に経過したサーバー時刻に従って開花と波面のライブ映像を取得します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup-SessionState.GetFloat(Session+"開始",0)>180)
                throw new TimeoutException("動画収録の準備または上演が制限時間を超えました。");
            if (!EditorApplication.isPlaying || !ClientSimMain.HasInstance() || !Networking.IsNetworkSettled ||
                Networking.LocalPlayer==null || Time.frameCount==lastFrame) return;
            lastFrame=Time.frameCount;
            if (!show)
                show=Object.FindObjectsOfType<UdonBehaviour>().SingleOrDefault(s=>s.gameObject.name==ToyosuShowPanel.FireName);
            if (!show || !show.HasDoneStart) return;
            if (!camera)
            {
                BeginCapture();
                return;
            }
            int since=unchecked(Networking.GetServerTimeInMilliseconds()-serverStart-StartMs);
            if (since<0) return;
            int frame=Mathf.Min(since*Rate/1000,Duration*Rate);
            if (frame<next) return;
            if (frame>=Duration*Rate)
            {
                while (next<Duration*Rate && previous!=null) Write(previous);
                if (next!=Duration*Rate || distinct<Rate*Duration/2)
                    throw new InvalidDataException("実描画のフレーム数が不足しています。"+distinct+"枚");
                frames.Dispose(); frames=null;
                File.WriteAllBytes(Path.Combine(Work,"遅延音.wav"),soundtrack);
                Encode();
                Debug.Log("花火と海面を実時間で収録しました。"+Output+"、異なる時刻の実描画 "+distinct+"/"+next+" 枚。");
                Finish(0);
                return;
            }
            camera.Render();
            var old=RenderTexture.active;
            RenderTexture.active=target;
            try { pixels.ReadPixels(new Rect(0,0,W,H),0,0,false); }
            finally { RenderTexture.active=old; }
            byte[] current=pixels.GetRawTextureData<byte>().ToArray();
            while (next<frame) Write(previous??current);
            Write(current);
            previous=current;
            distinct++;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    /// <summary>
    /// 座席視点のカメラと収録先を作り、Ｕｄｏｎで開演して冒頭の時刻を一度だけ終盤に進めます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void BeginCapture()
    {
        Directory.CreateDirectory(Work);
        Directory.CreateDirectory("Build");
        camera=new GameObject("座席からの収録カメラ").AddComponent<Camera>();
        camera.enabled=false; camera.nearClipPlane=.04f; camera.farClipPlane=14000;
        camera.fieldOfView=39; camera.clearFlags=CameraClearFlags.Skybox;
        // ClientSimの案内キャンバスと操作画面は、収録用カメラの描画対象から外す。
        camera.cullingMask &= ~LayerMask.GetMask("InternalUI","UiMenu","UI","PlayerLocal","HardwareObjects");
        camera.transform.SetPositionAndRotation(Seat,Quaternion.LookRotation(ToyosuFireworks.Launch+Vector3.up*225-Seat));
        target=new RenderTexture(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){antiAliasing=4};
        target.Create(); camera.targetTexture=target;
        pixels=new Texture2D(W,H,TextureFormat.RGB24,false);
        camera.Render();
        previousRate=Application.targetFrameRate; previousVsync=QualitySettings.vSyncCount;
        adjusted=true; QualitySettings.vSyncCount=0; Application.targetFrameRate=90;
        var feet=Seat-Vector3.up*1.1f;
        Networking.LocalPlayer.TeleportTo(feet,camera.transform.rotation);
        soundtrack=MakeAudio(feet);
        frames=new FileStream(Path.Combine(Work,"実描画.rgb"),FileMode.Create,FileAccess.Write,FileShare.Read,1<<20);
        next=0; distinct=0; previous=null;
        show.Interact();
        if (!(show.GetProgramVariable("playing") is bool playing) || !playing)
            throw new InvalidOperationException("実行中の花火の上演を開始できませんでした。");
        serverStart=unchecked(Networking.GetServerTimeInMilliseconds()-StartMs+1400);
        show.SetProgramVariable("startMillis",serverStart);
    }

    /// <summary>
    /// 完了した１枚分の画素をファイル末尾へ追加します。
    /// 引数 rgb（byte[]）は下から上のRGB画素です。返り値はありません（void）。
    /// </summary>
    static void Write(byte[] rgb)
    {
        frames.Write(rgb,0,rgb.Length);
        next++;
    }

    // ----------------------------------------

    /// <summary>
    /// 本編の発音表・音源・音量・距離減衰と音速で、座席へ届く原音を合成します。
    /// 引数 ear（Vector3）は座席の聴取位置です。返り値（byte[]）はモノラルのPCM音声です。
    /// </summary>
    static byte[] MakeAudio(Vector3 ear)
    {
        var clips=(AudioClip[])show.GetProgramVariable("reports");
        var times=(float[])show.GetProgramVariable("burstTimes");
        var centers=(Vector3[])show.GetProgramVariable("centers");
        var shapes=(Vector4[])show.GetProgramVariable("shapes");
        var source=(AudioSource)show.GetProgramVariable("reportSource");
        int hz=clips[0].frequency;
        float[] mixed=new float[hz*Duration];
        float[][] samples=new float[clips.Length][];
        for(int j=0;j<clips.Length;j++)
        {
            var clip=clips[j];
            if (clip.channels!=1 || clip.frequency!=hz) throw new InvalidDataException("花火の音源形式が一致しません。");
            samples[j]=new float[clip.samples];
            if (!clip.GetData(samples[j],0)) throw new InvalidDataException("花火の原音を取得できません。");
        }
        float attenuation=1-Mathf.InverseLerp(source.minDistance,source.maxDistance,Vector3.Distance(ear,source.transform.position));
        for(int j=0;j<times.Length;j++)
        {
            float arrival=times[j]+Vector3.Distance(ear,centers[j])/343f-StartMs*.001f;
            int start=Mathf.RoundToInt(arrival*hz);
            var clip=samples[j%clips.Length];
            float gain=source.volume*attenuation*Mathf.Lerp(.24f,.74f,shapes[j].x/100f);
            for(int k=Math.Max(0,-start);k<clip.Length && start+k<mixed.Length;k++) mixed[start+k]+=gain*clip[k];
        }
        using(var memory=new MemoryStream())
        using(var writer=new BinaryWriter(memory,Encoding.ASCII,true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+mixed.Length*2);writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(hz);writer.Write(hz*2);
            writer.Write((short)2);writer.Write((short)16);writer.Write(Encoding.ASCII.GetBytes("data"));writer.Write(mixed.Length*2);
            for(int k=0;k<mixed.Length;k++)
            {
                float fade=Mathf.Clamp01(Mathf.Min(k,mixed.Length-1-k)/(hz*.035f));
                writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(mixed[k]*fade,-1,1)*32767));
            }
            writer.Flush();return memory.ToArray();
        }
    }

    /// <summary>
    /// ＦＦｍｐｅｇで同じ長さの画と音をＭＰ４へ変換し、完成した動画だけを成果物へ置きます。
    /// 引数はありません。返り値はありません（void）。失敗時は再変換できるよう収録素材を残します。
    /// </summary>
    static void Encode()
    {
        string[] args=Environment.GetCommandLineArgs();
        int index=Array.IndexOf(args,"-toyosuFfmpeg");
        string ffmpeg=index>=0 && index+1<args.Length ? args[index+1] : "ffmpeg.exe";
        var spec=new ProcessStartInfo(ffmpeg,"-hide_banner -loglevel error -y -f rawvideo -pixel_format rgb24 -video_size 960x540 -framerate 24 -i 実描画.rgb -i 遅延音.wav -vf vflip -c:v libx264 -preset fast -crf 17 -pix_fmt yuv420p -c:a aac -b:a 128k -movflags +faststart 完成.mp4")
        {WorkingDirectory=Path.GetFullPath(Work),UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        using(var process=Process.Start(spec))
        {
            string log=process.StandardError.ReadToEnd();
            process.WaitForExit();
            if(process.ExitCode!=0) throw new InvalidOperationException("動画の変換に失敗しました。"+log);
        }
        string encoded=Path.Combine(Work,"完成.mp4");
        if(File.Exists(Output)) File.Replace(encoded,Output,null);
        else File.Move(encoded,Output);
        File.Delete(Path.Combine(Work,"実描画.rgb"));
        File.Delete(Path.Combine(Work,"遅延音.wav"));
    }

    /// <summary>
    /// 収録用のファイルとカメラを解放し、試遊を終了します。
    /// 引数 code（int）はバッチの終了コードです。返り値はありません（void）。
    /// </summary>
    static void Finish(int code)
    {
        EditorApplication.update-=Tick;
        SessionState.EraseBool(Session);SessionState.EraseFloat(Session+"開始");
        frames?.Dispose(); frames=null; previous=null; soundtrack=null;
        if(camera){camera.targetTexture=null;Object.DestroyImmediate(camera.gameObject);}
        if(target){target.Release();Object.DestroyImmediate(target);}
        if(pixels)Object.DestroyImmediate(pixels);
        if(adjusted){Application.targetFrameRate=previousRate;QualitySettings.vSyncCount=previousVsync;adjusted=false;}
        if(Application.isBatchMode)EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}

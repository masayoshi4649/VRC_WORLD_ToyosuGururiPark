using System;
using System.Linq;
using System.IO;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;

/// <summary>一人のクライアントシミュレーターで開演・途中再現・遅延音・終演を試します。</summary>
public static class ToyosuFireworkTrial
{
    const string Key = "豊洲ぐるり公園.花火試遊";
    const string ScenePath = "Assets/Toyosu/豊洲ぐるり公園.unity";
    static UdonBehaviour show;
    static AudioSource report;
    static int phase;
    static int lastFrame;

    /// <summary>
    /// 保存済みシーンを開き、操作盤に対する通常の操作から花火を試します。
    /// 引数はありません。返り値は void 型です。バッチの終了コードは成功時 0、失敗時 1 です。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/花火の開演と遅延音を試す")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("停止中のエディターから花火の試遊を開始してください。");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        VerifySphere();
        SessionState.SetBool(Key, true);
        SessionState.SetFloat(Key + ".開始", (float)EditorApplication.timeSinceStartup);
        Register();
        EditorApplication.EnterPlaymode();
    }

    // ----------------------------------------

    /// <summary>
    /// 再生開始時のドメイン再読み込みをまたいで監視を開始します。
    /// 引数はありません。返り値は void 型です。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if (!SessionState.GetBool(Key, false)) return;
        show = null;
        report = null;
        phase = 0;
        lastFrame = -1;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    // ----------------------------------------

    /// <summary>
    /// 実行中のＵｄｏｎとローカルプレイヤーの準備を待ち、各検査を進めます。
    /// 引数はありません。返り値は void 型です。
    /// </summary>
    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Key + ".開始", 0) > 150)
                throw new TimeoutException("花火の試遊が制限時間を超えました。検査段階 " + phase);
            if (!EditorApplication.isPlaying || !ClientSimMain.HasInstance() ||
                !Networking.IsNetworkSettled || Networking.LocalPlayer == null || Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            if (show == null)
            {
                var button = GameObject.Find(ToyosuShowPanel.FireName);
                if (button == null || !button.TryGetComponent(out show))
                    throw new InvalidOperationException("保存済みシーンに開演操作盤のＵｄｏｎがありません。");
            }
            if (!show.HasDoneStart) return;
            var player = Networking.LocalPlayer;
            switch (phase)
            {
                case 0:
                    var feet = show.transform.position - show.transform.forward * 1.15f;
                    feet.y = 5.42f;
                    player.TeleportTo(feet, Quaternion.LookRotation(show.transform.forward));
                    break;
                case 1:
                    Interact(player);
                    break;
                case 2:
                    CheckStartAndSound(player);
                    break;
                case 3:
                    bool voiceObserved = report.isPlaying;
                    CheckMiddleAndSwitch();
                    Debug.Log("花火の単一クライアント試遊に合格しました。通常入力、開演時刻の記録、途中の描画、" +
                              "距離に応じた発音、繰り返し、停止・再開を確認しました。音声ソースの再生観測 " + voiceObserved + "。");
                    Finish(0);
                    return;
            }
            phase++;
        }
        catch (Exception problem)
        {
            Debug.LogException(problem);
            Finish(1);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 操作盤へレイを飛ばし、標準の選択入力から Interact を実行します。
    /// 引数は操作するローカルプレイヤー（VRCPlayerApi 型）です。返り値は void 型です。
    /// </summary>
    static void Interact(VRCPlayerApi player)
    {
        var canvas = show.GetComponentInParent<Canvas>();
        var trigger = canvas.GetComponent<BoxCollider>();
        var button = show.GetComponent<UnityEngine.UI.Button>();
        if (!button || !button.IsInteractable() || !Networking.IsOwner(show.gameObject))
            throw new InvalidOperationException("鉄板の花火ボタンを操作できません。");
        var rect = (RectTransform)button.transform;
        var origin = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        var direction = rect.TransformPoint(rect.rect.center) - origin;
        if (!trigger.Raycast(new Ray(origin,direction.normalized), out _, show.proximity))
            throw new InvalidOperationException("花火のボタンに操作距離内で視線が届きません。");
        button.onClick.Invoke();
    }

    // ----------------------------------------

    /// <summary>
    /// 開演時刻と多重始動防止を調べ、初発の着弾音の前後で音声キューを比較します。
    /// 引数は距離を測るプレイヤー（VRCPlayerApi 型）です。返り値は void 型です。
    /// </summary>
    static void CheckStartAndSound(VRCPlayerApi player)
    {
        var start = Read<int>("startMillis");
        int age = unchecked(Networking.GetServerTimeInMilliseconds() - start);
        if (!Read<bool>("playing") || age < 0 || age > 10000)
            throw new InvalidOperationException("開演操作後にサーバー時刻と上演フラグが設定されませんでした。");
        CheckSwitchDisplay(true);

        float[] times = Read<float[]>("burstTimes");
        Vector3[] centers = Read<Vector3[]>("centers");
        var clips = Read<AudioClip[]>("reports");
        report = Read<AudioSource>("reportSource");
        if (times.Length < 2 || times.Length != centers.Length || clips.Length == 0 || clips.Any(c => c == null || c.samples == 0))
            throw new InvalidOperationException("開花時刻・座標・発音用の音源に不足があります。");

        float delay = Vector3.Distance(player.GetPosition(), centers[0]) / 343f;
        if (delay < 1f) throw new InvalidOperationException("遠方の発音を確認できる距離がありません。");
        float arrival = times[0] + delay;
        Seek(arrival - .30f);
        if (Read<int>("nextSound") != 0 || report.isPlaying)
            throw new InvalidOperationException("初発の音が湾を渡る前に発音しました。");
        Seek(arrival + .035f);
        if (Read<int>("nextSound") != 1)
            throw new InvalidOperationException("計算した到達時刻に最初の音声キューが進みませんでした。");
        Debug.Log($"初発の推定伝搬時間 {delay:F2} 秒。音声は開花後の到達時刻を境に処理されました。");
    }

    // ----------------------------------------

    /// <summary>
    /// 中盤の開花位置・経過時間を確認し、５分経過後に描画と上演状態が止まることを確かめます。
    /// 引数はありません。返り値は void 型です。
    /// </summary>
    static void CheckMiddleAndSwitch()
    {
        var times = Read<float[]>("burstTimes");
        var centers = Read<Vector3[]>("centers");
        var shells = Read<MeshRenderer[]>("shells");
        int cue = times.Length / 2;
        float elapsed = times[cue] + .72f;
        Seek(elapsed);
        var shell = shells[cue % shells.Length];
        if (!shell.enabled || Vector3.Distance(shell.transform.position, centers[cue]) > .04f ||
            Mathf.Abs(shell.sharedMaterial.GetFloat("_Age") - .72f) > .12f)
            throw new InvalidOperationException("途中時刻の開花位置または星の描画時刻が一致しません。");
        Seek(300 + times[0] + .61f);
        if (!Read<bool>("playing") || Read<int>("observedCycle") != 1 || !shells[0].enabled ||
            Mathf.Abs(shells[0].sharedMaterial.GetFloat("_Age")-.61f)>.15f)
            throw new InvalidOperationException("2周目の最初の花火が本来の時刻で開きません。");

        // ----------------------------------------
        var water=Read<Material>("water");
        var button=show.GetComponent<UnityEngine.UI.Button>();
        if(water.GetVector("_FireworkLight").w<=0) throw new InvalidOperationException("停止前に反射する花火がありません。");
        int version=Read<int>("stateVersion");
        button.onClick.Invoke();
        if(Read<bool>("playing") || shells.Any(renderer=>renderer.enabled) || report.isPlaying ||
            water.GetVector("_FireworkLight")!=Vector4.zero || water.GetVector("_FireworkOrigin")!=Vector4.zero)
            throw new InvalidOperationException("OFF操作後に星・音・水面反射が残っています。");
        CheckSwitchDisplay(false);
        button.onClick.Invoke(); button.onClick.Invoke(); button.onClick.Invoke();
        if(!Read<bool>("playing") || Read<int>("stateVersion")!=version+4)
            throw new InvalidOperationException("短時間の連続切替が欠落しました。");
        CheckSwitchDisplay(true);

        // 途中参加・所有移管と同じ同期値を保った状態で、受信を繰り返しても演目が巻き戻らないことを確かめます。
        Seek(600 + times[cue] + .45f);
        int anchor=Read<int>("startMillis");
        show.RunEvent("_onDeserialization");
        show.RunEvent("_update");
        if(Read<int>("observedCycle")!=2 || Read<int>("startMillis")!=anchor || !shell.enabled)
            throw new InvalidOperationException("途中の再同期で開演時刻が変わりました。");
        button.onClick.Invoke(); CheckSwitchDisplay(false);
    }

    // ----------------------------------------

    /// <summary>
    /// 同期状態と操作盤の文字・色・つまみを照合します。引数は期待する状態（bool）です。返り値はvoidです。
    /// </summary>
    static void CheckSwitchDisplay(bool expected)
    {
        if (Read<UnityEngine.UI.Text>("switchLabel").text != (expected ? "ON" : "OFF") ||
            Read<GameObject>("switchOn").activeSelf != expected || Read<GameObject>("switchOff").activeSelf == expected)
            throw new InvalidOperationException("花火の同期状態と操作盤の表示が一致しません。");
    }

    // ----------------------------------------

    /// <summary>
    /// 再生中の仮想マシンで開演時刻を試験用に移し、ワールドと同じ Update を一度実行します。
    /// 引数は再現したい上演秒（float 型）です。返り値は void 型です。
    /// </summary>
    static void Seek(float elapsed)
    {
        int start = unchecked(Networking.GetServerTimeInMilliseconds() - Mathf.RoundToInt(elapsed * 1000f));
        show.SetProgramVariable("startMillis", start);
        if (!show.RunEvent("_update")) throw new InvalidOperationException("花火の更新イベントを実行できません。");
    }

    // ----------------------------------------

    /// <summary>
    /// プロキシではなく実行中のＵｄｏｎ仮想マシンから検査値を取得します。
    /// 引数はプログラム変数名（string 型）、返り値は指定した型 T の値です。
    /// </summary>
    static T Read<T>(string name)
    {
        if (show.GetProgramVariable(name) is T value) return value;
        throw new InvalidOperationException("上演データの変数を確認できません。" + name);
    }

    // ----------------------------------------

    /// <summary>
    /// 本番の描画メッシュとシェーダーで全種類を正面・斜めから撮影し、下半分を含む全周の発光を調べます。
    /// 引数はありません。返り値はvoidです。描画の比較画像をBuildへ出力します。
    /// </summary>
    public static void VerifySphere()
    {
        var source=UnityEngine.Object.FindObjectOfType<ToyosuFireworkShow>();
        if (!source) throw new InvalidOperationException("花火のあるワールドシーンを開いてください。");
        var preview=EditorSceneManager.NewPreviewScene();
        var rt=new RenderTexture(240,240,24,RenderTextureFormat.ARGB32);
        var tile=new Texture2D(240,240,TextureFormat.RGB24,false);
        var sheet=new Texture2D(960,480,TextureFormat.RGB24,false);
        var original=RenderTexture.active;
        var material=new Material(source.shells[0].sharedMaterial);
        try
        {
            var shell=new GameObject("実装の開花形状");
            SceneManager.MoveGameObjectToScene(shell,preview); shell.transform.position=new Vector3(0,220,0);
            shell.AddComponent<MeshFilter>().sharedMesh=source.shells[0].GetComponent<MeshFilter>().sharedMesh;
            shell.AddComponent<MeshRenderer>().sharedMaterial=material;
            var cameraObject=new GameObject("開花の照合カメラ");
            SceneManager.MoveGameObjectToScene(cameraObject,preview);
            var cam=cameraObject.AddComponent<Camera>(); cam.scene=preview; cam.enabled=false;
            cam.clearFlags=CameraClearFlags.SolidColor; cam.backgroundColor=Color.black;
            cam.orthographic=true; cam.orthographicSize=60; cam.nearClipPlane=.1f; cam.farClipPlane=1200;
            cam.allowHDR=false; cam.allowMSAA=false; cam.targetTexture=rt; rt.Create();
            for(int view=0;view<2;view++) for(int kind=0;kind<4;kind++)
            {
                var offset=Quaternion.Euler(0,view==0?25f:115f,0)*Vector3.forward*320;
                cam.transform.SetPositionAndRotation(shell.transform.position+offset,Quaternion.LookRotation(-offset));
                material.SetFloat("_Age",.88f); material.SetVector("_Shape",new Vector4(67,kind,.52f,kind==3?.93f:1));
                material.SetColor("_Tint",new Color(1,.64f,.34f)); cam.Render(); RenderTexture.active=rt;
                tile.ReadPixels(new Rect(0,0,240,240),0,0); tile.Apply();
                var pixels=tile.GetPixels32(); var counts=new int[4];
                int left=0,right=0,up=0,down=0;
                for(int y=0;y<240;y++) for(int x=0;x<240;x++)
                {
                    var pixel=pixels[y*240+x];
                    if(Mathf.Max(pixel.r,pixel.g,pixel.b)<54) continue;
                    int dx=x-120,dy=y-120;
                    if(dx*dx+dy*dy<900) continue;
                    counts[(dx<0?0:1)+(dy<0?0:2)]++;
                    left=Mathf.Max(left,-dx); right=Mathf.Max(right,dx);
                    up=Mathf.Max(up,dy); down=Mathf.Max(down,-dy);
                }
                if(counts.Min()<50 || counts.Min()<counts.Max()*.36f || Mathf.Min(left,right,up,down)<Mathf.Max(left,right,up,down)*.80f)
                    throw new InvalidOperationException($"花火が全周に開いていません。視点{view+1} 型{kind} 四象限{string.Join("/",counts)} 上下左右{up}/{down}/{left}/{right}。");
                Debug.Log($"花火の発光を確認しました。視点{view+1} 型{kind} 上下左右 {up}/{down}/{left}/{right} 画素。");
                sheet.SetPixels32(kind*240,view*240,240,240,pixels);
            }
            Directory.CreateDirectory("Build");
            sheet.Apply(); File.WriteAllBytes("Build/花火の全周比較.png",sheet.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=original;
            EditorSceneManager.ClosePreviewScene(preview);
            rt.Release(); UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(tile); UnityEngine.Object.DestroyImmediate(sheet); UnityEngine.Object.DestroyImmediate(material);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 監視を解除し、エディターの試遊終了またはバッチの結果通知を行います。
    /// 引数は終了コード（int 型）です。返り値は void 型です。
    /// </summary>
    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseBool(Key);
        SessionState.EraseFloat(Key + ".開始");
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}

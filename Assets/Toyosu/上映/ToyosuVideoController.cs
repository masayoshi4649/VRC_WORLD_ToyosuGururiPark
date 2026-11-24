using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.Components;
using VRC.SDK3.Components.Video;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDK3.Video.Components.AVPro;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

/// <summary>全員に同じ上映内容と時計を配信し、各人の実動画プレイヤーと空の映像を制御します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuVideoController : UdonSharpBehaviour
{
    public VRCAVProVideoPlayer decoder;
    public MeshRenderer picture;
    public VRCUrlInputField input;
    public Text status;
    public bool flipVideoY = true;
    public Slider seek, volume;
    public Text timeText, volumeText, transportText, stateText;
    public Button backButton, forwardButton;
    public GameObject playSymbol, pauseSymbolObject;
    public AudioSource speaker;

    [UdonSynced] private int mode;
    [UdonSynced] private int revision;
    [UdonSynced] private VRCUrl url = VRCUrl.Empty;
    [UdonSynced] private bool clockRunning;
    [UdonSynced] private int startMs;
    [UdonSynced] private float basePosition, mediaLength;
    [UdonSynced] private bool paused;
    [UdonSynced] private int transportVersion;
    private int appliedTransport = -1;
    private bool updatingPanel, pendingSeek;
    private float seekPosition, seekAt, panelAt;

    private Material surface;
    private bool started, ready, requested, loading, failed, playingHere, resend;
    private int revisionHere = -1, issuedRevision = -1, attempts, requestedMode;
    private VRCUrl requestedUrl;
    private float nextLoad, loadStarted, nextCheck, resendAt, nextReadyNotice;

    /// <summary>
    /// 舞台材質を取得し、途中参加時は既に届いた上映状態を反映します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Start()
    {
        surface = picture.sharedMaterial;
        surface.SetFloat("_VideoAspect",0);
        surface.SetFloat("_FlipY",flipVideoY ? 1 : 0);
        started = true;
        if (volume && speaker) { volume.value=speaker.volume; VolumeChanged(); }
        ApplyState();
    }

    // ----------------------------------------

    /// <summary>
    /// 入力欄の動画を上映します。同じ動画の読み込みエラーは本人の端末で再試行します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void PlayInput()
    {
        var entered = input.GetUrl();
        if (VRCUrl.IsNullOrEmpty(entered)) { SetStatus("上映する動画のURLを入力してください。"); return; }
        if (mode == 1 && !VRCUrl.IsNullOrEmpty(url) && entered.Get() == url.Get())
        {
            if (failed) RetryPlayback();
            else if (playingHere) SetStatus("動画を上映しています。");
            return;
        }
        RequestMode(1,entered);
    }

    /// <summary>
    /// すべての参加者の映像・音声を停止します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void StopPlayback() { RequestMode(0,VRCUrl.Empty); }

    /// <summary>
    /// 同じURLと共有時計を保って、この端末の読み込みを再開します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void RetryPlayback()
    {
        if (mode != 1 || !failed) return;
        failed = false; attempts = 0;
        SetStatus("動画の再読み込みを待っています。");
    }

    /// <summary>
    /// 操作権の取得後に送る内容を保持します。
    /// 引数 target（int）は上映の指定、link（VRCUrl）は動画です。返り値はvoidです。
    /// </summary>
    private void RequestMode(int target,VRCUrl link)
    {
        requested = true; requestedMode = target; requestedUrl = link;
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer,gameObject);
        if (Networking.IsOwner(gameObject)) Commit();
    }

    /// <summary>
    /// 所有者が新しい上映番号と時計を記録して配信します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Commit()
    {
        if (!requested || !Networking.IsOwner(gameObject)) return;
        requested = false; mode = requestedMode; url = requestedUrl; revision++;
        clockRunning = false; paused = false; basePosition = 0; mediaLength = 0; transportVersion++;
        startMs = Networking.GetServerTimeInMilliseconds();
        RequestSerialization();
        ApplyState();
    }

    /// <summary>
    /// 操作権を得た参加者が保留中の操作や起動待ちの時計を引き継ぎます。
    /// 引数 owner（VRCPlayerApi）は新所有者です。返り値はvoidです。
    /// </summary>
    public override void OnOwnershipTransferred(VRCPlayerApi owner)
    {
        if (!owner.isLocal) return;
        if (requested) Commit();
        else if (mode == 1 && ready && !clockRunning) NotifyDecoderReady(revision,DecoderLength());
    }

    /// <summary>
    /// 新しい上映内容を受信して適用します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnDeserialization() { ApplyState(); }

    /// <summary>
    /// 一時的な同期失敗を次の送信機会で回復します。
    /// 引数 result（SerializationResult）は送信結果です。返り値はvoidです。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        resend = !result.success;
        if (resend) resendAt = Time.realtimeSinceStartup + 1.2f;
    }

    // ----------------------------------------

    /// <summary>
    /// 新しい上映に限って以前のデコーダーを停止し、出力状態を初期化します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyState()
    {
        if (!started) return;
        if (revisionHere != revision)
        {
            bool hadDecoder = issuedRevision >= 0;
            pendingSeek = false; appliedTransport = -1;
            revisionHere = revision; issuedRevision = -1; attempts = 0;
            ready = false; loading = false; playingHere = false; failed = false;
            surface.SetFloat("_Mode",0);
            if (hadDecoder) decoder.Stop();
            if (mode == 1) SetStatus("動画の読み込みを待っています。");
            else SetStatus("上映を停止しています。");
        }
        if (mode == 1 && ready && clockRunning && appliedTransport != transportVersion)
        {
            appliedTransport = transportVersion;
            ApplyTransport();
        }
        RefreshPanel();
    }

    /// <summary>
    /// 共有の時計で映像の時刻を合わせ、動画URLの再読み込みを5秒以上空けます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (!started) return;
        float now = Time.realtimeSinceStartup;
        if (resend && now >= resendAt && Networking.IsOwner(gameObject)) { resend = false; RequestSerialization(); }
        if (pendingSeek && now>=seekAt)
        {
            pendingSeek=false;
            RequestTransport(3,seekPosition);
        }
        if (now>=panelAt) { panelAt=now+.24f; RefreshPanel(); }
        if (mode == 0) return;
        if (!ready && !loading && !failed && !VRCUrl.IsNullOrEmpty(url) && now >= nextLoad)
        {
            issuedRevision = revision; attempts++; loading = true; loadStarted = now;
            nextLoad = now + 5.6f;
            SetStatus("動画を読み込んでいます…");
            decoder.PlayURL(url);
        }
        if (loading && now-loadStarted > 45) LocalError("動画の応答がありません。",true);
        if (ready && now >= nextReadyNotice && (!clockRunning || (mediaLength <= 0 && DecoderLength()>0))) AnnounceReady();
        if (playingHere && clockRunning && now >= nextCheck)
        {
            nextCheck = now + 2;
            AlignClock(.68f);
        }
    }

    /// <summary>
    /// 共有の開始時刻から経過した秒数を求めます。
    /// 引数はありません。返り値（float）は秒数です。
    /// </summary>
    private float Age()
    {
        float age = basePosition + (paused || !clockRunning ? 0 : Mathf.Max(0,(Networking.GetServerTimeInMilliseconds()-startMs)*.001f));
        return mediaLength>0 ? Mathf.Min(age,mediaLength) : age;
    }

    /// <summary>
    /// クロック調整できるファイルの尺を取得します。引数はありません。返り値（float）は秒数、ライブ等は0です。
    /// </summary>
    private float DecoderLength()
    {
        float d=decoder.GetDuration();
        return d>.05f && d<float.MaxValue ? d : 0;
    }

    /// <summary>
    /// 動画が読み込めた最初の参加者が準備完了を通知します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnVideoReady()
    {
        if (mode != 1 || issuedRevision != revision || !loading) return;
        loading = false; ready = true; failed = false;
        if (!clockRunning) AnnounceReady();
        if (clockRunning) ApplyTransport();
    }

    /// <summary>
    /// 所有者へ有効な上映番号の準備を通知します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void AnnounceReady()
    {
        nextReadyNotice = Time.realtimeSinceStartup + 3;
        if (Networking.IsOwner(gameObject)) NotifyDecoderReady(revision,DecoderLength());
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(NotifyDecoderReady),revision,DecoderLength());
    }

    /// <summary>
    /// 最初の準備完了で全員の再生開始時刻を確定します。
    /// 引数 serial（int）は上映番号、duration（float）は動画の尺です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 4)]
    public void NotifyDecoderReady(int serial,float duration)
    {
        if (!Networking.IsOwner(gameObject) || mode != 1 || serial != revision) return;
        bool foundLength = mediaLength<=0 && duration>.05f && duration<float.MaxValue;
        if (clockRunning && !foundLength) return;
        if (foundLength) mediaLength=duration;
        if (!clockRunning) { startMs=Networking.GetServerTimeInMilliseconds(); clockRunning=true; }
        RequestSerialization();
        if (ready) ApplyTransport();
    }

    /// <summary>
    /// この端末のAVProのデコード済み動画を再生します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void BeginLocal()
    {
        if (!ready || !clockRunning || paused) return;
        playingHere = true;
        if (!decoder.IsPlaying) decoder.Play();
        AlignClock(.08f);
    }

    /// <summary>
    /// 実際の再生開始時に舞台へフレームを表示します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnVideoStart()
    {
        if (mode != 1 || issuedRevision != revision) return;
        // ライブ配信で準備通知より先に再生が始まった場合も、同じ共有時計を始動する。
        if (loading)
        {
            loading = false; ready = true; failed = false;
            if (!clockRunning) AnnounceReady();
        }
        if (!ready) return;
        playingHere = true;
        surface.SetFloat("_Mode",1);
        if (paused)
        {
            playingHere=false; decoder.Pause();
            SetStatus("一時停止しています。");
        }
        else SetStatus("動画を上映しています。");
        if (clockRunning) AlignClock(.08f);
    }

    /// <summary>
    /// 有限長の動画だけ、途中参加時や時計のずれを実際の再生位置に補正します。
    /// 引数 tolerance（float）は許容誤差の秒数です。返り値はvoidです。
    /// </summary>
    private void AlignClock(float tolerance)
    {
        float duration = decoder.GetDuration();
        if (!(duration > .05f && duration < float.MaxValue)) return;
        float desired = Mathf.Clamp(Age(),0,Mathf.Max(0,duration-.05f));
        if (Mathf.Abs(decoder.GetTime()-desired) > tolerance) decoder.SetTime(desired);
    }

    /// <summary>
    /// 動画の終端で本人の舞台を消し、所有者は停止状態を配信します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnVideoEnd()
    {
        if (mode != 1 || issuedRevision != revision || !playingHere) return;
        issuedRevision = -1; failed = true; ready = false; playingHere = false;
        surface.SetFloat("_Mode",0);
        SetStatus("上映が終了しました。");
        if (Networking.IsOwner(gameObject)) StopPlayback();
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(NotifyFinished),revision,decoder.GetDuration());
    }

    /// <summary>
    /// 所有者の端末だけで動画を開けなかった場合も、他端末の終了を共有時計で確認して停止します。
    /// 引数 serial（int）は上映番号、duration（float）は秒単位の長さです。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void NotifyFinished(int serial,float duration)
    {
        if (Networking.IsOwner(gameObject) && mode == 1 && clockRunning && serial == revision &&
            duration > 0 && Age()+1 >= duration) StopPlayback();
    }

    /// <summary>
    /// URL拒否や時間制限を表示します。
    /// 引数 error（VideoError）はSDKのエラー種別です。返り値はvoidです。
    /// </summary>
    public override void OnVideoError(VideoError error)
    {
        if (mode != 1 || issuedRevision != revision) return;
        if (error == VideoError.AccessDenied) LocalError("VRChatのURL設定で配信元を許可して再生してください。",false);
        else if (error == VideoError.InvalidURL) LocalError("動画を取得できません。URLを確認して再生してください。",false);
        else if (error == VideoError.RateLimited) LocalError("動画の読み込み間隔が短すぎます。",true);
        else LocalError("動画プレイヤーの読み込みに失敗しました。",true);
    }

    /// <summary>
    /// 端末単位の失敗を表示し、短い通信障害では再試行を予約します。
    /// 引数 message（string）は説明、retry（bool）は再試行の可否です。返り値はvoidです。
    /// </summary>
    private void LocalError(string message,bool retry)
    {
        issuedRevision = -1; loading = false; ready = false; playingHere = false;
        failed = !retry || attempts >= 3;
        nextLoad = Mathf.Max(nextLoad,Time.realtimeSinceStartup+5.6f);
        surface.SetFloat("_Mode",0);
        decoder.Stop();
        string followup=retry ? (failed ? " 再生で再試行できます。" : " 約6秒後に再試行します。") : "";
        SetStatus(message+followup);
    }

    // ----------------------------------------

    /// <summary>
    /// 停止中は入力欄を開き、再生中は全員で一時停止・再開を切り替えます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void TogglePlayback()
    {
        if (mode == 0) { PlayInput(); return; }
        if (failed) { RetryPlayback(); return; }
        if (clockRunning) RequestTransport(paused ? 2 : 1,0);
    }

    /// <summary>
    /// スライダーで選択中の時刻を表示し、操作が落ち着いたときに一度だけシークします。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void SeekChanged()
    {
        if (updatingPanel || !started || mode != 1 || !clockRunning || mediaLength <= 0) return;
        pendingSeek = true; seekAt = Time.realtimeSinceStartup + .32f;
        seekPosition = seek.value * mediaLength;
        ProgressText(seekPosition);
    }

    /// <summary>
    /// 全員の再生位置を10秒戻します。引数はありません。返り値はvoidです。
    /// </summary>
    public void BackTen() { if (mediaLength > 0) RequestTransport(3,Age()-10); }

    /// <summary>
    /// 全員の再生位置を10秒進めます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ForwardTen() { if (mediaLength > 0) RequestTransport(3,Age()+10); }

    /// <summary>
    /// 音量スライダーの値をこの端末だけの2Dステレオ出力に適用します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void VolumeChanged()
    {
        if (!volume || !speaker) return;
        speaker.volume = Mathf.Clamp01(volume.value);
        if (volumeText) volumeText.text = Mathf.RoundToInt(speaker.volume*100).ToString()+"%";
    }

    /// <summary>
    /// 現在の動画番号を添え、所有者へ再生操作を依頼します。
    /// 引数 action（int）は1が一時停止、2が再開、3がシーク、seconds（float）は目的時刻。返り値はvoidです。
    /// </summary>
    private void RequestTransport(int action,float seconds)
    {
        if (mode != 1 || !clockRunning) return;
        if (Networking.IsOwner(gameObject)) ChangeTransport(revision,action,seconds);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(ChangeTransport),revision,action,seconds);
    }

    /// <summary>
    /// 所有者が時刻と停止状態をひとまとめに記録し、読み込み直さず全員へ反映します。
    /// 引数 serial（int）は動画番号、action（int）は操作種別、seconds（float）はシーク先。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 8)]
    public void ChangeTransport(int serial,int action,float seconds)
    {
        if (!Networking.IsOwner(gameObject) || mode != 1 || serial != revision || !clockRunning) return;
        if ((action == 1 && paused) || (action == 2 && !paused) || action < 1 || action > 3) return;
        if (action == 3 && (mediaLength <= 0 || !(seconds > -float.MaxValue && seconds < float.MaxValue))) return;
        basePosition = action == 3 ? Mathf.Clamp(seconds,0,Mathf.Max(0,mediaLength-.08f)) : Age();
        if (action != 3) paused = action == 1;
        startMs = Networking.GetServerTimeInMilliseconds();
        transportVersion++;
        RequestSerialization();
        ApplyState();
    }

    /// <summary>
    /// 読み込みが整った受信者の端末で、共有操作を実際のデコーダーへ反映します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyTransport()
    {
        if (!ready || !clockRunning) return;
        if (paused)
        {
            playingHere = false;
            if (decoder.IsPlaying) decoder.Pause();
            AlignClock(.08f);
            surface.SetFloat("_Mode",1);
            SetStatus("一時停止しています。");
        }
        else
        {
            if (!playingHere || !decoder.IsPlaying) BeginLocal();
            else AlignClock(.08f);
            if (playingHere) SetStatus("動画を上映しています。");
        }
    }

    /// <summary>
    /// 進行状況と時刻をパネルに表示し、動画のない状態とライブのシーク操作を無効にします。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void RefreshPanel()
    {
        if (!seek) return;
        bool canSeek = mode == 1 && clockRunning && mediaLength > 0 && !failed;
        seek.interactable = canSeek;
        if (backButton) backButton.interactable = canSeek;
        if (forwardButton) forwardButton.interactable = canSeek;
        if (!pendingSeek)
        {
            float value = mode == 1 && clockRunning ? Age() : 0;
            updatingPanel = true;
            seek.value = canSeek ? Mathf.Clamp01(value/mediaLength) : 0;
            updatingPanel = false;
            ProgressText(value);
        }
        bool pauseSymbol = mode == 1 && clockRunning && !paused && !failed;
        if (playSymbol && playSymbol.activeSelf == pauseSymbol) playSymbol.SetActive(!pauseSymbol);
        if (pauseSymbolObject && pauseSymbolObject.activeSelf != pauseSymbol) pauseSymbolObject.SetActive(pauseSymbol);
        string key = pauseSymbol ? "一時停止" : "再生";
        if (transportText && transportText.text != key) transportText.text = key;
        string state = mode==0 ? "待機中" : failed ? "エラー" : !clockRunning || !ready ? "読込中" : paused ? "一時停止" : "再生中";
        if (stateText && stateText.text != state) stateText.text = state;
    }

    /// <summary>
    /// 時間表示を分秒または時分秒で整えます。引数 seconds（float）は経過秒、返り値（string）は表示用時刻です。
    /// </summary>
    private string FormatTime(float seconds)
    {
        int n=Mathf.FloorToInt(Mathf.Max(0,seconds)), h=n/3600, m=n/60%60, s=n%60;
        return (h>0 ? h.ToString()+":"+(m<10 ? "0" : "") : "")+m.ToString()+":"+(s<10 ? "0" : "")+s.ToString();
    }

    /// <summary>
    /// 現在時刻と尺、またはライブを表示します。引数 seconds（float）は表示したい再生位置。返り値はvoidです。
    /// </summary>
    private void ProgressText(float seconds)
    {
        if (!timeText) return;
        string txt = mode==1 && ready && clockRunning && mediaLength<=0 ? "ライブ" :
            FormatTime(mediaLength>0 ? Mathf.Min(seconds,mediaLength) : seconds)+" / "+(mediaLength>0 ? FormatTime(mediaLength) : "--:--");
        if (timeText.text != txt) timeText.text=txt;
    }

    /// <summary>
    /// 操作盤の状態欄を更新します。
    /// 引数 message（string）は日本語表示です。返り値はvoidです。
    /// </summary>
    private void SetStatus(string message) { if (status) status.text = message; }
}

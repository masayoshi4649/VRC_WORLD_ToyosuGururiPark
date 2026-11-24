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
    public Text sizeText, entryStatus;
    public Vector3 standardPosition, distantPosition;
    public Quaternion standardRotation, distantRotation;
    public float distantScale=1;
    [UdonSynced] public bool LargeScreen;
    private bool hasPose, appliedLarge;
    public GameObject playSymbol, pauseSymbolObject;
    public AudioSource speaker;
    public int roomId, localRoom;
    public bool videoEnabled = true;
    public ToyosuVideoController loadGate;
    [HideInInspector] public float allowLoadAt;
    public Text pageText, selectedText;
    public Button chooseButton, removeButton;

    [HideInInspector,UdonSynced] public VRCUrl[] entries = new VRCUrl[0];
    [HideInInspector,UdonSynced] public int[] entryIds = new int[0];
    public Text repeatText, shuffleText, bgmText, selectedPictureText, popupToggleText;
    public GameObject popupRoot;
    public ScrollRect popupScroll;
    public InputField titleInput;
    public Text nowTitle;
    public ToyosuVideoTitles titleReader;
    [HideInInspector] public float nextTitleRead;
    [UdonSynced] private string[] officialNames=new string[0], customNames=new string[0];
    private string pendingTitle="";
    public Text[] popupRows, popupMarks;
    public Button[] popupButtons;
    [UdonSynced] public int repeatMode;
    [UdonSynced] public bool shuffle, bgm;
    [UdonSynced] private int[] pictureModes=new int[0], played=new int[0], history=new int[0];
    [UdonSynced] private int historyAt=-1;
    private CanvasGroup popupGroup;
    private Vector3 popupHome;
    private bool popupOpen, animatingPopup;
    private float popupSince, savedScroll=1f, nextDistance;
    [UdonSynced] private int lastId, activeId;
    private int selectedId, selectedAt;
    private bool canWatch;
    private int formSequence, pendingForm, acceptedRegistration;
    private VRCUrl pendingLink=VRCUrl.Empty;
    private float formDeadline;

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
    private bool started, ready, loading, failed, playingHere, resend;
    private int revisionHere = -1, issuedRevision = -1, attempts;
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
        if (popupRoot)
        {
            popupHome=popupRoot.transform.position; popupGroup=popupRoot.GetComponent<CanvasGroup>();
            popupRoot.SetActive(false);
        }
        started = true;
        if (volume && speaker) { volume.value=speaker.volume; VolumeChanged(); }
        RefreshGate();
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
        SubmitUrl(entered,true);
    }

    /// <summary>
    /// すべての参加者の映像・音声を停止します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void StopPlayback() { RequestQueueAction(3,activeId); }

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
    /// 新たな上映番号と時計を、再生リストと同じ所有者から配信します。
    /// 引数 id（int）は登録番号で0は停止、link（VRCUrl）は動画です。返り値はvoidです。
    /// </summary>
    private void BeginEntry(int id,VRCUrl link)
    {
        if (id>0)
        {
            if (shuffle) MarkPlayed(id);
            Remember(id);
        }
        else { played=new int[0]; }
        activeId=id; mode=id==0 ? 0 : 1; url=link; revision++;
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
        if (mode == 1 && ready && !clockRunning) NotifyDecoderReady(revision,DecoderLength());
        RequestSerialization();
    }

    /// <summary>
    /// 屋外の参加者が画面の設置位置と寸法の変更を依頼します。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleScreenSize()
    {
        if (roomId!=0) return;
        if (Networking.IsOwner(gameObject)) SetScreenSize(!LargeScreen);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(SetScreenSize),!LargeScreen);
    }

    /// <summary>
    /// 所有者が選ばれた表示位置だけを保存し、同じ受信機と映像時計のまま全員に配信します。
    /// 引数 large（bool）は遠方の大画面の指定です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 8)]
    public void SetScreenSize(bool large)
    {
        if (roomId!=0 || !Networking.IsOwner(gameObject) || LargeScreen==large) return;
        LargeScreen=large; ApplyScreenSize(); RequestSerialization();
    }

    /// <summary>
    /// 屋外の映像を消灯せずに同じ表示面を移動し、操作盤に現在のモードを表示します。引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyScreenSize()
    {
        if (!started || roomId!=0 || !sizeText || (hasPose && appliedLarge==LargeScreen)) return;
        hasPose=true; appliedLarge=LargeScreen;
        var plane=picture.transform;
        plane.localPosition=LargeScreen ? distantPosition : standardPosition;
        plane.localRotation=LargeScreen ? distantRotation : standardRotation;
        plane.localScale=Vector3.one*(LargeScreen ? distantScale : 1f);
        sizeText.text=LargeScreen ? "標準に戻す" : "遠方大画面へ";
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
    /// この端末の視聴場所を指定します。引数 id（int）は屋外0、各テント1・2です。返り値はvoidです。
    /// </summary>
    public void SetListenerRoom(int id) { localRoom=id; RefreshGate(); }

    /// <summary>
    /// 参加者がいる部屋だけに音声と画面を届け、退室時にデコーダーを解放します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void RefreshGate()
    {
        bool visible=localRoom==roomId && videoEnabled;
        if (picture) picture.enabled=visible && !AudioOnly();
        if (!visible && popupOpen) ClosePopup();
        if (speaker) speaker.mute=!visible;
        bool changed=canWatch!=visible;
        canWatch=visible;
        if (!started || !changed) return;
        if (!visible)
        {
            bool running=issuedRevision>=0;
            loading=false; ready=false; playingHere=false; issuedRevision=-1;
            appliedTransport=-1; surface.SetFloat("_Mode",0);
            if (running) decoder.Stop();
        }
        else
        {
            failed=false; attempts=0;
            if (mode==1) SetStatus("動画の読み込みを待っています。");
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 入力したURLを再生順の末尾に追加します。引数はありません。返り値はvoidです。
    /// </summary>
    public void AddInput()
    {
        var link=input.GetUrl();
        if (VRCUrl.IsNullOrEmpty(link)) { InputMessage("追加する動画のURLを入力してください。"); return; }
        SubmitUrl(link,false);
    }

    /// <summary>
    /// URLを登録した本人へ中央の入力盤で結果を伝えます。引数 message（string）は結果です。返り値はvoidです。
    /// </summary>
    private void InputMessage(string message) { if (entryStatus) entryStatus.text=message; }

    /// <summary>
    /// 利用者の入力を所有者へ渡します。引数 link（VRCUrl）は登録する動画、begin（bool）は即時再生です。返り値はvoidです。
    /// </summary>
    private void SubmitUrl(VRCUrl link,bool begin)
    {
        string value=link.Get();
        if (value.Length>2048) { InputMessage("URLは2048文字以内で入力してください。"); return; }
        int existing=-1;
        for (int i=0;i<entries.Length;i++) if (entries[i].Get()==value) existing=i;
        if (existing>=0 && !begin)
        {
            selectedId=entryIds[existing]; selectedAt=existing; RefreshQueue();
            InputMessage("この動画は再生リストにあります。");
            return;
        }
        if (existing<0 && entries.Length>=64) { InputMessage("再生リストは64件までです。"); return; }
        if (existing<0 && !FitsSnapshot(value)) { InputMessage("長いURLが多く、これ以上追加できません。"); return; }
        string label=titleInput && titleReader ? titleReader.Safe(titleInput.text,96) : "";
        int request=0;
        if (!begin)
        {
            request=++formSequence; pendingTitle=titleInput ? titleInput.text : "";
            pendingForm=request; acceptedRegistration=0; pendingLink=link; formDeadline=Time.realtimeSinceStartup+12f;
            InputMessage("追加を確認しています。");
        }
        int player=Networking.LocalPlayer.playerId;
        if (Networking.IsOwner(gameObject)) AdmitNamedUrl(link,begin,player,request,label);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(AdmitNamedUrl),link,begin,player,request,label);
    }

    /// <summary>
    /// 所有者が重複・曲数・同期容量を確認し、登録番号または棄却理由を入力元へ返します。
    /// 引数 link（VRCUrl）は動画、begin（bool）は即時再生、player・request（int）は入力端末と操作番号です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void AdmitUrl(VRCUrl link,bool begin,int player,int request)
    { AdmitNamedUrl(link,begin,player,request,""); }

    /// <summary>
    /// URLと任意名を同じ操作として登録し、最終枠を所有者だけが確定します。
    /// 引数 link（VRCUrl）は動画、begin（bool）は即時再生、player・request（int）は端末と番号、label（string）は入力名です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void AdmitNamedUrl(VRCUrl link,bool begin,int player,int request,string label)
    {
        if (!Networking.IsOwner(gameObject) || VRCUrl.IsNullOrEmpty(link) || link.Get().Length>2048) return;
        int index=-1;
        for (int i=0;i<entries.Length;i++) if (entries[i].Get()==link.Get()) index=i;
        bool added=index<0;
        if (added)
        {
            if (entries.Length>=64) { ReplyForm(player,request,-1,0); return; }
            if (!FitsSnapshot(link.Get())) { ReplyForm(player,request,-2,0); return; }
            index=entries.Length;
            var links=new VRCUrl[index+1]; var ids=new int[index+1]; var modes=new int[index+1];
            for (int i=0;i<index;i++) { links[i]=entries[i]; ids[i]=entryIds[i]; modes[i]=PictureMode(i); }
            links[index]=link; ids[index]=++lastId;
            ReindexTitles(ids);
            if(titleReader)
            {
                customNames[index]=titleReader.Safe(label,96);
                string code=titleReader.VideoCode(link.Get());
                if(code!="")
                {
                    for(int i=0;i<index;i++)
                    {
                        if(officialNames[i]=="" || titleReader.VideoCode(entries[i].Get())!=code) continue;
                        officialNames[index]=officialNames[i];
                        break;
                    }
                }
            }
            entries=links; entryIds=ids; pictureModes=modes;
        }
        if (begin && entryIds[index]!=activeId) BeginEntry(entryIds[index],entries[index]);
        else if (added) { RefreshQueue(); RequestSerialization(); }
        if (!begin) ReplyForm(player,request,added ? 1 : 2,entryIds[index]);
    }

    /// <summary>
    /// 入力端末へだけ結果を適用します。引数 player・request・result・id（int）は端末、操作番号、結果、登録番号です。返り値はvoidです。
    /// </summary>
    private void ReplyForm(int player,int request,int result,int id)
    {
        if(request==0) return;
        if(player==Networking.LocalPlayer.playerId) AcceptForm(player,request,result,id);
        else SendCustomNetworkEvent(NetworkEventTarget.Others,nameof(AcceptForm),player,request,result,id);
    }

    /// <summary>
    /// 拒否時は入力を残して理由を表示し、受理時は共有リストの実データとの一致を待ちます。
    /// 引数 player・request・result・id（int）は端末、操作番号、結果、登録番号です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 12)]
    public void AcceptForm(int player,int request,int result,int id)
    {
        if(!Utilities.IsValid(Networking.LocalPlayer) || player!=Networking.LocalPlayer.playerId || request!=pendingForm || request==0) return;
        if(result==1 && id>0) { acceptedRegistration=id; ConfirmRegistration(); return; }
        bool same=!VRCUrl.IsNullOrEmpty(input.GetUrl()) && input.GetUrl().Get()==pendingLink.Get();
        pendingForm=0; acceptedRegistration=0; pendingLink=VRCUrl.Empty;
        if(!same) return;
        if (result==2) InputMessage("この動画は既にリストにあります。");
        else if(result==-1) InputMessage("リストが64曲に達しました。URLは入力欄に残っています。");
        else InputMessage("URLの合計サイズが上限に達しました。入力は残っています。");
    }

    /// <summary>
    /// 受理された登録番号とURLが同期済みのとき、その操作時の入力だけを消します。引数はありません。返り値はvoidです。
    /// </summary>
    private void ConfirmRegistration()
    {
        if(pendingForm==0 || acceptedRegistration<=0) return;
        int index=FindEntry(acceptedRegistration);
        if(index<0 || entries[index].Get()!=pendingLink.Get()) return;
        if(titleReader) titleReader.Prefer(acceptedRegistration);
        if (!VRCUrl.IsNullOrEmpty(input.GetUrl()) && input.GetUrl().Get()==pendingLink.Get() && (!titleInput || titleInput.text==pendingTitle))
        {
            input.SetUrl(VRCUrl.Empty); if(titleInput) titleInput.text=""; InputMessage("リストに追加しました。");
        }
        pendingForm=0; acceptedRegistration=0; pendingLink=VRCUrl.Empty;
    }

    /// <summary>
    /// 長い多言語URLをまとめても手動同期の1送信に収まることを確かめます。
    /// 引数 value（string）は追加するURLです。返り値（bool）は全件を同期できるかです。
    /// </summary>
    private bool FitsSnapshot(string value)
    {
        // UTF-16の各符号単位はUTF-8化で最大3バイト。配列の情報と上映中のURLの重複分は別途確保する。
        int chars=value.Length;
        for (int i=0;i<entries.Length;i++) chars+=entries[i].Get().Length;
        return chars+(entries.Length+1)*(160+96)<=72000;
    }

    /// <summary>
    /// 削除や順序変更の後でも同じ登録を識別します。引数 id（int）は登録番号です。返り値（int）は添字か−1です。
    /// </summary>
    private int FindEntry(int id)
    {
        for (int i=0;i<entryIds.Length;i++) if (entryIds[i]==id) return i;
        return -1;
    }

    /// <summary>
    /// 選択した登録番号を所有者へ送ります。引数 action（int）は操作種別、id（int）は登録番号です。返り値はvoidです。
    /// </summary>
    private void RequestQueueAction(int action,int id)
    {
        if (Networking.IsOwner(gameObject)) AmendQueue(action,id);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(AmendQueue),action,id);
    }

    /// <summary>
    /// 所有者が再生・削除・停止・順序変更を適用します。古い画面からの操作は登録番号で照合します。
    /// 引数 action（int）は1再生、2削除、3停止、4前へ、5後ろへ、id（int）は登録番号です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void AmendQueue(int action,int id)
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (action==3) { if (mode==1 && id==activeId) BeginEntry(0,VRCUrl.Empty); return; }
        if (action==6 || action==7)
        {
            if (id!=activeId) return;
            if (action==6) StepBack(); else StepNext(true);
            return;
        }
        int index=FindEntry(id);
        if (index<0) return;
        if (action==1)
        {
            if (id!=activeId) BeginEntry(id,entries[index]);
            else if (paused) ChangeTransport(revision,2,0);
            return;
        }
        if (action==2)
        {
            var links=new VRCUrl[entries.Length-1]; var ids=new int[links.Length]; var modes=new int[links.Length];
            for (int i=0;i<links.Length;i++)
            {
                int source=i<index ? i : i+1;
                links[i]=entries[source]; ids[i]=entryIds[source]; modes[i]=PictureMode(source);
            }
            ReindexTitles(ids); entries=links; entryIds=ids; pictureModes=modes;
            ForgetPlayed(id);
            if (activeId==id)
            {
                int next=shuffle ? PickShuffle(repeatMode!=0) : index;
                if (!shuffle && next>=ids.Length && repeatMode!=0) next=0;
                StartIndex(next);
                return;
            }
        }
        else if (action==4 || action==5)
        {
            int dest=index+(action==4 ? -1 : 1);
            if (dest<0 || dest>=entries.Length) return;
            int style=PictureMode(index); EnsurePictureModes(); pictureModes[index]=pictureModes[dest]; pictureModes[dest]=style;
            var swap=entries[dest]; entries[dest]=entries[index]; entries[index]=swap;
            var ids=(int[])entryIds.Clone(); ids[index]=entryIds[dest]; ids[dest]=id; ReindexTitles(ids); entryIds=ids;
        }
        else return;
        RefreshQueue(); RequestSerialization();
    }

    /// <summary>
    /// 次の登録を開始し、末尾で時計を止めます。引数はありません。返り値はvoidです。
    /// </summary>
    private void FinishEntry()
    {
        if (repeatMode==1 && activeId>0) { StartIndex(FindEntry(activeId)); return; }
        StepNext(false);
    }

    /// <summary>
    /// 指定した曲を開き、候補が無いときは共有再生を止めます。引数 index（int）は曲の添字です。返り値はvoidです。
    /// </summary>
    private void StartIndex(int index)
    {
        if (index>=0 && index<entries.Length) BeginEntry(entryIds[index],entries[index]);
        else BeginEntry(0,VRCUrl.Empty);
    }

    /// <summary>
    /// 再生済みの登録番号を一巡につき一度だけ記録します。引数 id（int）は登録番号です。返り値はvoidです。
    /// </summary>
    private void MarkPlayed(int id)
    {
        if (System.Array.IndexOf((System.Array)played,id)>=0) return;
        var updated=new int[played.Length+1]; System.Array.Copy(played,updated,played.Length);
        updated[played.Length]=id; played=updated;
    }

    /// <summary>
    /// 削除された曲を一巡の集合から除きます。引数 id（int）は登録番号です。返り値はvoidです。
    /// </summary>
    private void ForgetPlayed(int id)
    {
        int found=System.Array.IndexOf((System.Array)played,id);
        if (found<0) return;
        var updated=new int[played.Length-1];
        for(int i=0;i<updated.Length;i++) updated[i]=played[i<found ? i : i+1];
        played=updated;
    }

    /// <summary>
    /// 手動選曲を含む実順を最大128曲記録し、前へ戻った後の新しい選曲で後続履歴を置き換えます。
    /// 引数 id（int）は再生を始める登録番号です。返り値はvoidです。
    /// </summary>
    private void Remember(int id)
    {
        if (historyAt>=0 && historyAt<history.Length && history[historyAt]==id) return;
        int keep=Mathf.Min(historyAt+1,127);
        var updated=new int[keep+1];
        if (keep>0) System.Array.Copy(history,historyAt+1-keep,updated,0,keep);
        updated[keep]=id; history=updated; historyAt=keep;
    }

    /// <summary>
    /// 現在も一覧にある直前・直後の実再生履歴を探します。
    /// 引数 step（int）は前に戻る場合−1、先に進む場合1です。返り値（int）は履歴の添字、見つからなければ−1です。
    /// </summary>
    private int HistoryNeighbor(int step)
    {
        int first=activeId==0 && step<0 ? historyAt : historyAt+step;
        for (int i=first;i>=0 && i<history.Length;i+=step)
            if (history[i]!=activeId && FindEntry(history[i])>=0) return i;
        return -1;
    }

    /// <summary>
    /// 所有者が一巡の未再生曲を均等に選び、次の周回の先頭には直前とは別の曲を選びます。
    /// 引数 wrap（bool）は全曲終了後の新しい周回を許す指定です。返り値（int）は曲の添字または−1です。
    /// </summary>
    private int PickShuffle(bool wrap)
    {
        int result=-1, count=0;
        for (int i=0;i<entryIds.Length;i++)
        {
            if (System.Array.IndexOf((System.Array)played,entryIds[i])>=0) continue;
            count++;
            if (Random.Range(0,count)==0) result=i;
        }
        if (count>0 || !wrap || entryIds.Length==0) return result;
        played=new int[0];
        int previous=FindEntry(activeId);
        if (entryIds.Length<2 || previous<0) return Random.Range(0,entryIds.Length);
        result=Random.Range(0,entryIds.Length-1);
        return result<previous ? result : result+1;
    }

    /// <summary>
    /// 次の実再生履歴・未再生曲またはリストの次曲を始めます。
    /// 引数 manual（bool）は手動操作で1曲リピートに縛られず前後に移動する指定です。返り値はvoidです。
    /// </summary>
    private void StepNext(bool manual)
    {
        if (entries.Length==0) { if(activeId>0) StartIndex(-1); return; }
        if (manual && shuffle && activeId>0)
        {
            int forward=HistoryNeighbor(1);
            if (forward>=0) { historyAt=forward; StartIndex(FindEntry(history[forward])); return; }
        }
        int index=FindEntry(activeId)+1;
        if (shuffle) index=PickShuffle(manual || repeatMode==2);
        else if (index>=entries.Length && (manual || repeatMode==2)) index=0;
        StartIndex(index);
    }

    /// <summary>
    /// シャッフルは実際に流した直前の曲、通常順は一覧の前の曲を開きます。引数はありません。返り値はvoidです。
    /// </summary>
    private void StepBack()
    {
        if (entries.Length==0) return;
        if (shuffle)
        {
            int back=HistoryNeighbor(-1);
            if (back<0) return;
            historyAt=back; StartIndex(FindEntry(history[back])); return;
        }
        int index=FindEntry(activeId)-1; StartIndex(index<0 ? entries.Length-1 : index);
    }

    /// <summary>
    /// 前に戻る操作を所有者に渡します。引数はありません。返り値はvoidです。
    /// </summary>
    public void PreviousTrack() { RequestQueueAction(6,activeId); }

    /// <summary>
    /// 現在の曲を飛ばし、次の曲へ進めます。引数はありません。返り値はvoidです。
    /// </summary>
    public void NextTrack() { RequestQueueAction(7,activeId); }

    /// <summary>
    /// 選択項目を再生します。引数はありません。返り値はvoidです。
    /// </summary>
    public void PlaySelected() { RequestQueueAction(1,selectedId); }
    /// <summary>
    /// 選択項目をリストから除きます。引数はありません。返り値はvoidです。
    /// </summary>
    public void RemoveSelected() { RequestQueueAction(2,selectedId); }
    /// <summary>
    /// 選択項目の順序を一つ上げます。引数はありません。返り値はvoidです。
    /// </summary>
    public void MoveEarlier() { RequestQueueAction(4,selectedId); }
    /// <summary>
    /// 選択項目の順序を一つ下げます。引数はありません。返り値はvoidです。
    /// </summary>
    public void MoveLater() { RequestQueueAction(5,selectedId); }

    // ----------------------------------------

    /// <summary>
    /// 選択中のエリアのリピートを通常・1曲・全曲の順に切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void CycleRepeat() { RequestOption(0,0,(repeatMode+1)%3); }

    /// <summary>
    /// 当該プレイヤーのランダム再生を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleShuffle() { RequestOption(1,0,shuffle ? 0 : 1); }

    /// <summary>
    /// 当該プレイリストの画面表示を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleBgm() { RequestOption(2,0,bgm ? 0 : 1); }

    /// <summary>
    /// 選んだ曲の画面を「一覧設定・音だけ・映像あり」の順に変更します。引数はありません。返り値はvoidです。
    /// </summary>
    public void CycleSelectedPicture()
    {
        int at=FindEntry(selectedId);
        if (at>=0) RequestOption(3,selectedId,(PictureMode(at)+1)%3);
    }

    /// <summary>
    /// 所有者へ指定値を送り、重複したネットワーク要求は同一の結果にします。
    /// 引数 option・id・value（int）は設定種別、登録番号、選んだ値です。返り値はvoidです。
    /// </summary>
    private void RequestOption(int option,int id,int value)
    {
        if (Networking.IsOwner(gameObject)) SetOption(option,id,value);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(SetOption),option,id,value);
    }

    /// <summary>
    /// 所有者が曲順・映像設定を確定し、時計やデコーダーを触らずに共有します。
    /// 引数 option・id・value（int）は設定種別、登録番号、選んだ値です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void SetOption(int option,int id,int value)
    {
        if (!Networking.IsOwner(gameObject) || value<0 || value>2) return;
        if (option==0) repeatMode=value;
        else if (option==1 && value<2)
        {
            if (shuffle==(value==1)) return;
            shuffle=value==1; played=new int[0];
            if (shuffle && activeId>0) MarkPlayed(activeId);
        }
        else if (option==2 && value<2) bgm=value==1;
        else if (option==3)
        {
            int index=FindEntry(id);
            if (index<0) return;
            EnsurePictureModes(); pictureModes[index]=value;
        }
        else return;
        picture.enabled=canWatch && !AudioOnly();
        RefreshQueue(); RequestSerialization();
    }

    /// <summary>
    /// 曲の映像指定を読みます。引数 index（int）は登録の添字です。返り値（int）は0継承、1非表示、2表示です。
    /// </summary>
    private int PictureMode(int index)
    {
        return index>=0 && index<pictureModes.Length ? pictureModes[index] : 0;
    }

    /// <summary>
    /// 従来の登録も引き継ぎ、曲別の指定配列と登録数をそろえます。引数はありません。返り値はvoidです。
    /// </summary>
    private void EnsurePictureModes()
    {
        if (pictureModes.Length==entryIds.Length) return;
        var updated=new int[entryIds.Length];
        System.Array.Copy(pictureModes,updated,Mathf.Min(pictureModes.Length,updated.Length));
        pictureModes=updated;
    }

    /// <summary>
    /// 現在の一曲にリスト設定と曲ごとの上書きを適用します。引数はありません。返り値（bool）は画面を消して音を流す指定です。
    /// </summary>
    private bool AudioOnly()
    {
        int setting=PictureMode(FindEntry(activeId));
        return setting==1 || (setting==0 && bgm);
    }

    // ----------------------------------------

    /// <summary>
    /// 自分の端末だけにスクロールできる曲一覧を開閉します。引数はありません。返り値はvoidです。
    /// </summary>
    public void TogglePopup()
    {
        if (!popupRoot) return;
        if (popupOpen) { ClosePopup(); return; }
        if (localRoom!=roomId || !videoEnabled) return;
        popupOpen=true; animatingPopup=true;
        if(titleReader && selectedId>0) titleReader.Prefer(selectedId);
        if (popupToggleText) popupToggleText.text="リストを閉じる";
        popupSince=Time.realtimeSinceStartup; nextDistance=popupSince+.5f;
        popupRoot.SetActive(true);
        if (popupGroup) popupGroup.alpha=0f;
        popupRoot.transform.position=popupHome-Vector3.up*.08f;
        RefreshQueue();
        if (popupScroll)
        {
            popupScroll.StopMovement();
            popupScroll.verticalNormalizedPosition=savedScroll;
            var anchored=popupScroll.content.anchoredPosition;
            float travel=Mathf.Max(0f,popupScroll.content.rect.height-popupScroll.viewport.rect.height);
            anchored.y=(1f-savedScroll)*travel; popupScroll.content.anchoredPosition=anchored;
        }
    }

    /// <summary>
    /// 選択とスクロール位置を残して、手元の一覧を閉じます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ClosePopup()
    {
        if (!popupRoot || !popupOpen) return;
        if (popupScroll)
        {
            float travel=popupScroll.content.rect.height-popupScroll.viewport.rect.height;
            savedScroll=travel>.5f ? 1f-Mathf.Clamp01(popupScroll.content.anchoredPosition.y/travel) : 1f;
            popupScroll.StopMovement();
        }
        popupOpen=false; animatingPopup=false;
        if (popupToggleText) popupToggleText.text="リストを開く";
        popupRoot.SetActive(false); popupRoot.transform.position=popupHome;
    }

    /// <summary>
    /// 一覧を0.2秒で8cm持ち上げ、設備から離れたら閉じます。
    /// 引数 now（float）は端末の実時間です。返り値はvoidです。
    /// </summary>
    private void UpdatePopup(float now)
    {
        if (animatingPopup)
        {
            float t=Mathf.Clamp01((now-popupSince)/.2f);
            float visible=t*t*(3f-2f*t);
            if (popupGroup) popupGroup.alpha=visible;
            popupRoot.transform.position=popupHome-Vector3.up*(.08f*(1f-visible));
            if(t>=1f) animatingPopup=false;
        }
        if (now<nextDistance || !Utilities.IsValid(Networking.LocalPlayer)) return;
        nextDistance=now+.4f;
        if ((Networking.LocalPlayer.GetPosition()-popupHome).sqrMagnitude>30.25f) ClosePopup();
    }

    /// <summary>
    /// 押されたスクロール行を登録番号で選びます。引数 index（int）は一覧全体の添字です。返り値はvoidです。
    /// </summary>
    public void SelectAbsolute(int index)
    {
        if (index<0 || index>=entryIds.Length) return;
        selectedId=entryIds[index]; selectedAt=index; if(titleReader) titleReader.Prefer(selectedId); RefreshQueue();
    }

    /// <summary>
    /// 登録番号を照合して、残っている曲の正式名と任意名を編集後の並びへ写します。
    /// 引数 ids（int[]）は新しい順番です。返り値はvoidです。
    /// </summary>
    private void ReindexTitles(int[] ids)
    {
        var official=new string[ids.Length]; var custom=new string[ids.Length];
        for(int i=0;i<ids.Length;i++)
        {
            int old=FindEntry(ids[i]); official[i]=OfficialTitleAt(old);
            custom[i]=old>=0 && old<customNames.Length && customNames[old]!=null ? customNames[old] : "";
        }
        officialNames=official; customNames=custom;
    }

    /// <summary>
    /// 元ページから確認できた正式名を取得します。引数 index（int）は一覧の添字です。返り値（string）は正式名、未取得なら空です。
    /// </summary>
    public string OfficialTitleAt(int index)
    {
        return index>=0 && index<officialNames.Length && officialNames[index]!=null ? officialNames[index] : "";
    }

    /// <summary>
    /// 手動で付けた名前、正式名、動画IDまたはファイル名の順に曲の名前を表示します。
    /// 引数 index（int）は一覧の添字です。返り値（string）は一行に整えた曲名です。
    /// </summary>
    public string TitleAt(int index)
    {
        if(index<0 || index>=entryIds.Length) return "";
        if(index<customNames.Length && !string.IsNullOrEmpty(customNames[index])) return customNames[index];
        string official=OfficialTitleAt(index);
        if(official!="") return official;
        return titleReader ? titleReader.Fallback(entryIds[index],entries[index].Get()) : "動画ファイル ・ "+entryIds[index];
    }

    /// <summary>
    /// 選択中の登録番号へ指定名を適用し、空入力の場合は自動名へ戻します。引数はありません。返り値はvoidです。
    /// </summary>
    public void RenameSelected()
    {
        if(!titleInput || !titleReader || FindEntry(selectedId)<0) return;
        string name=titleReader.Safe(titleInput.text,96);
        if(Networking.IsOwner(gameObject)) SetTitle(selectedId,name);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(SetTitle),selectedId,name);
    }

    /// <summary>
    /// 所有者が曲名の変更を確定して各参加者に配信します。引数 id（int）は登録番号、name（string）は希望名です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 8)]
    public void SetTitle(int id,string name)
    {
        if(!Networking.IsOwner(gameObject) || !titleReader) return;
        int index=FindEntry(id); if(index<0) return;
        if(customNames.Length!=entryIds.Length) ReindexTitles(entryIds);
        customNames[index]=titleReader.Safe(name,96); RefreshQueue(); RequestSerialization();
    }

    /// <summary>
    /// 公式ページを読めた端末から結果を所有者へ渡します。引数 id（int）は登録番号、code・name（string）は動画IDと正式名です。返り値はvoidです。
    /// </summary>
    public void OfferTitle(int id,string code,string name)
    {
        if(Networking.IsOwner(gameObject)) AcceptOfficialTitle(id,code,name);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(AcceptOfficialTitle),id,code,name);
    }

    /// <summary>
    /// 同期中の登録番号・元URL・動画IDが一致した曲に正式名を保存し、同一動画の別表記にも適用します。
    /// 引数 id（int）は元の登録番号、code・name（string）は動画IDと取得名です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 5)]
    public void AcceptOfficialTitle(int id,string code,string name)
    {
        if(!Networking.IsOwner(gameObject) || !titleReader || string.IsNullOrEmpty(code)) return;
        int at=FindEntry(id);
        if(at<0 || titleReader.VideoCode(entries[at].Get())!=code) return;
        name=titleReader.Safe(name,160); if(name=="") return;
        if(officialNames.Length!=entryIds.Length) ReindexTitles(entryIds);
        bool changed=false;
        for(int i=0;i<entries.Length;i++)
        {
            if(OfficialTitleAt(i)!="" || titleReader.VideoCode(entries[i].Get())!=code) continue;
            officialNames[i]=name; changed=true;
        }
        if(changed) { RefreshQueue(); RequestSerialization(); }
    }

    /// <summary>
    /// 各端末の固定盤と手元の一覧に件数・選択・共有再生モードを反映します。引数はありません。返り値はvoidです。
    /// </summary>
    private void RefreshQueue()
    {
        ConfirmRegistration();
        int count=entries.Length;
        int selection=FindEntry(selectedId);
        if (selection<0 && count>0) { selection=Mathf.Clamp(selectedAt,0,count-1); selectedId=entryIds[selection]; }
        if (count==0) { selectedId=0; savedScroll=1f; }
        selectedAt=Mathf.Max(0,selection);
        if (pageText) pageText.text=count+" 曲";
        if (chooseButton) chooseButton.interactable=selection>=0;
        if (removeButton) removeButton.interactable=selection>=0;
        if (selectedText) selectedText.text=selection>=0 ? TitleAt(selection) : "動画を追加してください";
        if (nowTitle) nowTitle.text=TitleAt(FindEntry(activeId));
        if (repeatText) repeatText.text=repeatMode==0 ? "リピート：オフ" : (repeatMode==1 ? "リピート：1曲" : "リピート：全曲");
        if (shuffleText) shuffleText.text=shuffle ? "ランダム：オン" : "ランダム：オフ";
        if (bgmText) bgmText.text=bgm ? "画面：オフ" : "画面：オン";
        if (selectedPictureText)
        {
            int setting=PictureMode(selection);
            selectedPictureText.text=setting==0 ? "画面：リスト設定" : (setting==1 ? "画面：オフ" : "画面：オン");
        }
        if (!popupOpen || popupRows==null || popupButtons==null) return;
        if (popupScroll && popupScroll.content) popupScroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,count*56f);
        for(int i=0;i<popupRows.Length && i<popupButtons.Length;i++)
        {
            bool used=i<count;
            if (popupButtons[i].gameObject.activeSelf!=used) popupButtons[i].gameObject.SetActive(used);
            if (used)
            {
                popupRows[i].text=TitleAt(i);
                if(popupMarks!=null && i<popupMarks.Length && popupMarks[i])
                    popupMarks[i].text=(entryIds[i]==selectedId ? "●" : "　")+(entryIds[i]==activeId ? "▶" : "　");
            }
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 新しい上映に限って以前のデコーダーを停止し、出力状態を初期化します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyState()
    {
        if (!started) return;
        ApplyScreenSize();
        picture.enabled=canWatch && !AudioOnly();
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
        RefreshQueue();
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
        if (popupOpen) UpdatePopup(now);
        if (pendingForm>0 && now>=formDeadline)
        {
            if (!VRCUrl.IsNullOrEmpty(input.GetUrl()) && input.GetUrl().Get()==pendingLink.Get())
                InputMessage("登録を確認できませんでした。URLを残したまま再試行できます。");
            pendingForm=0; acceptedRegistration=0; pendingLink=VRCUrl.Empty;
        }
        if (resend && now >= resendAt && Networking.IsOwner(gameObject)) { resend = false; RequestSerialization(); }
        if (pendingSeek && now>=seekAt)
        {
            pendingSeek=false;
            RequestTransport(3,seekPosition);
        }
        if (now>=panelAt) { panelAt=now+.24f; RefreshPanel(); }
        if (mode == 0) return;
        // 所有者が屋外にいて室内のデコーダーを開いていなくても曲順を進める。
        if (Networking.IsOwner(gameObject) && clockRunning && !paused && mediaLength>.05f &&
            basePosition+(Networking.GetServerTimeInMilliseconds()-startMs)*.001f>=mediaLength+.65f)
        {
            FinishEntry();
            return;
        }
        if (!canWatch) return;
        if (!ready && !loading && !failed && !VRCUrl.IsNullOrEmpty(url) &&
            now >= nextLoad && (!loadGate || now>=loadGate.allowLoadAt))
        {
            issuedRevision = revision; attempts++; loading = true; loadStarted = now;
            nextLoad = now + 5.6f;
            if (loadGate) loadGate.allowLoadAt=nextLoad;
            SetStatus("動画を読み込んでいます…");
            decoder.LoadURL(url);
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
        ApplyState();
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
        if (ready) ApplyState();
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
    /// 動画の終端で本人の舞台を消し、所有者に次の登録の開始を通知します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnVideoEnd()
    {
        if (mode != 1 || issuedRevision != revision || !playingHere) return;
        issuedRevision = -1; failed = true; ready = false; playingHere = false;
        surface.SetFloat("_Mode",0);
        SetStatus("上映が終了しました。");
        if (Networking.IsOwner(gameObject)) FinishEntry();
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(NotifyFinished),revision,decoder.GetDuration());
    }

    /// <summary>
    /// 所有者が別室にいる場合も、視聴中の端末から受けた終了通知を共有時計と照合して次の登録に進みます。
    /// 引数 serial（int）は上映番号、duration（float）は秒単位の長さです。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 2)]
    public void NotifyFinished(int serial,float duration)
    {
        if (!Networking.IsOwner(gameObject) || mode!=1 || !clockRunning || paused || serial!=revision) return;
        float length=mediaLength>0 ? mediaLength : duration;
        bool finite=length>.05f && length<float.MaxValue;
        if ((finite && Age()+1>=length) || (!finite && Age()>.5f)) FinishEntry();
    }

    /// <summary>
    /// URL拒否や時間制限を表示します。
    /// 引数 error（VideoError）はSDKのエラー種別です。返り値はvoidです。
    /// </summary>
    public override void OnVideoError(VideoError error)
    {
        if (mode != 1 || issuedRevision != revision) return;
        if (error == VideoError.AccessDenied) LocalError("VRChatのURL設定で配信元を許可して再生してください。",false);
        else if (error == VideoError.InvalidURL && (playingHere || ready)) LocalError("再生中の配信への接続が切れました。",true);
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
        appliedTransport=-1;
        failed = !retry || attempts >= 3;
        nextLoad = Mathf.Max(nextLoad,Time.realtimeSinceStartup+5.6f);
        surface.SetFloat("_Mode",0);
        decoder.Stop();
        string followup=retry ? (failed ? " 再生で再試行できます。" : " 約6秒後に再試行します。") : "";
        SetStatus(message+followup);
    }

    // ----------------------------------------

    /// <summary>
    /// 停止中は選曲した動画を開き、再生中は全員で一時停止・再開を切り替えます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void TogglePlayback()
    {
        if (mode == 0)
        {
            if (entries.Length>0) RequestQueueAction(1,FindEntry(selectedId)>=0 ? selectedId : entryIds[0]);
            else PlayInput();
            return;
        }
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

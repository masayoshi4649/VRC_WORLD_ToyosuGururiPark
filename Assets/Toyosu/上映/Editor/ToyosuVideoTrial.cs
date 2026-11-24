using System.Linq;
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
                CheckQueueAndRooms();
                ToyosuParkPickupTrial.Verify();
                ToyosuInkAppearanceProof.Verify();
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
        var display=Read<MeshRenderer>("picture"); var texture=display.sharedMaterial.GetTexture("_MainTex");
        int revision=Read<int>("revision"), transport=Read<int>("transportVersion"), issued=Read<int>("issuedRevision");
        var ids=(int[])Read<int[]>("entryIds").Clone(); float pausedAt=Read<float>("basePosition");
        var size=Read<Text>("sizeText").GetComponentInParent<Button>();
        for (int i=0;i<2;i++)
        {
            size.onClick.Invoke(); bool large=i==0;
            if (Read<bool>("LargeScreen")!=large || display.transform.localPosition!=Read<Vector3>(large ? "distantPosition" : "standardPosition") ||
                display.sharedMaterial.GetTexture("_MainTex")!=texture || Read<int>("revision")!=revision || Read<int>("issuedRevision")!=issued ||
                Read<int>("transportVersion")!=transport || Read<float>("basePosition")!=pausedAt || !Read<bool>("paused") ||
                !Read<int[]>("entryIds").SequenceEqual(ids))
                throw new InvalidDataException("上映サイズの変更が位置・同期時計・再生機・再生リストを保持できません。");
        }
        controller.SendCustomEvent("TogglePlayback");
        if (Read<bool>("paused") || Mathf.Abs(Read<float>("basePosition")-60)>.02f) throw new InvalidDataException("同じ位置から再開できません。");
        command=Read<int>("transportVersion");
        float savedVolume=volume.value; volume.value=.31f;
        if (Mathf.Abs(output.volume-.31f)>.01f || Read<int>("transportVersion")!=command || Read<Text>("volumeText").text!="31%")
            throw new InvalidDataException("ローカル音量と表示が一致しません。");
        volume.value=savedVolume;
        Debug.Log("動画盤の一時停止17.5秒、シーク60秒、上映中の二つの位置と寸法・同じデコーダーとリストの保持、同位置再開、手元音量31%を確認しました。");
    }

    /// <summary>
    /// 実行中のＵｄｏｎの変数を読み取ります。
    /// 引数 name（string）は変数名、返り値（T）は現在値です。
    /// </summary>
    static T Read<T>(string name) { return (T)controller.GetProgramVariable(name); }

    /// <summary>
    /// 本番の各盤から追加・重複・改順・共有再生・削除・曲送りを実行し、三系統の音像の排他性を確かめます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void CheckQueueAndRooms()
    {
        var input=Read<VRCUrlInputField>("input");
        for (int i=0;i<5;i++)
        {
            input.SetUrl(new VRCUrl(TestUrl+"?曲="+i));
            controller.SendCustomEvent("AddInput");
        }
        input.SetUrl(new VRCUrl(TestUrl+"?曲=0")); controller.SendCustomEvent("AddInput");
        if (Read<int[]>("entryIds").Length!=5 || Read<int>("mode")!=0) throw new InvalidDataException("追加・重複防止が一致しません。");
        controller.SendCustomEvent("TogglePopup"); Choose(4);
        if (Read<int>("selectedId")!=5) throw new InvalidDataException("5番目のスクロール行の選択が一致しません。");
        controller.SendCustomEvent("MoveEarlier");
        Choose(2); controller.SendCustomEvent("PlaySelected");
        if (Read<int>("activeId")!=3 || Read<int[]>("entryIds")[3]!=5) throw new InvalidDataException("選曲と順序変更が一致しません。");
        int serial=Read<int>("revision");
        Choose(0); controller.SendCustomEvent("RemoveSelected");
        if (Read<int>("revision")!=serial || Read<int>("activeId")!=3) throw new InvalidDataException("別項目の削除で上映を再起動しました。");
        controller.SetProgramVariable("playingHere",true);
        controller.SetProgramVariable("issuedRevision",serial);
        controller.SendCustomEvent("_onVideoEnd");
        if (Read<int>("activeId")!=5) throw new InvalidDataException("動画終了で並べ替え後の次の登録へ進みません。");
        Choose(2); controller.SendCustomEvent("RemoveSelected");
        if (Read<int>("activeId")!=4) throw new InvalidDataException("上映項目の削除で後続に進みません。");
        controller.SendCustomEvent("StopPlayback");
        for (int i=0;i<3;i++) { Choose(0); controller.SendCustomEvent("RemoveSelected"); }
        if (Read<int[]>("entryIds").Length!=0) throw new InvalidDataException("停止後にリストを空にできません。");

        // ----------------------------------------
        CheckOptions();
        CheckTitleEditing();
        var decks=new UdonBehaviour[3];
        decks[0]=controller;
        for (int i=1;i<3;i++) decks[i]=GameObject.Find("テント"+i+"の上映・同期と再生").GetComponent<UdonBehaviour>();
        for(int id=0;id<3;id++)
        {
            var deck=decks[id];
            var control=((Slider)deck.GetProgramVariable("seek")).GetComponentInParent<Canvas>();
            var inputBoard=((VRCUrlInputField)deck.GetProgramVariable("input")).GetComponentInParent<Canvas>();
            var listBoard=((Text)deck.GetProgramVariable("pageText")).GetComponentInParent<Canvas>();
            var popup=(GameObject)deck.GetProgramVariable("popupRoot");
            var transportLabels=control.GetComponentsInChildren<Button>(true)
                .Select(button=>button.GetComponentInChildren<Text>(true)?.text).ToArray();
            if (transportLabels.Count(label=>label=="前")!=1 || transportLabels.Count(label=>label=="次")!=1)
                throw new InvalidDataException("再生パネルの「前」「次」の表記が違います。室番号 "+id);
            if(control==inputBoard || inputBoard!=listBoard || !popup || popup.activeSelf || !popup.GetComponent<CanvasGroup>() ||
                Vector3.Dot(inputBoard.transform.position-control.transform.position,control.transform.right)<1f ||
                control.GetComponentsInChildren<Button>(true).Any(button=>button.name.Contains("10秒")) ||
                inputBoard.GetComponentsInChildren<Button>(true).Count(button=>button.name=="再生リストに追加")!=1 ||
                control.GetComponentsInChildren<Button>(true).Count(button=>button.name=="上映サイズを切替")!=(id==0 ? 1 : 0))
                throw new InvalidDataException("操作盤・入力盤・個人用リストの配置と操作構成が一致しません。室番号 "+id);
        }
        for (int room=0;room<3;room++)
        {
            for (int id=0;id<3;id++)
            {
                var deck=decks[id]; deck.SetProgramVariable("localRoom",room); deck.SendCustomEvent("RefreshGate");
                var screen=(MeshRenderer)deck.GetProgramVariable("picture");
                var speaker=(AudioSource)deck.GetProgramVariable("speaker");
                if (screen.enabled!=(id==room) || speaker.mute==(id==room)) throw new InvalidDataException("音声または画面が別の部屋へ漏れています。");
                for (int other=0;other<id;other++)
                    if (((MeshRenderer)decks[other].GetProgramVariable("picture")).sharedMaterial==screen.sharedMaterial)
                        throw new InvalidDataException("部屋間で動画用材質が共有されています。");
            }
        }
        foreach (var deck in decks) { deck.SetProgramVariable("localRoom",0); deck.SendCustomEvent("RefreshGate"); }
        Debug.Log("上映リスト・重複排除・スクロール選択・順序・次曲・途中削除と屋外／二室の音声・画面切替に合格しました。");
    }

    /// <summary>
    /// 実際のスクロールリストのボタンから対象を選びます。引数 index（int）は登録の添字です。返り値はvoidです。
    /// </summary>
    static void Choose(int index) { Read<Button[]>("popupButtons")[index].onClick.Invoke(); }

    /// <summary>
    /// 固定盤で入力した曲名が選曲・改名・並べ替え・削除を通じて同じ曲を指すか確認します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void CheckTitleEditing()
    {
        var input=Read<VRCUrlInputField>("input");
        var names=Read<InputField>("titleInput");
        var buttons=names.GetComponentInParent<Canvas>().GetComponentsInChildren<Button>();
        var add=buttons.Single(button=>button.name=="再生リストに追加");
        var rename=buttons.Single(button=>button.name=="選択した曲の名前を変更");
        var rows=Read<Text[]>("popupRows");
        input.SetUrl(new VRCUrl(TestUrl+"?名前の検査=1"));
        names.text="夕暮れの東京湾"; add.onClick.Invoke();
        input.SetUrl(new VRCUrl(TestUrl+"?名前の検査=2"));
        names.text=""; add.onClick.Invoke();
        controller.SendCustomEvent("TogglePopup"); Choose(0);
        if (rows[0].text!="夕暮れの東京湾" || string.IsNullOrWhiteSpace(rows[1].text))
            throw new InvalidDataException("入力した曲名またはタイトル未取得時の代替表示がありません。");

        // ----------------------------------------
        controller.SendCustomEvent("PlaySelected");
        names.text="東京湾の夜景"; rename.onClick.Invoke();
        controller.SendCustomEvent("MoveLater");
        if (rows[1].text!="東京湾の夜景" || rows[0].text=="東京湾の夜景" ||
            !Read<Text>("nowTitle").text.Contains("東京湾の夜景"))
            throw new InvalidDataException("改名または並べ替え後の曲名が再生中の曲に一致しません。");
        Choose(1); names.text=""; rename.onClick.Invoke();
        if (string.IsNullOrWhiteSpace(rows[1].text) || rows[1].text=="東京湾の夜景")
            throw new InvalidDataException("手入力の曲名を解除しても自動名へ戻りません。");
        controller.SendCustomEvent("StopPlayback");
        Choose(0); controller.SendCustomEvent("RemoveSelected");
        Choose(0); controller.SendCustomEvent("RemoveSelected");
        controller.SendCustomEvent("ClosePopup");
        Debug.Log("曲名の任意入力・空欄時の代替・選択した曲の改名・再生中表示・並べ替え・自動名への復帰を確認しました。");
        CheckTitlePage();
    }

    /// <summary>
    /// 元ページの正式名・動画IDの照合と、登録済みのURLへの適用を検証します。
    /// 引数はありません。返り値はありません（void）。保存済みの実ページがある場合は同じ表示を撮影します。
    /// </summary>
    static void CheckTitlePage()
    {
        const string code="QoUay_eD0FE";
        const string link="https://www.youtube.com/watch?v="+code+"&list=RD"+code+"&start_radio=1";
        const string path="Library/ToyosuVideoTrial/曲名検査の動画ページ.html";
        var reader=Read<UdonBehaviour>("titleReader");
        var parser=(ToyosuVideoTitles)UdonSharpEditor.UdonSharpEditorUtility.GetProxyBehaviour(reader);
        const string prefix="<html><head><meta property=\"og:url\" content=\"https://www.youtube.com/watch?v="+code+"\">";
        if (parser.Extract(prefix+"<meta property=\"og:title\" content=\"東京湾 &amp; 夜景\"></head></html>",code)!="東京湾 & 夜景")
            throw new InvalidDataException("動画ページから日本語と記号を含むタイトルを読み取れません。");
        if (parser.Extract(prefix.Replace(code,"FTlR26Cf1gE")+"<meta property='og:title' content='別の曲'>",code)!="" ||
            parser.Extract("<title> - YouTube</title>",code)!="" ||
            parser.Extract("<title>Before you continue to YouTube</title>",code)!="" ||
            parser.VideoCode("https://youtube.com.example.org/watch?v="+code)!="")
            throw new InvalidDataException("別の動画や確認画面を曲名として受理しています。");
        string escaped="{\"videoDetails\":{\"videoId\":\""+code+"\",\"title\":\"港の\\\"灯\\\" \\u6e7e\"}}";
        if(parser.Extract(escaped,code)!="港の\"灯\" 湾" || parser.Extract(escaped,"FTlR26Cf1gE")!="")
            throw new InvalidDataException("動画IDの照合またはJSON内の引用符とUnicode文字の復元が異なります。");
        if (!File.Exists(path)) return;
        var official=parser.Extract(File.ReadAllText(path),code);
        if (official!="ACE COMBAT 8: WINGS OF THEVE - Everflow [EXTENDED]")
            throw new InvalidDataException("実動画ページの正式名が異なります。" + official);

        // ----------------------------------------
        var input=Read<VRCUrlInputField>("input");
        Read<InputField>("titleInput").text="豊洲ぐるり公園の夜景";
        input.SetUrl(new VRCUrl(TestUrl+"?試写=1")); controller.SendCustomEvent("AddInput");
        input.SetUrl(new VRCUrl(link)); controller.SendCustomEvent("AddInput");
        input.SetUrl(new VRCUrl(TestUrl)); controller.SendCustomEvent("AddInput");
        controller.SendCustomEvent("TogglePopup"); Choose(1);
        int id=Read<int[]>("entryIds")[1];
        ApplyPageTitle(id,code,official);
        if (Read<Text[]>("popupRows")[1].text!=official || !Read<Text>("selectedText").text.Contains(official))
            throw new InvalidDataException("実際の長いYouTubeリンクのタイトルが一覧と選択欄に反映されません。");
        var name=Read<InputField>("titleInput");
        name.text="湾岸で聴く曲"; controller.SendCustomEvent("RenameSelected");
        if(Read<Text[]>("popupRows")[1].text!=name.text) throw new InvalidDataException("正式名のある曲の任意名が優先されません。");
        name.text=""; controller.SendCustomEvent("RenameSelected");
        if(Read<Text[]>("popupRows")[1].text!=official) throw new InvalidDataException("任意名解除時に正式名へ戻りません。");
        input.SetUrl(new VRCUrl("https://youtu.be/"+code)); controller.SendCustomEvent("AddInput");
        if(Read<Text[]>("popupRows")[3].text!=official) throw new InvalidDataException("同じ動画の新しい登録へ正式名が引き継がれません。");
        Choose(3); controller.SendCustomEvent("RemoveSelected"); Choose(1);
        controller.SetProgramVariable("popupSince",Time.realtimeSinceStartup-1f); controller.RunEvent("_update");
        Canvas.ForceUpdateCanvases();
        ShotPopup(true,"動画タイトルのプレイリスト");
        while(Read<int[]>("entryIds").Length>0) { Choose(0); controller.SendCustomEvent("RemoveSelected"); }
        controller.SendCustomEvent("ClosePopup");
        Debug.Log("長いラジオ付きURLの実ページを解析し、正式名「"+official+"」の表示を確認しました。");
    }

    /// <summary>
    /// 元サイトから得られた曲名を、同期装置の所有者に渡します。
    /// 引数 id（int）は登録番号、code・title（string）は動画IDと取得した曲名です。返り値はありません（void）。
    /// </summary>
    static void ApplyPageTitle(int id,string code,string title)
    {
        const string method=nameof(ToyosuVideoController.AcceptOfficialTitle);
        var parameters=controller.GetNetworkCallingMetadata(method).Parameters;
        controller.RunEventAdvanced<int,string,string>(method,false,false,
            (parameters[0].Name,id),(parameters[1].Name,code),(parameters[2].Name,title));
    }

    /// <summary>
    /// 受信機に実動画の終端を通知します。引数はありません。返り値はvoidです。
    /// </summary>
    static void EndTrack()
    {
        controller.SetProgramVariable("issuedRevision",Read<int>("revision"));
        controller.SetProgramVariable("playingHere",true);
        controller.RunEvent("_onVideoEnd");
    }

    /// <summary>
    /// 個人の曲一覧・シャッフル履歴・リピート・曲別の音声のみ再生を操作して照合します。引数はありません。返り値はvoidです。
    /// </summary>
    static void CheckOptions()
    {
        var input=Read<VRCUrlInputField>("input");
        for (int i=0;i<4;i++) { input.SetUrl(new VRCUrl(TestUrl+"?モード="+i)); controller.SendCustomEvent("AddInput"); }
        var ids=(int[])Read<int[]>("entryIds").Clone();
        Choose(0); controller.SendCustomEvent("PlaySelected"); controller.SendCustomEvent("ToggleShuffle");
        controller.SendCustomEvent("CycleRepeat"); int revision=Read<int>("revision");
        EndTrack();
        if (Read<int>("activeId")!=ids[0] || Read<int>("revision")!=revision+1) throw new InvalidDataException("1曲リピートで同じ曲を再開できません。");
        controller.SendCustomEvent("NextTrack"); int second=Read<int>("activeId");
        if (second==ids[0]) throw new InvalidDataException("手動の次曲が1曲リピートから抜けられません。");
        controller.SendCustomEvent("PreviousTrack");
        if (Read<int>("activeId")!=ids[0]) throw new InvalidDataException("ランダム再生の実履歴を戻れません。");
        controller.SendCustomEvent("NextTrack");
        if (Read<int>("activeId")!=second) throw new InvalidDataException("前の曲へ戻った後の順序が違います。");
        int third=ids.First(id=>id!=ids[0] && id!=second);
        int removed=ids.First(id=>id!=ids[0] && id!=second && id!=third);
        Choose(Array.IndexOf(ids,third)); controller.SendCustomEvent("PlaySelected");
        Choose(Array.IndexOf(ids,removed)); controller.SendCustomEvent("RemoveSelected");
        input.SetUrl(new VRCUrl(TestUrl+"?途中追加")); controller.SendCustomEvent("AddInput");
        int added=Read<int[]>("entryIds").Last();
        Choose(3); controller.SendCustomEvent("MoveEarlier"); controller.SendCustomEvent("CycleRepeat");
        EndTrack();
        if (Read<int>("activeId")!=added || Read<int[]>("played").Distinct().Count()!=4)
            throw new InvalidDataException("編集・手動選曲後のシャッフルで同じ曲が重複しました。");
        EndTrack();
        if (Read<int>("activeId")==added || Read<int[]>("played").Length!=1)
            throw new InvalidDataException("全曲リピートの新しい一巡の先頭が前曲と重複しました。");

        // ----------------------------------------
        var picture=Read<MeshRenderer>("picture"); var speaker=Read<AudioSource>("speaker");
        int active=Read<int>("activeId"); revision=Read<int>("revision"); int transport=Read<int>("transportVersion");
        controller.SendCustomEvent("ToggleBgm");
        if (picture.enabled || speaker.mute) throw new InvalidDataException("BGMの映像と音声を分けられません。");
        Choose(Array.IndexOf(Read<int[]>("entryIds"),active));
        controller.SendCustomEvent("CycleSelectedPicture"); controller.SendCustomEvent("CycleSelectedPicture");
        if (!picture.enabled || speaker.mute || Read<int>("revision")!=revision || Read<int>("transportVersion")!=transport)
            throw new InvalidDataException("曲別表示への復帰が上映や時計を変えました。");
        controller.SendCustomEvent("MoveEarlier");controller.SendCustomEvent("MoveLater");
        int at=Array.IndexOf(Read<int[]>("entryIds"),active);
        if (Read<int[]>("pictureModes")[at]!=2) throw new InvalidDataException("曲順編集で個別の画面指定が他の曲へ移りました。");
        controller.SendCustomEvent("CycleSelectedPicture");
        if (picture.enabled) throw new InvalidDataException("リストのBGM設定へ戻れません。");
        controller.SendCustomEvent("ToggleBgm"); controller.SendCustomEvent("ToggleShuffle");
        Choose(Read<int[]>("entryIds").Length-1);controller.SendCustomEvent("PlaySelected");EndTrack();
        if (Read<int>("activeId")!=Read<int[]>("entryIds")[0]) throw new InvalidDataException("全曲リピートで先頭に戻りません。");
        controller.SendCustomEvent("CycleRepeat");
        Choose(Read<int[]>("entryIds").Length-1);controller.SendCustomEvent("PlaySelected");EndTrack();
        if (Read<int>("activeId")!=0) throw new InvalidDataException("通常順の最終曲で停止しません。");
        while(Read<int[]>("entryIds").Length>0) { Choose(0); controller.SendCustomEvent("RemoveSelected"); }

        // ----------------------------------------
        controller.SendCustomEvent("ClosePopup");
        for(int i=0;i<64;i++)
        {
            input.SetUrl(new VRCUrl(TestUrl+"?試写="+(i+1).ToString("00")));
            controller.SendCustomEvent("AddInput");
        }
        controller.SendCustomEvent("TogglePopup"); Choose(2);
        controller.SetProgramVariable("popupSince",Time.realtimeSinceStartup-1f); controller.RunEvent("_update");
        var scroll=Read<ScrollRect>("popupScroll");
        if (!Read<GameObject>("popupRoot").activeSelf || Mathf.Abs(scroll.content.rect.height-64*56)>.1f ||
            Read<Text>("pageText").text!="64 曲" || !Read<Button[]>("popupButtons")[63].gameObject.activeSelf)
            throw new InvalidDataException("64件のスクロール一覧の高さ・行数が違います。");
        Canvas.ForceUpdateCanvases();scroll.Rebuild(CanvasUpdate.PostLayout);
        if (scroll.verticalNormalizedPosition<.98f || !InViewport(scroll,Read<Text[]>("popupRows")[0]))
            throw new InvalidDataException("新しい一覧の先頭が入力面に出ていません。");
        ToyosuPlaylistPointerTrial.Verify(controller);
        ShotPopup(false); scroll.verticalNormalizedPosition=0; Choose(63); Canvas.ForceUpdateCanvases();scroll.Rebuild(CanvasUpdate.PostLayout);
        if (!InViewport(scroll,Read<Text[]>("popupRows")[63]) || scroll.verticalScrollbar.value>.02f)
            throw new InvalidDataException("スクロールバーと末尾の行の位置が違います。");
        ShotPopup(true);
        if (Read<int>("selectedId")!=Read<int[]>("entryIds")[63]) throw new InvalidDataException("末尾の曲を選べません。");
        controller.SetProgramVariable("localRoom",1);controller.SendCustomEvent("RefreshGate");
        if (Read<GameObject>("popupRoot").activeSelf || Read<Text>("popupToggleText").text!="リストを開く")
            throw new InvalidDataException("他の設備に移るときに一覧が閉じません。");
        controller.SetProgramVariable("localRoom",0);controller.SendCustomEvent("RefreshGate");
        controller.SendCustomEvent("TogglePopup");
        if (scroll.verticalNormalizedPosition>.02f) throw new InvalidDataException("本人が閉じて開いた一覧の末尾位置が違います。実際 "+scroll.verticalNormalizedPosition+" 保存値 "+Read<float>("savedScroll")+" 内容上端 "+scroll.content.anchoredPosition.y+" 高さ "+scroll.content.rect.height);
        while(Read<int[]>("entryIds").Length>0) { Choose(0); controller.SendCustomEvent("RemoveSelected"); }
        controller.SendCustomEvent("ClosePopup");
        Debug.Log("64曲の個人一覧、曲別・リストBGM、1曲・全曲リピート、編集と手動選曲をまたぐシャッフル一巡、実履歴の前後、別室移動による閉鎖を確認しました。");
    }

    /// <summary>
    /// 行中央が一覧のマスク内に入っているか調べます。引数 scroll（ScrollRect）は一覧、row（Text）は行です。返り値（bool）は画面内なら真です。
    /// </summary>
    static bool InViewport(ScrollRect scroll,Text row)
    {
        var position=row.rectTransform.TransformPoint(row.rectTransform.rect.center);
        return scroll.viewport.rect.Contains(scroll.viewport.InverseTransformPoint(position));
    }

    /// <summary>
    /// 個人の曲一覧を操作盤と一緒に撮影します。引数 scrolled（bool）は正面撮影、filename（string）は任意の保存名です。返り値はvoidです。
    /// </summary>
    static void ShotPopup(bool scrolled,string filename=null)
    {
        var popup=Read<GameObject>("popupRoot").transform; var anchor=Read<Text>("pageText").GetComponentInParent<Canvas>().transform;
        var center=scrolled ? popup.position : Vector3.Lerp(anchor.position,popup.position,.53f);
        var gaze=scrolled ? popup.forward : anchor.forward;
        var eye=center-gaze*(scrolled ? 2.2f : 3.65f);
        if(!scrolled) { eye-=anchor.right*.82f; eye.y=anchor.position.y+1.00f; }
        var cam=new GameObject("浮遊リストの検証カメラ").AddComponent<Camera>();
        var target=new RenderTexture(1600,900,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var image=new Texture2D(1600,900,TextureFormat.RGB24,false);var previous=RenderTexture.active;
        try
        {
            cam.transform.SetPositionAndRotation(eye,Quaternion.LookRotation(center-eye,Vector3.up));
            cam.clearFlags=CameraClearFlags.Skybox;cam.fieldOfView=scrolled ? 50f : 56f;cam.nearClipPlane=.05f;cam.farClipPlane=14000;
            target.Create();cam.targetTexture=target;ToyosuPlaylistPointerTrial.IsolateSimulatorMenu(cam,scrolled);cam.Render();RenderTexture.active=target;
            image.ReadPixels(new Rect(0,0,1600,900),0,0); image.Apply();
            File.WriteAllBytes("Build/"+(filename ?? (scrolled ? "スクロール後の個人用プレイリスト" : "自分にだけ開くプレイリスト"))+".png",image.EncodeToPNG());
        }
        finally { cam.targetTexture=null; RenderTexture.active=previous; Object.DestroyImmediate(cam.gameObject);target.Release();Object.DestroyImmediate(target);Object.DestroyImmediate(image); }
    }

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

using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>二台の本物のデコーダーと上映盤で再生、停止時シーク、再開、個別音量を測ります。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuPairVideoWitness : UdonSharpBehaviour
{
    public ToyosuVideoController control;
    public VRCUrl address, secondAddress;
    public VRCUrl[] capacityUrls;
    [UdonSynced] private int stage;
    [UdonSynced] private float expected;
    private int localStage=-1, firstId=-1;
    private float nextSample, phaseAt, nextAck, firstStilled=-1, lastPosition, initialVolume;
    private bool reported, changedVolume, guestSought, guestAdded, guestOwns, initialSizeSet, guestReturned;
    private float beforeSizeSeconds, beforeBgmSeconds;
    private bool guestMusic, guestOverride, guestClosed, firstEndSought, secondEndSought;
    private int firstRegistration, secondRegistration, secondRevision;
    private float[] audioSamples=new float[512];
    private float peakDuringBgm;
    private bool filled, raced, acceptedFinal;
    private const string FirstTitle="豊洲の夜景・第一部";
    private const string SecondTitle="湾岸の灯り・第二部";
    private const string RevisedTitle="湾岸の灯り・アンコール";
    private bool visitedList, renamed, reordered;

    /// <summary>
    /// 参加時の音量を保存して、以降の個別音量を比較します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Start()
    {
        initialVolume=control.speaker.volume;
        Debug.LogError("[豊洲動画二人] 入場");
    }

    // ----------------------------------------

    /// <summary>
    /// 各端末の実際のフレーム、再生時計、停止の継続、音量を調べ、所有者へ結果を送ります。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (reported || !Utilities.IsValid(Networking.LocalPlayer)) return;
        float now=Time.realtimeSinceStartup;
        if (now<nextSample) return;
        nextSample=now+.25f;
        if (localStage!=stage)
        {
            localStage=stage; phaseAt=now; firstStilled=-1; nextAck=0;
            Debug.LogError("[豊洲動画二人] 段階 "+stage+" 目標秒 "+expected);
        }
        if (stage==6) { reported=true; Debug.LogError("[豊洲動画二人] 合格"); return; }
        if (stage==7 || now-phaseAt>150)
        {
            reported=true;
            Debug.LogError("[豊洲動画二人] 未完了 段階 "+stage+" 再生秒 "+control.decoder.GetTime()+" 状態 "+control.status.text);
            if (Networking.IsOwner(gameObject)) Advance(7);
            return;
        }
        bool owner=Networking.IsOwner(gameObject);
        if (stage==0)
        {
            if (owner && !initialSizeSet)
            {
                initialSizeSet=true; control.ToggleScreenSize();
                control.CycleRepeat();control.CycleRepeat();control.ToggleShuffle();
                Debug.LogError("[豊洲動画二人] 遠方大画面と全曲リピート・シャッフルを先に設定　実参加者数 "+VRCPlayerApi.GetPlayerCount());
            }
            if (owner && VRCPlayerApi.GetPlayerCount()>=2 && now-phaseAt>3)
            {
                control.input.SetUrl(address);
                control.titleInput.text=FirstTitle;
                control.PlayInput();
                Advance(1);
            }
            return;
        }
        if (now<nextAck) return;
        float seconds=control.decoder.GetTime();
        bool playing=control.decoder.IsPlaying;
        var material=control.picture.sharedMaterial;
        var image=material.GetTexture("_MainTex");
        bool shown=material.GetFloat("_Mode")>.5f && Utilities.IsValid(image) && image.width>32 && image.height>18;
        bool far=control.LargeScreen && Vector3.Distance(control.picture.transform.localPosition,control.distantPosition)<.1f;
        bool near=!control.LargeScreen && Vector3.Distance(control.picture.transform.localPosition,control.standardPosition)<.1f;
        bool passed=false;
        if (stage==1)
        {
            if (!owner && !guestAdded && shown)
            {
                guestAdded=true; control.input.SetUrl(secondAddress); control.titleInput.text=SecondTitle; control.AddInput();
                control.input.SetUrl(secondAddress); control.AddInput();
            }
            passed=far && shown && control.picture.enabled && control.repeatMode==2 && control.shuffle && playing && seconds>1 &&
                control.seek.interactable && control.pageText.text=="2 曲" && control.nowTitle.text.Contains(FirstTitle);
            if(passed) { beforeSizeSeconds=seconds; firstRegistration=(int)control.GetProgramVariable("activeId"); }
        }
        if(stage==8)
        {
            if(!owner && !guestReturned && far) { guestReturned=true; control.ToggleScreenSize(); }
            passed=near && shown && playing && seconds>=beforeSizeSeconds-.1f && seconds<beforeSizeSeconds+20 &&
                control.pageText.text=="2 曲";
        }
        if (stage==2 || stage==3)
        {
            if (stage==3 && !owner && !guestOwns)
            {
                guestOwns=true; Networking.SetOwner(Networking.LocalPlayer,control.gameObject);
            }
            if (stage==3 && !owner && !guestSought && control.seek.interactable && control.decoder.GetDuration()>0)
            {
                guestSought=true;
                control.seek.value=expected/control.decoder.GetDuration();
            }
            bool atGoal=shown && !playing && Mathf.Abs(seconds-expected)<1.3f;
            if (!atGoal || Mathf.Abs(seconds-lastPosition)>.11f) firstStilled=-1;
            if (atGoal && firstStilled<0) firstStilled=now;
            passed=atGoal && now-firstStilled>.72f && control.pageText.text=="2 曲";
            lastPosition=seconds;
        }
        if (stage==4)
        {
            if (!owner && !changedVolume) { changedVolume=true; control.volume.value=.31f; control.ToggleScreenSize(); }
            float targetVolume=owner ? initialVolume : .31f;
            passed=far && shown && playing && seconds>expected+.75f && Mathf.Abs(control.speaker.volume-targetVolume)<.01f;
            if(passed) beforeBgmSeconds=seconds;
        }
        if (stage==9)
        {
            if (!owner && !guestMusic)
            {
                guestMusic=true;
                var fixedPanel=control.input.transform;
                var foot=fixedPanel.position-fixedPanel.forward*.75f; foot.y-=.48f;
                Networking.LocalPlayer.TeleportTo(foot,Quaternion.LookRotation(fixedPanel.forward));
                control.TogglePopup(); control.SelectAbsolute(1);
                control.ToggleBgm();
            }
            if(control.bgm && !control.picture.enabled)
            {
                control.speaker.GetOutputData(audioSamples,0);
                for(int i=0;i<audioSamples.Length;i++) peakDuringBgm=Mathf.Max(peakDuringBgm,Mathf.Abs(audioSamples[i]));
            }
            passed=control.bgm && !control.picture.enabled && !control.speaker.mute && playing &&
                seconds>beforeBgmSeconds+.8f && control.popupRoot.activeSelf!=owner && control.shuffle && control.repeatMode==2 &&
                control.pageText.text=="2 曲" && (peakDuringBgm>.00001f || now-phaseAt>4f);
        }
        if (stage==10)
        {
            if (!owner && !guestOverride)
            {
                guestOverride=true; control.SelectAbsolute(0); control.CycleSelectedPicture();control.CycleSelectedPicture();
            }
            passed=control.bgm && control.picture.enabled && shown && playing && !control.speaker.mute &&
                control.popupRoot.activeSelf!=owner && seconds>beforeBgmSeconds+1f;
        }
        if (stage==11)
        {
            if (!owner && !guestClosed)
            {
                guestClosed=true; control.ClosePopup(); control.CycleSelectedPicture();control.ToggleBgm();
            }
            passed=!control.bgm && shown && playing && control.picture.enabled && !control.popupRoot.activeSelf;
        }
        if (stage==12)
        {
            if (!owner && !firstEndSought && control.seek.interactable && control.decoder.GetDuration()>4)
            {
                firstEndSought=true; control.seek.value=1f-1.4f/control.decoder.GetDuration();
            }
            int active=(int)control.GetProgramVariable("activeId");
            passed=active>0 && active!=firstRegistration && shown && playing && seconds>.3f && seconds<12f &&
                ((int[])control.GetProgramVariable("played")).Length==2 && control.nowTitle.text.Contains(SecondTitle);
            if (passed) { secondRegistration=active; secondRevision=(int)control.GetProgramVariable("revision"); }
        }
        if (stage==13)
        {
            if (!owner && !secondEndSought && control.seek.interactable && control.decoder.GetDuration()>4)
            {
                secondEndSought=true; control.CycleRepeat();control.CycleRepeat();
                control.seek.value=1f-1.4f/control.decoder.GetDuration();
            }
            passed=control.repeatMode==1 && (int)control.GetProgramVariable("activeId")==secondRegistration &&
                (int)control.GetProgramVariable("revision")>secondRevision && shown && playing && seconds>.3f && seconds<12f;
        }
        if (stage==5) passed=far && !playing && material.GetFloat("_Mode")<.5f && control.pageText.text=="2 曲" &&
            Networking.IsOwner(control.gameObject)!=owner;
        // ----------------------------------------
        if (stage==16 || stage==17 || stage==18)
        {
            if (!visitedList)
            {
                visitedList=true;
                var board=control.input.transform;
                var feet=board.position-board.forward*1.8f+board.right*(owner ? .26f : -.26f); feet.y-=.48f;
                Networking.LocalPlayer.TeleportTo(feet,Quaternion.LookRotation(board.forward));
            }
            if (!control.popupRoot.activeSelf) control.TogglePopup();
            if (stage==17 && owner && !renamed)
            {
                renamed=true; control.SelectAbsolute(1);
                control.titleInput.text=RevisedTitle;
                control.RenameSelected();
            }
            if (stage==18 && !owner && !reordered)
            {
                reordered=true; control.SelectAbsolute(1); control.MoveEarlier();
            }
            string first=stage==18 ? RevisedTitle : FirstTitle;
            string second=stage==16 ? SecondTitle : (stage==17 ? RevisedTitle : FirstTitle);
            var links=(VRCUrl[])control.GetProgramVariable("entries");
            passed=control.popupRoot.activeSelf && links.Length==2 &&
                links[0].Get()==(stage==18 ? secondAddress.Get() : address.Get()) &&
                links[1].Get()==(stage==18 ? address.Get() : secondAddress.Get()) &&
                control.popupRows[0].isActiveAndEnabled && control.popupRows[0].text==first &&
                control.popupRows[1].isActiveAndEnabled && control.popupRows[1].text==second;
            if(passed) Debug.LogError("[豊洲動画二人] 曲名表示　端末 "+Networking.LocalPlayer.playerId+"　段階 "+stage+
                "　１曲目「"+control.popupRows[0].text+"」　２曲目「"+control.popupRows[1].text+"」");
        }
        if (stage==14)
        {
            if(control.popupRoot.activeSelf) control.ClosePopup();
            if(!owner && !filled)
            {
                filled=true;
                for(int i=0;i<61;i++) control.AdmitUrl(capacityUrls[i],false,0,0);
            }
            passed=control.pageText.text=="63 曲";
        }
        if (stage==15)
        {
            var requested=capacityUrls[owner ? 61 : 62];
            if(!raced) { raced=true; control.input.SetUrl(requested); control.AddInput(); }
            var songs=(VRCUrl[])control.GetProgramVariable("entries");
            if(songs.Length==64)
            {
                acceptedFinal=songs[63].Get()==requested.Get(); var current=control.input.GetUrl();
                passed=acceptedFinal ? VRCUrl.IsNullOrEmpty(current) : (!VRCUrl.IsNullOrEmpty(current) &&
                    current.Get()==requested.Get() && control.entryStatus.text.Contains("64"));
            }
        }
        if (!passed) return;
        nextAck=now+2;
        int id=Networking.LocalPlayer.playerId;
        Debug.LogError("[豊洲動画二人] 端末 "+id+" 段階 "+stage+" 実秒 "+seconds+" 実音量 "+control.speaker.volume+" 遠方大画面 "+far+
            " リピート "+control.repeatMode+" シャッフル "+control.shuffle+" BGM "+control.bgm+" 描画 "+control.picture.enabled+
            " 個人一覧 "+control.popupRoot.activeSelf+" 消音 "+control.speaker.mute+
            " 曲番号 "+(int)control.GetProgramVariable("activeId")+" 上映番号 "+(int)control.GetProgramVariable("revision")+
            " BGMの実音声ピーク "+peakDuringBgm+" 最終枠の受理 "+acceptedFinal);
        if (owner) Confirm(stage,id,seconds,control.speaker.volume);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Confirm),stage,id,seconds,control.speaker.volume);
    }

    // ----------------------------------------

    /// <summary>
    /// 異なる二人の実測結果がそろったときにだけ次の操作を、実際の操作盤に指示します。
    /// 引数 observed（int）は段階、id（int）は参加者、seconds（float）は実秒数、gain（float）は実音量。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 4)]
    public void Confirm(int observed,int id,float seconds,float gain)
    {
        if (!Networking.IsOwner(gameObject) || observed!=stage || firstId==id) return;
        Debug.LogError("[豊洲動画二人] 受信 "+id+" 段階 "+observed+" 実秒 "+seconds+" 実音量 "+gain);
        if (firstId<0) { firstId=id; return; }
        if (stage==1) { Advance(8); return; }
        if (stage==8)
        {
            control.TogglePlayback();
            expected=control.decoder.GetTime(); Advance(2); return;
        }
        else if (stage==2)
        {
            float duration=control.decoder.GetDuration();
            expected=Mathf.Min(duration*.45f,34);
        }
        else if (stage==3) control.TogglePlayback();
        else if (stage==4) { Advance(9); return; }
        else if (stage==13) { control.StopPlayback(); Advance(5); return; }
        else if (stage==5) { Advance(16); return; }
        else if (stage==18) { Advance(14); return; }
        else if (stage==15) { Advance(6); return; }
        Advance(stage+1);
    }

    /// <summary>
    /// 次の段階を二台に配信し、参加者を数え直します。引数 next（int）は段階番号。返り値はvoidです。
    /// </summary>
    private void Advance(int next)
    {
        firstId=-1; stage=next;
        RequestSerialization();
    }
}

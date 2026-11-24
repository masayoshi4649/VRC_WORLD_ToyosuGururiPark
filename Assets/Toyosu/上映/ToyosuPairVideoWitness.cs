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
    public VRCUrl address;
    [UdonSynced] private int stage;
    [UdonSynced] private float expected;
    private int localStage=-1, firstId=-1;
    private float nextSample, phaseAt, nextAck, firstStilled=-1, lastPosition, initialVolume;
    private bool reported, changedVolume, guestSought;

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
            if (owner && VRCPlayerApi.GetPlayerCount()>=2 && now-phaseAt>3)
            {
                control.input.SetUrl(address);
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
        bool passed=false;
        if (stage==1) passed=shown && playing && seconds>1 && control.seek.interactable;
        if (stage==2 || stage==3)
        {
            if (stage==3 && !owner && !guestSought && control.seek.interactable && control.decoder.GetDuration()>0)
            {
                guestSought=true;
                control.seek.value=expected/control.decoder.GetDuration();
            }
            bool atGoal=shown && !playing && Mathf.Abs(seconds-expected)<1.3f;
            if (!atGoal || Mathf.Abs(seconds-lastPosition)>.11f) firstStilled=-1;
            if (atGoal && firstStilled<0) firstStilled=now;
            passed=atGoal && now-firstStilled>.72f;
            lastPosition=seconds;
        }
        if (stage==4)
        {
            if (!owner && !changedVolume) { changedVolume=true; control.volume.value=.31f; }
            float targetVolume=owner ? initialVolume : .31f;
            passed=shown && playing && seconds>expected+.75f && Mathf.Abs(control.speaker.volume-targetVolume)<.01f;
        }
        if (stage==5) passed=!playing && material.GetFloat("_Mode")<.5f;
        if (!passed) return;
        nextAck=now+2;
        int id=Networking.LocalPlayer.playerId;
        Debug.LogError("[豊洲動画二人] 端末 "+id+" 段階 "+stage+" 実秒 "+seconds+" 実音量 "+control.speaker.volume);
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
        if (stage==1)
        {
            control.TogglePlayback();
            expected=control.decoder.GetTime();
        }
        else if (stage==2)
        {
            float duration=control.decoder.GetDuration();
            expected=Mathf.Min(duration*.45f,34);
        }
        else if (stage==3) control.TogglePlayback();
        else if (stage==4) control.StopPlayback();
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

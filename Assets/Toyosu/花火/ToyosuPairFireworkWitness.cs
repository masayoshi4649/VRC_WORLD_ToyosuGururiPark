using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

/// <summary>ローカル専用の二つの実クライアントが、互いに操作した花火と同じ開始時刻を照合します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuPairFireworkWitness : UdonSharpBehaviour
{
    public ToyosuFireworkShow show;
    public UdonBehaviour state;
    [UdonSynced] private int stage;
    [UdonSynced] private int firstAnchor;
    [UdonSynced] private int stageTime;
    private int sent, action, one = -1, two = -1;
    private float deadline;
    private bool completed;

    /// <summary>
    /// 実クライアントの試験制限時間を記録します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Start() { deadline=Time.realtimeSinceStartup+210f; }

    /// <summary>
    /// 先発クライアントが倒したスイッチを別クライアントへ引き継ぎ、再操作を双方で観測します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (completed || !Utilities.IsValid(Networking.LocalPlayer) || !Networking.IsNetworkSettled) return;
        if (Time.realtimeSinceStartup > deadline)
        {
            completed=true;
            Debug.LogError("[豊洲花火二人] 時間切れ 段階 "+stage+" 人数 "+VRCPlayerApi.GetPlayerCount());
            return;
        }
        bool lead=Networking.IsOwner(gameObject);
        if (stage==0)
        {
            if (!lead || !Networking.IsOwner(show.gameObject)) return;
            show.ToggleFromPanel();
            firstAnchor=(int)state.GetProgramVariable("startMillis");
            Advance(1);
            return;
        }
        if (stage==5)
        {
            completed=true;
            Debug.LogError("[豊洲花火二人] 合格 番号 "+Networking.LocalPlayer.playerId);
            return;
        }
        if (VRCPlayerApi.GetPlayerCount()<2 || sent==stage) return;
        int now=Networking.GetServerTimeInMilliseconds();
        if (now-stageTime<450) return;
        if (stage==2 && !lead && action!=stage)
        {
            if (!Networking.IsOwner(show.gameObject))
            {
                Networking.SetOwner(Networking.LocalPlayer,show.gameObject);
                return;
            }
            if ((int)state.GetProgramVariable("startMillis")!=firstAnchor) return;
            action=stage;
            show.ToggleFromPanel();
        }
        if (stage==3 && lead && action!=stage)
        {
            if (Networking.IsOwner(show.gameObject)) return;
            action=stage;
            show.ToggleFromPanel();
        }
        if (stage==4 && lead && action!=stage)
        {
            if (Networking.IsOwner(show.gameObject)) return;
            action=stage;
            show.ToggleFromPanel(); show.ToggleFromPanel(); show.ToggleFromPanel();
        }

        // ----------------------------------------
        int version=(int)state.GetProgramVariable("stateVersion");
        int anchor=(int)state.GetProgramVariable("startMillis");
        bool lit=(bool)state.GetProgramVariable("playing");
        bool expected=stage==1 || stage==3;
        if (version!=(stage==4?6:stage) || lit!=expected || !show.switchLabel ||
            show.switchLabel.text!=(expected?"ON":"OFF") || show.switchOn.activeSelf!=expected || show.switchOff.activeSelf==expected) return;
        if (expected)
        {
            if (stage==1 && anchor!=firstAnchor || stage==3 && anchor==firstAnchor) return;
            var shell=show.shells[0];
            float age=(now-anchor)*.001f-show.burstTimes[0];
            // 初発の表示を見逃して参加したときは、現在開いているどの玉でも共有時計との一致を調べます。
            bool matched=false;
            for(int cue=0;cue<show.burstTimes.Length;cue++)
            {
                age=(now-anchor)*.001f-show.burstTimes[cue];
                if(age<.10f || age>2.6f) continue;
                shell=show.shells[cue%show.shells.Length];
                if(shell.enabled && (shell.transform.position-show.centers[cue]).sqrMagnitude<.01f &&
                    Mathf.Abs(shell.material.GetFloat("_Age")-age)<.28f) { matched=true; break; }
            }
            if(!matched) return;
        }
        else
        {
            if (show.reportSource.isPlaying || show.water.GetVector("_FireworkLight")!=Vector4.zero ||
                show.water.GetVector("_FireworkOrigin")!=Vector4.zero) return;
            foreach(var r in show.shells) if(r.enabled) return;
        }
        sent=stage;
        int id=Networking.LocalPlayer.playerId;
        Debug.LogError("[豊洲花火二人] 番号 "+id+" 段階 "+stage+" 版 "+version+" 開演時計 "+anchor+" 表示 "+show.switchLabel.text);
        if(lead) Report(stage,id,anchor);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Report),stage,id,anchor);
    }

    // ----------------------------------------

    /// <summary>
    /// 別々のクライアントの確認を集め、時計と状態が一致すると次の操作へ進みます。
    /// 引数は確認段階、ルーム内番号、観測した開始時計（各int）です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 12)]
    public void Report(int phase,int id,int clock)
    {
        if(!Networking.IsOwner(gameObject) || stage!=phase || id==one || id==two) return;
        if (one<0) { one=id; observedClock=clock; return; }
        if (clock!=observedClock) { Debug.LogError("[豊洲花火二人] 二端末の開演時計が不一致"); return; }
        two=id;
        Advance(stage+1);
    }
    private int observedClock;

    /// <summary>
    /// 試験シーンの計測段階を二端末に共有します。引数は次の段階（int）です。返り値はvoidです。
    /// </summary>
    private void Advance(int next)
    {
        one=-1; two=-1; stage=next; stageTime=Networking.GetServerTimeInMilliseconds(); RequestSerialization();
    }
}

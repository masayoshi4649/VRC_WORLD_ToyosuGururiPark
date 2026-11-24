using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>一時ワールドで二人が同じ筒を持ち替え、途中参加時の消灯と両端末の実粒子を照合します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuPairSparklerWitness : UdonSharpBehaviour
{
    public ToyosuHandSparkler torch,untouched;
    [UdonSynced] private int stage;
    private int previous=-1,first=-1;
    private float entered,next,steady;
    private bool acted,finished;

    /// <summary>
    /// 先発が点火して消し、後発が持ち替えて再点火し、最後に先発へ筒を返します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        if(finished || !Utilities.IsValid(Networking.LocalPlayer) || (stage!=0 && !Networking.IsNetworkSettled) || Time.realtimeSinceStartup<next)return;
        float now=Time.realtimeSinceStartup;next=now+.14f;
        if(previous!=stage){previous=stage;entered=now;steady=now;acted=false;}
        int id=Networking.LocalPlayer.playerId;
        bool lead=Networking.IsOwner(gameObject);
        if(stage==7 || now-entered>100f)
        {
            finished=true;
            Debug.LogError("[豊洲ススキ二人] "+(stage==7?"合格":"時間切れ")+" 端末 "+id+" 段階 "+stage+" 版 "+torch.state.Generation()+" 主粒子 "+torch.sparks.particleCount+" 火の粉 "+torch.cinders.particleCount);
            return;
        }
        if(stage==0)
        {
            if(!lead || !Networking.IsOwner(torch.gameObject))return;
            if(!acted){acted=true;torch.OnPickupUseDown();return;}
            if(now-entered<.18f || !torch.ember.gameObject.activeSelf || torch.sparks.particleCount<2)return;
            torch.OnPickupUseDown();
            Debug.LogError("[豊洲ススキ二人] 先発が途中消火 実参加人数 "+VRCPlayerApi.GetPlayerCount());
            if(VRCPlayerApi.GetPlayerCount()!=1){finished=true;Debug.LogError("[豊洲ススキ二人] 後発の入室前に消火する条件を満たしていません。");return;}
            Advance(1);return;
        }
        if(VRCPlayerApi.GetPlayerCount()<2)return;

        // ----------------------------------------
        if((stage==2 && !lead || stage==5 && lead) && !Networking.IsOwner(torch.gameObject))
        {
            Networking.SetOwner(Networking.LocalPlayer,torch.gameObject);
            return;
        }
        if((stage==3 && !lead || stage==4 && !lead || stage==5 && lead || stage==6 && lead) && !acted)
        {
            if(!Networking.IsOwner(torch.gameObject))return;
            acted=true;torch.OnPickupUseDown();
        }
        int version=stage==1?2:stage;
        bool expected=stage==3 || stage==5;
        bool correct=torch.state.Generation()==version && torch.state.IsBurning()==expected &&
            torch.ember.gameObject.activeSelf==expected && untouched.state.Generation()==0 && !untouched.ember.gameObject.activeSelf;
        if(stage>=2)
            correct=correct && Networking.IsOwner(torch.gameObject)==(stage>=5?lead:!lead);
        if(expected)correct=correct && torch.sparks.particleCount>=2 && torch.cinders.particleCount>=1 && torch.core.particleCount>=1;
        else correct=correct && torch.sparks.particleCount==0 && torch.cinders.particleCount==0 && torch.core.particleCount==0;
        if(!correct){steady=now;return;}
        if(now-steady<.75f)return;
        Debug.LogError("[豊洲ススキ二人] 端末 "+id+" 段階 "+stage+" 版 "+version+" 点火 "+expected+
            " 実粒子 "+torch.sparks.particleCount+" 火の粉 "+torch.cinders.particleCount+" 持ち主 "+Networking.IsOwner(torch.gameObject));
        next=now+1.0f;
        if(lead)Report(stage,id);else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Report),stage,id);
    }

    /// <summary>
    /// 異なる二端末の確認を受けて次の操作に進みます。
    /// 引数は段階・端末の参加番号（int）。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 10)]
    public void Report(int observed,int id)
    {
        if(!Networking.IsOwner(gameObject) || observed!=stage || first==id)return;
        if(first<0)first=id;else Advance(stage+1);
    }

    /// <summary>
    /// 次の試験段階を通知します。引数は新しい段階（int）。返り値はありません（void）。
    /// </summary>
    private void Advance(int value){first=-1;stage=value;RequestSerialization();}
}

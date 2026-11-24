using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

/// <summary>掛け板に固定した制御器が一本のススキ花火の点火と消火を記録します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuSparklerState : UdonSharpBehaviour
{
    [UdonSynced] private int version, changedAt, writer, sequence;
    [UdonSynced] private bool burning;
    private int accepted, clock, lastWriter, lastSequence;
    private bool enabledFire, retry;
    private float retryAt;
    private int localSequence;

    /// <summary>
    /// 一本の持ち手から使用一回分を確定役へ送ります。引数はありません。返り値はありません（void）。
    /// </summary>
    public void Toggle()
    {
        if(!Utilities.IsValid(Networking.LocalPlayer))return;
        localSequence++;
        int stamp=Networking.GetServerTimeInMilliseconds();int player=Networking.LocalPlayer.playerId;
        if(Networking.IsOwner(gameObject))ApplyToggle(stamp,player,localSequence);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(ApplyToggle),stamp,player,localSequence);
    }

    /// <summary>
    /// 確定役が古い操作や再送を除き、サーバー時計で点火・消火を記録します。
    /// 引数は操作時刻、参加番号、操作番号（int）。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 24)]
    public void ApplyToggle(int stamp,int player,int inputSequence)
    {
        if(!Networking.IsOwner(gameObject))
        {
            SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(ApplyToggle),stamp,player,inputSequence);
            return;
        }
        int elapsed=stamp-clock;
        if(accepted>0 && (elapsed<0 || (elapsed==0 && player==lastWriter && inputSequence<=lastSequence)))return;
        bool wasBurning=enabledFire && elapsed<18000;
        version=accepted+1;changedAt=stamp;writer=player;sequence=inputSequence;burning=!wasBurning;
        OnDeserialization();RequestSerialization();
    }

    /// <summary>
    /// 古い配信に巻き戻さず、途中参加時にも最後の消火を復元します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public override void OnDeserialization()
    {
        if(version<=accepted)return;
        accepted=version;clock=changedAt;enabledFire=burning;lastWriter=writer;lastSequence=sequence;
    }

    /// <summary>
    /// 最後の切替からの経過時間を求めます。引数はありません。返り値は秒（float）です。
    /// </summary>
    public float Age()
    {
        int elapsed=Networking.GetServerTimeInMilliseconds()-clock;
        return elapsed < -1500 ? 18f : Mathf.Max(0,elapsed)*.001f;
    }

    /// <summary>
    /// 明示的な消火と18秒の自然な燃え切りを反映します。引数はありません。返り値は発光中ならtrue（bool）です。
    /// </summary>
    public bool IsBurning()=>enabledFire && Age()<18f;

    /// <summary>
    /// 描画側が再点火を区別する番号を取得します。引数はありません。返り値は操作の通し番号（int）です。
    /// </summary>
    public int Generation()=>accepted;

    // ----------------------------------------

    /// <summary>
    /// 確定役が退出した場合は、引き継いだ記録を新しい所有者から再配信します。
    /// 引数は新所有者（VRCPlayerApi）。返り値はありません（void）。
    /// </summary>
    public override void OnOwnershipTransferred(VRCPlayerApi owner)
    {
        if(!Utilities.IsValid(owner) || !owner.isLocal || accepted==0)return;
        version=accepted;changedAt=clock;burning=enabledFire;writer=lastWriter;sequence=lastSequence;
        RequestSerialization();
    }

    /// <summary>
    /// 一時的な送信失敗後に再送を予約します。引数は送信結果（SerializationResult）。返り値はありません（void）。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        retry=!result.success;retryAt=Time.time+1f;
    }

    /// <summary>
    /// 燃え切った筒の消火を確定し、通信が再開したら最新の一組を再送します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        if(!Networking.IsOwner(gameObject))return;
        if(enabledFire && Age()>=18f)
        {
            version=accepted+1;changedAt=Networking.GetServerTimeInMilliseconds();writer=lastWriter;sequence=lastSequence;burning=false;
            OnDeserialization();RequestSerialization();
        }
        if(retry && Time.time>=retryAt){retry=false;RequestSerialization();}
    }
}

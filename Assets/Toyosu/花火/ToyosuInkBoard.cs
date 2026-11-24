using UdonSharp;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

/// <summary>掛け板一枚の三色の消去番号を管理し、各筆跡と遅れて入った参加者へ伝えます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuInkBoard : UdonSharpBehaviour
{
    public ToyosuDrawingPen[] pens;
    public int area;
    [UdonSynced] private int[] generations=new int[3];
    [UdonSynced] private int[] reserved=new int[3], lastWriter=new int[3];
    [UdonSynced] private double[] lastTicket=new double[3];
    private int[] known=new int[3];
    private int[] knownCount=new int[3];
    private bool initialized;

    /// <summary>
    /// 最初の所有者から三色の初期状態を共有します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Start()
    {
        if (Networking.IsOwner(gameObject)) { ApplyHeader(); RequestSerialization(); }
    }

    /// <summary>
    /// 保存済みの消去番号を受信します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnDeserialization() { ApplyHeader(); }

    /// <summary>
    /// 所有者の退出時も最新の番号を引き継ぎます。引数 owner（VRCPlayerApi）は新所有者です。返り値はvoidです。
    /// </summary>
    public override void OnOwnershipTransferred(VRCPlayerApi owner)
    {
        if (!owner.isLocal) return;
        ApplyHeader();
        for (int i=0;i<3;i++) { generations[i]=known[i]; reserved[i]=knownCount[i]; }
        RequestSerialization();
    }

    /// <summary>
    /// 途中参加者へ板の状態を再送します。引数 player（VRCPlayerApi）は入場者です。返り値はvoidです。
    /// </summary>
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        if (Networking.IsOwner(gameObject)) RequestSerialization();
    }

    /// <summary>
    /// 板の送信失敗を回復します。引数 result（SerializationResult）は送信結果です。返り値はvoidです。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        if (!result.success && Networking.IsOwner(gameObject)) SendCustomEventDelayedSeconds(nameof(Resend),1f);
    }

    /// <summary>
    /// 現所有者から最新の状態を再送します。引数はありません。返り値はvoidです。
    /// </summary>
    public void Resend() { if (Networking.IsOwner(gameObject)) RequestSerialization(); }

    // ----------------------------------------

    /// <summary>
    /// 各色の有効な消去番号を返します。引数 slot（int）は色番号です。返り値（int）は番号、受信前は−1です。
    /// </summary>
    public int Generation(int slot) { return initialized ? known[slot] : -1; }

    /// <summary>
    /// 最後に共有された使用済み筆跡数を返します。引数 slot（int）は色番号です。返り値（int）は使用数です。
    /// </summary>
    public int Count(int slot) { return knownCount[slot]; }

    /// <summary>
    /// 新規の一筆に一度だけ空き番号を予約します。引数 slot・epoch（int）は色と消去番号、ticket（double）は筆跡識別時刻です。返り値はvoidです。
    /// </summary>
    public void RequestSlot(int slot,int epoch,double ticket)
    {
        int player=Networking.LocalPlayer.playerId;
        if (Networking.IsOwner(gameObject)) Reserve(slot,epoch,player,ticket);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Reserve),slot,epoch,player,ticket);
    }

    /// <summary>
    /// 次の通し番号を板の所有者が割り当てます。満杯なら既存の一筆も上書きしません。
    /// 引数 slot・epoch・player（int）は色・消去番号・参加者番号、ticket（double）は筆跡識別時刻です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 20)]
    public void Reserve(int slot,int epoch,int player,double ticket)
    {
        if (!Networking.IsOwner(gameObject) || slot<0 || slot>2) return;
        int index=-1;
        if (epoch==known[slot])
        {
            if (reserved[slot]>0 && lastWriter[slot]==player && lastTicket[slot]==ticket)
                index=reserved[slot]-1;
            else if (reserved[slot]<pens[slot].Capacity())
            {
                index=reserved[slot]++;
                lastWriter[slot]=player; lastTicket[slot]=ticket;
                ApplyHeader(); RequestSerialization();
            }
        }
        if (player==Networking.LocalPlayer.playerId) Grant(slot,epoch,player,index,ticket);
        else SendCustomNetworkEvent(NetworkEventTarget.All,nameof(Grant),slot,epoch,player,index,ticket);
    }

    /// <summary>
    /// 予約した端末に確定番号を渡します。引数 slot・epoch・player・index（int）は色・消去番号・参加者・番号、ticket（double）は識別時刻です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 20)]
    public void Grant(int slot,int epoch,int player,int index,double ticket)
    {
        if (Networking.LocalPlayer.playerId==player && slot>=0 && slot<3) pens[slot].AcceptSlot(epoch,index,ticket);
    }

    /// <summary>
    /// 板の所有者へ消去操作を送ります。引数 slot（int）は色番号、−1はこの板の全色です。返り値はvoidです。
    /// </summary>
    public void RequestErase(int slot)
    {
        if (Networking.IsOwner(gameObject)) Erase(slot);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Erase),slot);
    }

    /// <summary>
    /// 指定した色の番号を所有者だけが更新します。引数 slot（int）は色番号、−1は全色です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 8)]
    public void Erase(int slot)
    {
        if (!Networking.IsOwner(gameObject) || slot< -1 || slot>=3) return;
        for (int i=0;i<3;i++) if (slot<0 || slot==i)
        {
            generations[i]=known[i]+1; reserved[i]=0; lastWriter[i]=0; lastTicket[i]=0;
        }
        ApplyHeader(); RequestSerialization();
    }

    /// <summary>
    /// 新しい番号を各ペンに適用します。遅れて届いた古い番号では巻き戻しません。引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyHeader()
    {
        bool first=!initialized;
        initialized=true;
        for (int i=0;i<3;i++)
        {
            if (generations[i]<known[i]) continue;
            bool changed=first || generations[i]>known[i];
            if (changed) { known[i]=generations[i]; knownCount[i]=reserved[i]; }
            else if (reserved[i]>knownCount[i]) knownCount[i]=reserved[i];
            if (changed) pens[i].RefreshGeneration();
            pens[i].RefreshLimit();
        }
    }
}

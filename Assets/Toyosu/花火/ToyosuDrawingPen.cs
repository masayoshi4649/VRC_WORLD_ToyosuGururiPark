using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

/// <summary>ペンの入力を実距離の点列へ変換し、割り当てた同期ページの必要な区間に保存します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class ToyosuDrawingPen : UdonSharpBehaviour
{
    public Transform penTip;
    public ToyosuInkStroke[] transmitters;
    public ToyosuInkBoard board;
    public int slot;
    public LineRenderer preview;
    public Text fullNotice;
    public float minMoveDistance=.005f;
    private int active=-1,epoch,sequence,newPoints;
    private bool down,waiting;
    private double ticket;
    private float sendAt,retryAt;

    /// <summary>
    /// 使用可能な筆数の物理上限を返します。引数はありません。返り値（int）は同期ページ数の32倍です。
    /// </summary>
    public int Capacity() { return transmitters.Length*32; }

    /// <summary>
    /// 指定した一筆の確定済み座標を取得します。引数 ordinal（int）は通し番号です。返り値（Vector3[]）は点列かnullです。
    /// </summary>
    public Vector3[] ReadStroke(int ordinal)
    {
        if (ordinal<0 || ordinal>=Capacity()) return null;
        return transmitters[ordinal%transmitters.Length].Read(ordinal/transmitters.Length);
    }

    /// <summary>
    /// 筆先を直ちに表示し、最初の一点を保存する枠を要求します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnPickupUseDown()
    {
        if (down || waiting || !Utilities.IsValid(Networking.LocalPlayer)) return;
        epoch=board.Generation(slot);
        if (epoch<0 || board.Count(slot)>=Capacity()) { RefreshLimit(); return; }
        if (!Networking.IsOwner(gameObject)) Networking.SetOwner(Networking.LocalPlayer,gameObject);
        down=true; waiting=true; active=-1; sequence=0; newPoints=0;
        double stamp=Networking.GetServerTimeInSeconds()+Networking.LocalPlayer.playerId*.0000001;
        ticket=stamp>ticket ? stamp : ticket+.0001;
        preview.positionCount=1; preview.SetPosition(0,penTip.position);
        retryAt=Time.realtimeSinceStartup+2f; sendAt=Time.realtimeSinceStartup+.27f;
        board.RequestSlot(slot,epoch,ticket);
    }

    /// <summary>
    /// 確定した保存先に、予約中の動きも含めて一筆を移します。
    /// 引数 grantedEpoch・index（int）は消去番号・通し番号、grantedTicket（double）は予約時刻です。返り値はvoidです。
    /// </summary>
    public void AcceptSlot(int grantedEpoch,int index,double grantedTicket)
    {
        if (!waiting || grantedTicket!=ticket || grantedEpoch!=epoch) return;
        waiting=false;
        if (index<0 || index>=Capacity() || board.Generation(slot)!=epoch)
        {
            down=false; preview.positionCount=0; RefreshLimit(); return;
        }
        active=index; Publish();
        if (!down) { active=-1; preview.positionCount=0; }
    }

    /// <summary>
    /// 新しい点を一定間隔で送り、移動中の所有者への予約を再試行します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (down) AppendTip(false);
        if (waiting && Time.realtimeSinceStartup>=retryAt)
        {
            retryAt=Time.realtimeSinceStartup+2f; board.RequestSlot(slot,epoch,ticket);
        }
        if (active>=0 && newPoints>0 && Time.realtimeSinceStartup>=sendAt)
        {
            Publish(); newPoints=0; sendAt=Time.realtimeSinceStartup+.27f+preview.positionCount*.0015f;
        }
    }

    /// <summary>
    /// 押し終えた先端位置まで保存します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnPickupUseUp() { Finish(); }

    /// <summary>
    /// ペンを離しても確定した筆跡を保ちます。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnDrop() { Finish(); }

    // ----------------------------------------

    /// <summary>
    /// 明示的な消去が届いたときに描画中の線を閉じ、保存ページの消去番号をそろえます。引数はありません。返り値はvoidです。
    /// </summary>
    public void RefreshGeneration()
    {
        if ((down || waiting || active>=0) && epoch!=board.Generation(slot))
        {
            active=-1; down=false; waiting=false; newPoints=0; preview.positionCount=0;
        }
        for (int i=0;i<transmitters.Length;i++) transmitters[i].RefreshLine();
    }

    /// <summary>
    /// 満杯のときだけ掛け板に手動消去の案内を表示します。引数はありません。返り値はvoidです。
    /// </summary>
    public void RefreshLimit()
    {
        if (fullNotice) fullNotice.text=board.Count(slot)>=Capacity() ? "満杯・消去で再開" : "";
    }

    /// <summary>
    /// 描いている一筆だけにワールド座標を追記します。引数 final（bool）は5ミリ未満の終点も含む指定です。返り値はvoidです。
    /// </summary>
    private void AppendTip(bool final)
    {
        int n=preview.positionCount;
        if (n<1 || n>=512) return;
        var p=penTip.position;
        if ((p-preview.GetPosition(n-1)).sqrMagnitude<=(final ? .000001f*.000001f : minMoveDistance*minMoveDistance)) return;
        preview.positionCount=n+1; preview.SetPosition(n,p); newPoints++;
    }

    /// <summary>
    /// 点列を確定します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Finish()
    {
        if (!down) return;
        AppendTip(true); down=false;
        if (active>=0) { Publish(); active=-1; preview.positionCount=0; }
        newPoints=0;
    }

    /// <summary>
    /// 予約済みのページへ、この一筆だけを転送します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Publish()
    {
        if (active<0 || board.Generation(slot)!=epoch) return;
        var points=new Vector3[preview.positionCount]; preview.GetPositions(points);
        transmitters[active%transmitters.Length].Write(epoch,active/transmitters.Length,ticket,++sequence,points);
    }
}

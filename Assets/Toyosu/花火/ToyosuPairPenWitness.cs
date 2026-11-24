using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>実機二台で使用中のペンを別端末から消し、三つの掛け板の独立性を確かめます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuPairPenWitness : UdonSharpBehaviour
{
    public ToyosuDrawingPen[] pens;
    [UdonSynced] private int stage;
    private int localStage=-1, first=-1;
    private float entered, next;
    private bool acted, finished;
    private Vector3 previousFirstPoint;

    /// <summary>
    /// 両端末が別々の線の実座標と各消去操作の結果を観測します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (finished || !Utilities.IsValid(Networking.LocalPlayer) || Time.realtimeSinceStartup<next) return;
        next=Time.realtimeSinceStartup+.18f;
        if (localStage!=stage) { localStage=stage; entered=Time.realtimeSinceStartup; acted=false; }
        bool owner=Networking.IsOwner(gameObject);
        if (stage==6 || stage==7 || Time.realtimeSinceStartup-entered>115f)
        {
            finished=true;
            Debug.LogError("[豊洲ペン二人] "+(stage==6 ? "合格" : "未完了")+" 段階 "+stage+" 端末 "+Networking.LocalPlayer.playerId);
            if (owner && stage<6) Advance(7);
            return;
        }
        if (stage==0)
        {
            if (!owner || pens[0].board.Generation(0)<0 || pens[3].board.Generation(0)<0 || pens[6].board.Generation(0)<0) return;
            Draw(0); Draw(2); Draw(3); Draw(6);
            for (int i=0;i<40;i++) Draw(1);
            Debug.LogError("[豊洲ペン二人] 初筆時の実参加者数 "+VRCPlayerApi.GetPlayerCount());
            Advance(1); return;
        }

        // ----------------------------------------
        if (stage==2 && owner)
        {
            if (!acted) { acted=true; pens[0].OnPickupUseDown(); }
            if (Length(0,1)<4) pens[0].transform.position+=Vector3.up*.026f;
        }
        if (stage==3 && !owner && !acted) { acted=true; pens[0].board.RequestErase(0); }
        if (stage==4 && !acted)
        {
            acted=true;
            if (owner) { pens[0].OnPickupUseUp(); Draw(0); }
            else pens[3].board.RequestErase(-1);
        }
        if (stage==5 && !owner && !acted)
        {
            acted=true;
            var mesh=pens[0].transmitters[0].filter.sharedMesh;
            if (mesh) mesh.Clear();
            pens[0].transmitters[0].OnDeserialization(); pens[0].transmitters[0].Rebuild();
            Draw(0);
        }
        bool red=Length(0,0)>=2;
        bool green=Length(1,0)>=2 && Length(1,39)>=2;
        bool blue=Length(2,0)>=2;
        bool tent1=Length(3,0)>=2;
        bool tent2=Length(6,0)>=2;
        bool pass=stage==1 && red && green && blue && tent1 && tent2;
        var sharedPage=pens[1].transmitters[0].filter.sharedMesh;
        if (stage==1 && pass) pass=sharedPage && sharedPage.vertexCount>=8 && pens[1].board.Count(1)==40 &&
            pens[1].GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_Channel")==1f &&
            pens[1].transmitters[0].GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_Channel")==1f;
        if (stage==2) pass=red && Length(0,1)>=2;
        if (stage==3) pass=!red && green && Length(0,1)==0 && blue && tent1 && tent2 && Time.realtimeSinceStartup-entered>1f;
        if (stage==4)
        {
            pass=red && green && blue && !tent1 && tent2 && Length(0,1)==0;
            if (pass) previousFirstPoint=pens[0].ReadStroke(0)[0];
        }
        if (stage==5) pass=red && green && blue && !tent1 && tent2 && Length(0,1)>=2 &&
            (pens[0].ReadStroke(0)[0]-previousFirstPoint).sqrMagnitude<.000025f &&
            Networking.IsOwner(pens[0].gameObject)!=owner;
        if (!pass || VRCPlayerApi.GetPlayerCount()<2) return;
        Debug.LogError("[豊洲ペン二人] 端末 "+Networking.LocalPlayer.playerId+" 段階 "+stage+" 屋外赤 "+red+" 屋外緑40筆 "+green+" 屋外青 "+blue+" 室一 "+tent1+" 室二 "+tent2);
        if (stage==1) Debug.LogError("[豊洲ペン二人] 端末 "+Networking.LocalPlayer.playerId+" 緑の予約筆数 "+pens[1].board.Count(1)+
            " 同期ページ数 "+pens[1].transmitters.Length+" 最初のページの頂点数 "+sharedPage.vertexCount+
            " 最初のページの送信バイト数 "+pens[1].transmitters[0].sentBytes);
        next=Time.realtimeSinceStartup+1f;
        if (owner) Report(stage,Networking.LocalPlayer.playerId);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Report),stage,Networking.LocalPlayer.playerId);
    }

    /// <summary>
    /// 指定した一筆が両端末で何点に復元されたかを読みます。引数 pen・ordinal（int）はペンと筆番号です。返り値（int）は点数です。
    /// </summary>
    private int Length(int pen,int ordinal)
    {
        var points=pens[pen].ReadStroke(ordinal); return points==null ? 0 : points.Length;
    }

    /// <summary>
    /// 本番の押下と解放で確定済みの一筆を作ります。引数 index（int）はペンです。返り値はvoidです。
    /// </summary>
    private void Draw(int index)
    {
        var pen=pens[index]; pen.OnPickupUseDown();
        pen.transform.position+=Vector3.right*.084f; pen.OnPickupUseUp();
    }

    /// <summary>
    /// 相異なる参加者の表示が一致したときに次へ進みます。引数 observed・player（int）は段階と端末です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 8)]
    public void Report(int observed,int player)
    {
        if (!Networking.IsOwner(gameObject) || observed!=stage || player==first) return;
        if (first<0) first=player; else Advance(stage+1);
    }

    /// <summary>
    /// 次の観測段階を配信します。引数 value（int）は段階です。返り値はvoidです。
    /// </summary>
    private void Advance(int value) { first=-1; stage=value; RequestSerialization(); }
}

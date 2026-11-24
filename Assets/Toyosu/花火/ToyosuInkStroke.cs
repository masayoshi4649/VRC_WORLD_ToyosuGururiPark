using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

/// <summary>同色の最大32筆を一ページの可変長点列として同期し、ページ全体を一枚のメッシュに描きます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuInkStroke : UdonSharpBehaviour
{
    public ToyosuInkBoard board;
    public int slot;
    public MeshFilter filter;
    [UdonSynced] private int generation, revision;
    [UdonSynced] private int[] lengths=new int[32], sequences=new int[32];
    [UdonSynced] private double[] stamps=new double[32];
    [UdonSynced] private Vector3[] packed=new Vector3[0];
    private Vector3[][] lines=new Vector3[32][];
    private int[] versions=new int[32];
    private double[] tickets=new double[32];
    private int epoch=-1, latest;
    private bool pendingMesh;
    private Mesh geometry;
    public int sentBytes;

    /// <summary>
    /// 受信済みの一筆を取得します。引数 item（int）はページ内の番号です。返り値は点列（Vector3[]）、未使用はnullです。
    /// </summary>
    public Vector3[] Read(int item)
    {
        if (item<0 || item>=32 || epoch!=board.Generation(slot)) return null;
        return lines[item];
    }

    /// <summary>
    /// 筆先の更新をこのページの所有者へ届けます。引数 e・item・version（int）は消去番号・筆番号・版、stamp（double）は予約番号、data（Vector3[]）は点列です。返り値はvoidです。
    /// </summary>
    public void Write(int e,int item,double stamp,int version,Vector3[] data)
    {
        if (Networking.IsOwner(gameObject)) Receive(e,item,stamp,version,data);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Receive),e,item,stamp,version,data);
    }

    /// <summary>
    /// 版と予約番号を照合してページ内の一筆だけを更新します。
    /// 引数 e・item・version（int）は消去番号・筆番号・版、stamp（double）は予約番号、data（Vector3[]）は点列です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 12)]
    public void Receive(int e,int item,double stamp,int version,Vector3[] data)
    {
        if (!Networking.IsOwner(gameObject) || e!=board.Generation(slot) || item<0 || item>=32 ||
            data==null || data.Length<1 || data.Length>512 || version<1) return;
        if (epoch!=e) RefreshLine();
        if (epoch!=e || (lines[item]!=null && (tickets[item]!=stamp || version<=versions[item]))) return;
        lines[item]=data; tickets[item]=stamp; versions[item]=version;
        latest++; QueueMesh(); RequestSerialization();
    }

    /// <summary>
    /// 送信の直前に、実際に使用している座標だけを平坦な配列へ連結します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnPreSerialization()
    {
        if (epoch<0) return;
        generation=epoch; revision=latest;
        int total=0;
        for (int i=0;i<32;i++)
        {
            lengths[i]=lines[i]==null ? 0 : lines[i].Length;
            sequences[i]=versions[i]; stamps[i]=tickets[i]; total+=lengths[i];
        }
        packed=new Vector3[total]; int at=0;
        for (int i=0;i<32;i++)
        {
            if (lengths[i]>0) System.Array.Copy(lines[i],0,packed,at,lengths[i]);
            at+=lengths[i];
        }
    }

    /// <summary>
    /// 消去番号・版と各筆の長さを確認し、途中参加時にも線をつながず復元します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnDeserialization()
    {
        if (generation<epoch || (generation==epoch && revision<latest) || lengths.Length!=32 || sequences.Length!=32 || stamps.Length!=32) return;
        int total=0;
        for (int i=0;i<32;i++) { if (lengths[i]<0 || lengths[i]>512) return; total+=lengths[i]; }
        if (packed.Length!=total) return;
        int at=0;
        for (int i=0;i<32;i++)
        {
            int count=lengths[i]; lines[i]=null;
            if (count>0) { var part=new Vector3[count]; System.Array.Copy(packed,at,part,0,count); lines[i]=part; }
            at+=count; versions[i]=sequences[i]; tickets[i]=stamps[i];
        }
        epoch=generation; latest=revision; RefreshLine();
    }

    /// <summary>
    /// 板の単色・全色消去をこのページにも反映します。引数はありません。返り値はvoidです。
    /// </summary>
    public void RefreshLine()
    {
        int fresh=board.Generation(slot);
        if (fresh>epoch)
        {
            bool had=latest>0;
            epoch=fresh; latest=0;
            lines=new Vector3[32][]; versions=new int[32]; tickets=new double[32];
            if (had && Networking.IsOwner(gameObject)) RequestSerialization();
        }
        QueueMesh();
    }

    /// <summary>
    /// 同じフレームに入った複数の追記を一度のメッシュ更新にまとめます。引数はありません。返り値はvoidです。
    /// </summary>
    private void QueueMesh()
    {
        if (pendingMesh) return;
        pendingMesh=true; SendCustomEventDelayedFrames(nameof(Rebuild),1);
    }

    // ----------------------------------------

    /// <summary>
    /// 各点に線幅の両端と実際の弧長を与え、互いに離れた筆跡を一枚のメッシュとして描きます。引数はありません。返り値はvoidです。
    /// </summary>
    public void Rebuild()
    {
        pendingMesh=false;
        int count=0, segments=0;
        if (epoch==board.Generation(slot))
        {
            for (int i=0;i<32;i++)
            {
                if (lines[i]==null || lines[i].Length<2) continue;
                count+=lines[i].Length; segments+=lines[i].Length-1;
            }
        }
        if (geometry!=null) geometry.Clear();
        if (segments==0) return;
        if (geometry==null) { geometry=new Mesh(); geometry.MarkDynamic(); filter.sharedMesh=geometry; }
        var vertices=new Vector3[count*2]; var tangents=new Vector3[vertices.Length];
        var uv=new Vector2[vertices.Length]; var triangles=new int[segments*6];
        var toLocal=transform.worldToLocalMatrix;
        int index=0,tri=0;
        for (int i=0;i<32;i++)
        {
            var stroke=lines[i];
            if (stroke==null || stroke.Length<2) continue;
            float distance=0f;
            for (int j=0;j<stroke.Length;j++)
            {
                if (j>0) distance+=Vector3.Distance(stroke[j-1],stroke[j]);
                Vector3 direction=stroke[Mathf.Min(stroke.Length-1,j+1)]-stroke[Mathf.Max(0,j-1)];
                if (direction.sqrMagnitude<.0000000001f && j>0) direction=stroke[j]-stroke[j-1];
                var point=toLocal.MultiplyPoint3x4(stroke[j]); var tangent=toLocal.MultiplyVector(direction).normalized;
                vertices[index]=point; vertices[index+1]=point; tangents[index]=tangent; tangents[index+1]=tangent;
                uv[index]=new Vector2(distance,-1f); uv[index+1]=new Vector2(distance,1f);
                if (j>0)
                {
                    triangles[tri++]=index-2; triangles[tri++]=index-1; triangles[tri++]=index;
                    triangles[tri++]=index; triangles[tri++]=index-1; triangles[tri++]=index+1;
                }
                index+=2;
            }
        }
        geometry.vertices=vertices; geometry.normals=tangents; geometry.uv=uv; geometry.triangles=triangles;
        geometry.RecalculateBounds(); var bounds=geometry.bounds; bounds.Expand(.04f); geometry.bounds=bounds;
    }

    /// <summary>
    /// 実送信サイズを記録し、一時的な失敗時に最新ページを再送します。引数 result（SerializationResult）は結果です。返り値はvoidです。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        if (result.success) sentBytes=result.byteCount;
        else if (Networking.IsOwner(gameObject)) SendCustomEventDelayedSeconds(nameof(Resend),1f);
    }

    /// <summary>
    /// 所有端末から最新の状態を再送します。引数はありません。返り値はvoidです。
    /// </summary>
    public void Resend() { if (Networking.IsOwner(gameObject)) RequestSerialization(); }
}

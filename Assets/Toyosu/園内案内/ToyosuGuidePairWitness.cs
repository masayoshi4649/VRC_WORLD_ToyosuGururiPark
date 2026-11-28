using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>二台の公式端末で地図の実際の面を押し、屋外とテントで現在地・人数が一致することを確かめます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuGuidePairWitness : UdonSharpBehaviour
{
    public ToyosuParkGuide guide;
    public VRC.SDK3.Components.VRCStation bench;
    public Vector3[] siteAimLocal, countAimLocal;
    [UdonSynced] private int stage;
    private int entered = -1, reported = -1, firstPlayer = -1;
    private bool waitingForPress;
    private float next, retryMove, retryReport, diagnosticAt, stateAt, retryOpening;
    private bool finished, manualOpen;
    private Vector3 panelPosition;
    private Quaternion panelRotation;
    private Vector3 openedFrom;
    private int seatPhase;
    private bool seated, releaseConfirmed;

    /// <summary>
    /// 両端末が全区画を一周し、同じ場所と別々の場所のどちらも通る試験経路を求めます。
    /// 引数 step（int）は段階、first（bool）は先発の指定。返り値（int）は目的区画です。
    /// </summary>
    private int Destination(int step, bool first)
    {
        int zones = guide.landings.Length;
        if (step < 2 || step >= zones+2) return 0;
        return (step-2+(first ? 0 : 1)) % zones;
    }

    /// <summary>
    /// 自分の現在地にだけ届く個人地図を呼び、次のフレームに指す位置と向きを記録します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Approach()
    {
        guide.Summon();
        waitingForPress=true;
        panelPosition=guide.boardRoot.position;
        panelRotation=guide.boardRoot.rotation;
        retryMove=Time.realtimeSinceStartup+4f;
    }

    /// <summary>
    /// 公式端末の実際の頭の位置から園路・建物を含む物理空間に照準を通し、最初に当たった区画面を操作します。
    /// 引数 area（int）は狙う区画番号。返り値（bool）は照準が目的地の面に命中したとき真です。
    /// </summary>
    private bool PressSurface(int area)
    {
        var surface = guide.mapAreas[area];
        Vector3 localPoint=Networking.IsOwner(gameObject) ? siteAimLocal[area] : countAimLocal[area];
        Vector3 point = surface.transform.TransformPoint(localPoint);
        var eye = Networking.LocalPlayer.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 delta = point-eye;
        RaycastHit hit;
        int worldLayers=Physics.DefaultRaycastLayers & ~((1<<9)|(1<<10)|(1<<12)|(1<<18)|(1<<19));
        if (delta.magnitude > 2.55f || !Physics.Raycast(eye,delta.normalized,out hit,delta.magnitude+.03f,
                worldLayers,QueryTriggerInteraction.Ignore) || !Utilities.IsValid(hit.collider) ||
                hit.collider.gameObject != surface.gameObject) return false;
        surface.Interact();
        return true;
    }

    // ----------------------------------------
    /// <summary>
    /// 同室の二人が一枚の地図から全区画へ移動し、両端末の地図と人数が一致してから段階を進めます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        var local = Networking.LocalPlayer;
        float now = Time.realtimeSinceStartup;
        if (!Utilities.IsValid(local)) return;
        if (finished) { WatchManualInput(local); return; }
        if (now < next) return;
        next = now + .32f;
        bool host = Networking.IsOwner(gameObject);
        int population = VRCPlayerApi.GetPlayerCount();
        if (now>=stateAt)
        {
            stateAt=now+12f;
            Debug.LogError("[豊洲案内試験] 端末状態 "+(local.isMaster?"先発":"後発")+" 段階 "+stage+
                " 参加者 "+population+" 所有 "+host+" マスター "+local.isMaster+
                " 地図表示 "+guide.boardRoot.gameObject.activeSelf+" 確定 "+reported+" 指示待ち "+waitingForPress);
        }
        // 一人での実面・座標・表示をすでに確定した端末は、二人になった時点から両端末の入力検証を始めます。
        if (stage==0 && population==2 && now>=retryOpening)
        {
            retryOpening=now+2f;
            if (host && reported==0) { BeginPairedSteps(); return; }
            if (!host && !local.isMaster) SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(BeginPairedSteps));
        }
        if (host && stage==2 && seatPhase<3)
        {
            if(seatPhase==0)
            {
                Transform entry=bench.stationExitPlayerLocation;
                local.TeleportTo(entry.position,entry.rotation);
            }
            else if(seatPhase==1) bench.UseStation(local);
            else
            {
                if(!seated) { Debug.LogError("[豊洲案内試験] ベンチへの着席待ち"); return; }
                Debug.LogError("[豊洲案内試験] 園路の実ベンチに着席中、個人地図を呼出");
            }
            seatPhase++;
            next=now+.85f;
            return;
        }
        int area = Destination(stage,host);
        if (entered != stage)
        {
            entered = stage;
            Approach();
            return;
        }
        if (waitingForPress)
        {
            if (guide.boardRoot.gameObject.activeSelf && Vector3.Distance(guide.boardRoot.position,panelPosition)<.002f &&
                Quaternion.Angle(guide.boardRoot.rotation,panelRotation)<.1f && PressSurface(area)) waitingForPress = false;
            else if (now >= retryMove)
            {
                Debug.LogError("[豊洲案内試験] 地図面への照準を再確認 段階 "+stage+" 区画 "+area);
                Approach();
            }
            return;
        }
        var feet = local.GetPosition();
        if(host && stage==2 && seatPhase==3)
        {
            if(seated || !releaseConfirmed || Vector3.Distance(feet,guide.landings[area].position)>1.2f)
            {
                if(now>=diagnosticAt)
                {
                    diagnosticAt=now+5f;
                    Debug.LogError("[豊洲案内試験] 着席からの転移待ち 着席 "+seated+" 離席 "+releaseConfirmed);
                }
                return;
            }
            seatPhase=4;
            Debug.LogError("[豊洲案内試験] ベンチから地図で別区画へ着地、離席を確認");
            next=now+1.2f;
            return;
        }
        int departure = guide.landings.Length+3;
        if (now >= diagnosticAt && reported != stage)
        {
            diagnosticAt = now+15;
            Debug.LogError("[豊洲案内試験] 照合中 "+stage+" 参加者 "+population+" 到着誤差 "+
                Vector3.Distance(feet,guide.landings[area].position)+" 人数 "+guide.mapCounts[area].text);
        }
        if (Vector3.Distance(feet,guide.landings[area].position)>1.2f || guide.ZoneAt(feet)!=area)
        {
            if (now >= retryMove) Approach();
            return;
        }
        if (guide.boardRoot.gameObject.activeSelf) return;
        if (stage == 0 && host && population == 2) { Advance(); return; }
        if (stage == 0 && !host) return;
        if (stage > 0 && stage < departure && population != 2) return;
        if (stage == departure && (!host || population != 1)) return;
        Vector2 pixel = guide.MapPixel(feet);
        Vector2 marker = new Vector2(pixel.x,-pixel.y);
        if (!guide.marker.gameObject.activeSelf || (guide.marker.anchoredPosition-marker).sqrMagnitude>1f) return;
        for (int zone=0; zone<guide.landings.Length; zone++)
        {
            int count = zone==area ? 1 : 0;
            if (population==2 && zone==Destination(stage,!host)) count++;
            if (guide.mapCounts[zone].text != count+"人") return;
        }
        if (reported != stage)
        {
            reported = stage;
            Debug.LogError("[豊洲案内試験] " + (host ? "先発" : "後発") + " 確認 段階 "+stage+
                " 区画 "+area+" 参加者 "+population+" 地図人数 "+guide.mapCounts[area].text);
        }
        if (stage==departure) { finished=true; return; }
        if (stage==0 || now<retryReport) return;
        retryReport = now+1;
        if (host) Acknowledge(stage,local.playerId);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Acknowledge),stage,local.playerId);
    }

    /// <summary>
    /// 観測器と同じベンチに座った本人の着席イベントを記録します。
    /// 引数 player（VRCPlayerApi）は座った人。返り値はありません（void）。
    /// </summary>
    public override void OnStationEntered(VRCPlayerApi player) { if(player.isLocal) { seated=true; releaseConfirmed=false; } }

    /// <summary>
    /// 観測器と同じベンチから実際に離れたことを記録します。
    /// 引数 player（VRCPlayerApi）は離席した人。返り値はありません（void）。
    /// </summary>
    public override void OnStationExited(VRCPlayerApi player) { if(player.isLocal) { seated=false; releaseConfirmed=true; } }

    /// <summary>
    /// 二人での巡回完了後に、残った端末で実際のキーとマウスを操作した結果だけを記録します。
    /// 引数 local（VRCPlayerApi）は操作中の本人です。返り値はありません（void）。
    /// </summary>
    private void WatchManualInput(VRCPlayerApi local)
    {
        if(Input.GetKeyDown(KeyCode.E)) Debug.LogError("[豊洲案内試験] 手動 E押下");
        bool open=guide.boardRoot.gameObject.activeSelf;
        if(open && !manualOpen)
        {
            openedFrom=local.GetPosition();
            Debug.LogError("[豊洲案内試験] 手動 地図が開いた 区画 "+guide.ZoneAt(openedFrom));
        }
        else if(!open && manualOpen)
        {
            Vector3 landing=local.GetPosition();
            float distance=Vector3.Distance(openedFrom,landing);
            Debug.LogError("[豊洲案内試験] 手動 地図が閉じた 区画 "+guide.ZoneAt(landing)+" 移動距離 "+distance);
        }
        else if(open && (Vector3.Distance(guide.boardRoot.position,panelPosition)>.01f ||
                        Quaternion.Angle(guide.boardRoot.rotation,panelRotation)>.4f))
            Debug.LogError("[豊洲案内試験] 手動 地図を正面へ再配置");
        manualOpen=open;
        if(open)
        {
            panelPosition=guide.boardRoot.position;
            panelRotation=guide.boardRoot.rotation;
        }
    }

    /// <summary>
    /// 先発・後発の異なる二人が同じ段階の判定を完了した場合にだけ次へ進めます。
    /// 引数 seen・id（int）は段階と確認した参加者番号。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:4)]
    public void Acknowledge(int seen, int id)
    {
        int last=guide.landings.Length+2;
        if (!Networking.IsOwner(gameObject) || seen!=stage || stage<1 || stage>last || id==firstPlayer) return;
        if (firstPlayer<0) { firstPlayer=id; return; }
        if (stage==last) Debug.LogError("[豊洲案内試験] 二端末の全区画照合を完了。後発の退出待ち。");
        Advance();
    }

    /// <summary>
    /// 後発が参加した通知を受け、一人の表示を確定済みの所有者だけが二人での実入力試験を開始します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:2)]
    public void BeginPairedSteps()
    {
        if (!Networking.IsOwner(gameObject) || stage!=0 || reported!=0 || VRCPlayerApi.GetPlayerCount()!=2) return;
        Debug.LogError("[豊洲案内試験] 先発一人の表示確定後、二端末での確認を開始");
        Advance();
    }

    /// <summary>
    /// 次の測定番号を両端末に同期します。引数はありません。返り値はありません（void）。
    /// </summary>
    private void Advance()
    {
        firstPlayer=-1;
        stage++;
        RequestSerialization();
    }
}

using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>二台の実クライアントで室を移動し、相手の実音声設定、名簿とローカル機器を調べます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuPairTentWitness : UdonSharpBehaviour
{
    public ToyosuTentRooms service;
    [UdonSynced] private int stage;
    [UdonSynced] private int transferPlayer;
    private int localStage=-1, firstId=-1;
    private float phaseAt, next, ackAt, lastDiagnostic;
    private bool finished, baseline, switched;
    private float far, near, gain, radius;
    private VRCPlayerApi[] players=new VRCPlayerApi[80];
    private VRCPlayerApi other;
    private bool reportedLock, departedProbe;
    private float departedAt;

    /// <summary>
    /// 指定室の出入口中央を基準に、二人の足元を壁の内外に置きます。
    /// 引数 room（int）は基準室、depth・side（float）は入口からの奥行き・横ずれ。返り値（Vector3）は世界位置です。
    /// </summary>
    private Vector3 Spot(int room,float depth,float side)
    {
        BoxCollider b=service.rooms[room-1];
        Vector3 p=b.center+new Vector3(side,-b.size.y*.5f+.30f,-b.size.z*.5f+depth);
        return b.transform.TransformPoint(p);
    }

    /// <summary>
    /// この段階の目標室を求めます。引数 host（bool）は一人目かどうかです。返り値（int）は屋外0・室1・室2です。
    /// </summary>
    private int Expected(bool host)
    {
        if(stage==2) return host ? 1 : 0;
        if(stage==3) return 1;
        if(stage==4) return host ? 1 : 2;
        if(stage==5) return 2;
        return 0;
    }

    /// <summary>
    /// 新しい段階の開始時に、本人だけを検証点へ移します。引数 host（bool）は一人目かどうかです。返り値はvoidです。
    /// </summary>
    private void Move(bool host)
    {
        int room=Expected(host);
        Vector3 p=stage==2 ? Spot(1,host ? .20f : -.20f,0) :
                  Spot(room==0 ? 1 : room,room==0 ? -1.45f : 1.6f,host ? -.55f : .55f);
        Networking.LocalPlayer.TeleportTo(p,service.rooms[room==0 ? 0 : room-1].transform.rotation);
    }

    // ----------------------------------------

    /// <summary>
    /// 共有した各段階で自分のSDK実測値を調べ、両参加者から確認があるまで段階を進めません。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        float now=Time.realtimeSinceStartup;
        if(finished || now<next || !Utilities.IsValid(Networking.LocalPlayer)) return;
        next=now+.22f;
        bool host=Networking.IsOwner(gameObject);
        if(localStage!=stage)
        {
            localStage=stage; phaseAt=now; ackAt=0; switched=false; lastDiagnostic=now+8;
            if(stage>=1 && stage<=6) Move(host);
            if(stage>=7 && stage<20) MoveForLock(host);
        }
        if(stage==20) { CheckDeparture(host,now); return; }
        if(now-phaseAt>100)
        {
            finished=true; Debug.LogError("[豊洲テント二人] 未完了 段階 "+stage+" 室 "+service.LocalRoom);
            return;
        }
        if(stage==0)
        {
            if(host && VRCPlayerApi.GetPlayerCount()>=2 && now-phaseAt>3) Advance(1);
            return;
        }
        if(!Utilities.IsValid(other))
        {
            VRCPlayerApi.GetPlayers(players);
            for(int i=0;i<players.Length;i++) if(Utilities.IsValid(players[i]) && !players[i].isLocal) {other=players[i];break;}
            if(!Utilities.IsValid(other)) return;
        }
        if(stage>=7) { CheckLock(host,now); return; }
        int local=Expected(host), remote=Expected(!host);
        if(now-phaseAt<.9f || now<ackAt) return;
        int observed=service.RoomAt(other.GetPosition());
        if(now>=lastDiagnostic)
        {
            lastDiagnostic=now+8;
            Debug.LogError("[豊洲テント二人] 経過 "+stage+" 自室 "+service.LocalRoom+" 相手室 "+observed+" 実距離上限 "+other.GetVoiceDistanceFar()+
                " 名簿 "+service.totals[0].text+"・"+service.totals[1].text);
        }
        if(service.LocalRoom!=local || observed!=remote) return;
        if(stage==1 && !baseline)
        {
            baseline=true;
            other.SetVoiceDistanceFar(host ? 18 : 21); other.SetVoiceDistanceNear(.55f);
            other.SetVoiceVolumetricRadius(.18f); other.SetVoiceGain(host ? 8 : 9);
            far=other.GetVoiceDistanceFar(); near=other.GetVoiceDistanceNear(); radius=other.GetVoiceVolumetricRadius(); gain=other.GetVoiceGain();
            if(far<10 || gain<1) {finished=true; Debug.LogError("[豊洲テント二人] 音声基準の設定失敗");return;}
        }
        if(!switched && ((stage==3 && host) || (stage==5 && !host)))
        {
            switched=true;
            service.ToggleMirror(); service.ToggleFabric();
            if(host) service.ToggleVideo();
        }
        for(int r=0;r<2;r++)
        {
            int occupants=(local==r+1 ? 1 : 0)+(remote==r+1 ? 1 : 0);
            if(service.totals[r].text!=occupants.ToString()+"人") return;
            if(remote==r+1 && service.names[r*8].text!=other.displayName && service.names[r*8+1].text!=other.displayName) return;
            bool enabled=(host && r==0 && stage>=3 && local==1) || (!host && r==1 && stage>=5 && local==2);
            if(service.mirrors[r].activeSelf!=enabled || (service.fabric[r].GetFloat("_OpenInside")>.5f)!=enabled) return;
            bool present=local==r+1;
            for(int i=r==0?0:service.meshEnds[0];i<service.meshEnds[r];i++) if(service.displayMeshes[i].enabled!=present) return;
            for(int i=r==0?0:service.canvasEnds[0];i<service.canvasEnds[r];i++) if(service.displayCanvases[i].enabled!=present) return;
            for(int i=r==0?0:service.hitEnds[0];i<service.hitEnds[r];i++) if(service.displayHits[i].enabled!=present) return;
            int count=service.roomSurfaces.Length/2;
            for(int i=r*count;i<(r+1)*count;i++) if((service.roomSurfaces[i].GetFloat("_OpenInside")>.5f)!=enabled) return;
        }
        if(stage==3 && (service.videoLabels[0].text!=(host ? "オフ" : "オン") || (host && service.noticesPlayed<1))) return;
        for(int k=0;k<3;k++)
        {
            bool visible=k==local && !(host && stage>=3 && k==1);
            var screen=(MeshRenderer)service.videos[k].GetProgramVariable("picture");
            var speaker=(AudioSource)service.videos[k].GetProgramVariable("speaker");
            if(screen.enabled!=visible || speaker.mute==visible) return;
        }
        bool block=local!=remote;
        float gotFar=other.GetVoiceDistanceFar(), gotNear=other.GetVoiceDistanceNear(), gotGain=other.GetVoiceGain(), gotRadius=other.GetVoiceVolumetricRadius();
        if(Mathf.Abs(gotFar-(block?0:far))>.02f || Mathf.Abs(gotNear-(block?0:near))>.02f ||
           Mathf.Abs(gotGain-(block?0:gain))>.05f || Mathf.Abs(gotRadius-(block?0:radius))>.02f) return;
        float distance=Vector3.Distance(Networking.LocalPlayer.GetPosition(),other.GetPosition());
        if(stage==2 && distance>1.2f) return;
        int id=Networking.LocalPlayer.playerId; ackAt=now+2;
        Debug.LogError("[豊洲テント二人] 端末 "+id+" 段階 "+stage+" 自室 "+local+" 相手室 "+observed+" 間隔 "+distance+
            " 遠 "+gotFar+" 近 "+gotNear+" 半径 "+gotRadius+" 増幅 "+gotGain+" 入退室音 "+service.noticesPlayed+
            " 室内透過 "+service.fabric[0].GetFloat("_OpenInside")+"/"+service.fabric[1].GetFloat("_OpenInside")+
            " 全面鏡 "+service.mirrors[0].activeSelf+"/"+service.mirrors[1].activeSelf+
            " 案内盤 "+service.displayCanvases[0].enabled+"/"+service.displayCanvases[service.canvasEnds[0]].enabled);
        if(host) Confirm(stage,id);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Confirm),stage,id);
    }

    // ----------------------------------------

    /// <summary>
    /// 施錠試験で人を動かす段階だけ、本人の足元を入口の内外へ移します。
    /// 引数 host（bool）は最初の参加者かどうかです。返り値はvoidです。
    /// </summary>
    private void MoveForLock(bool host)
    {
        int room=0; float depth=1.8f;
        if(stage==7) room=1;
        else if(stage==9 && !host) { room=1; depth=-1.8f; }
        else if(stage==12 && !host) room=2;
        else if(stage==16 && !host) { room=2; depth=-1.8f; }
        else if(stage==17 && host) { room=1; depth=-1.8f; }
        else if(stage==18 && !host) room=1;
        if(room!=0) Networking.LocalPlayer.TeleportTo(Spot(room,depth,host ? -.45f : .45f),service.rooms[room-1].transform.rotation);
    }

    /// <summary>
    /// 検査段階における足元の所属を求めます。引数 host（bool）は最初の端末かどうかです。返り値（int）は室番号で屋外は0です。
    /// </summary>
    private int LockRoom(bool host)
    {
        if(stage<=8) return 1;
        if(host) return stage<=16 ? 1 : 0;
        if(stage>=12 && stage<=15) return 2;
        return stage>=18 ? 1 : 0;
    }

    /// <summary>
    /// 両端末の施錠、押せる側、実際の入口の当たり判定、拒否後の足元、所有者を照合します。
    /// 引数 host（bool）は最初の参加者、now（float）は実時間です。返り値はvoidです。
    /// </summary>
    private void CheckLock(bool host,float now)
    {
        int local=LockRoom(host), remote=LockRoom(!host);
        int actualRemote=service.RoomAt(other.GetPosition());
        if(now>=lastDiagnostic)
        {
            lastDiagnostic=now+8;
            Debug.LogError("[豊洲テント二人] 鍵照合中 段階 "+stage+" 室 "+service.LocalRoom+"/"+actualRemote+
                " 鍵 "+service.IsLocked(1)+"/"+service.IsLocked(2)+" 操作済 "+switched);
        }
        if(now-phaseAt<.85f || now<ackAt) return;
        if(!switched && service.LocalRoom==local)
        {
            if((stage==8 && !host) || (stage==10 && !host) || stage==13 || (stage==14 && host))
                service.ToggleLock();
            if(stage==11 && !host)
                Networking.LocalPlayer.TeleportTo(Spot(1,2.3f,.25f),service.rooms[0].transform.rotation);
            if(stage==15 && Networking.LocalPlayer.playerId==transferPlayer)
                Networking.SetOwner(Networking.LocalPlayer,service.gameObject);
            if(stage==19 && !host)
            {
                if(!Networking.IsOwner(service.gameObject)) { Networking.SetOwner(Networking.LocalPlayer,service.gameObject); return; }
                service.ToggleLock();
            }
            switched=true;
        }
        if(!switched || now-phaseAt<2.3f || service.LocalRoom!=local || actualRemote!=remote) return;
        bool first=(stage>=8 && stage<=12) || (stage>=14 && stage<=16) || stage==19;
        bool second=stage>=13 && stage<=15;
        if(service.IsLocked(1)!=first || service.IsLocked(2)!=second) return;
        for(int i=0;i<2;i++)
        {
            bool closed=(i==0 ? first : second) && local!=i+1;
            var gate=service.lockGates[i];
            bool solid=gate.enabled && gate.gameObject.activeInHierarchy;
            if(solid!=closed || service.lockLabels[i].text!=((i==0 ? first : second) ? "施錠中" : "解錠中") ||
                service.lockLabels[i].GetComponentInParent<Canvas>().enabled!=(local==i+1)) return;
            Vector3 entrance=service.rooms[i].transform.forward;
            var center=gate.transform.TransformPoint(gate.center);
            var hits=Physics.RaycastAll(center-entrance*2f,entrance,4f,~0,QueryTriggerInteraction.Ignore);
            bool struck=false;
            for(int k=0;k<hits.Length;k++) if(hits[k].collider==gate) struck=true;
            if(struck!=closed) return;
            int count=(local==i+1 ? 1 : 0)+(remote==i+1 ? 1 : 0);
            if(service.totals[i].text!=count.ToString()+"人") return;
        }
        Vector3 position=Networking.LocalPlayer.GetPosition();
        float exitError=0;
        if(stage==11 && !host)
        {
            Vector3 exit=service.lockExits[0].position;
            exitError=Vector2.Distance(new Vector2(position.x,position.z),new Vector2(exit.x,exit.z));
            if(exitError>.75f) return;
        }
        int owner=Networking.GetOwner(service.gameObject).playerId;
        if(stage==15 && owner!=transferPlayer) return;
        if(stage==19 && owner!=(host ? other.playerId : Networking.LocalPlayer.playerId)) return;
        int id=Networking.LocalPlayer.playerId;
        ackAt=now+2;
        Debug.LogError("[豊洲テント二人] 施錠通過 端末 "+id+" 段階 "+stage+" 自室 "+local+" 相手室 "+actualRemote+
            " 鍵 "+first+"/"+second+" 入口衝突 "+service.lockGates[0].enabled+"/"+service.lockGates[1].enabled+
            " 拒否退避誤差 "+exitError+" 同期所有 "+owner);
        if(host) Confirm(stage,id);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Confirm),stage,id);
    }

    /// <summary>
    /// 二人の合格後、施錠中の参加者を外部で実際に終了した場合だけ、残った端末で所有権移譲と再入室まで調べます。
    /// 引数 host（bool）は最初の参加者、now（float）は実時間です。返り値はvoidです。
    /// </summary>
    private void CheckDeparture(bool host,float now)
    {
        if(!reportedLock)
        {
            reportedLock=true;
            Debug.LogError("[豊洲テント二人] 合格 端末 "+Networking.LocalPlayer.playerId+" 切断追試役 "+(host ? "残存" : "退室"));
        }
        if(!host) { finished=true; return; }
        if(VRCPlayerApi.GetPlayerCount()!=1) return;
        if(departedAt==0) departedAt=now;
        if(now-departedAt>20f)
        {
            finished=true; Debug.LogError("[豊洲テント二人] 切断追試未完了 鍵 "+service.IsLocked(1)+" 室 "+service.LocalRoom);
            return;
        }
        if(!Networking.IsOwner(service.gameObject) || service.IsLocked(1)) return;
        if(!departedProbe)
        {
            departedProbe=true;
            Networking.LocalPlayer.TeleportTo(Spot(1,1.7f,0),service.rooms[0].transform.rotation);
            return;
        }
        if(service.LocalRoom!=1 || service.lockGates[0].enabled || service.totals[0].text!="1人") return;
        finished=true;
        Debug.LogError("[豊洲テント二人] 所有者切断後の自動解錠・所有権引継ぎ・残存者の入室 合格　切断検知後 "+(now-departedAt)+"秒");
    }

    // ----------------------------------------

    /// <summary>
    /// 異なる二人の実測が一致した段階を確定します。
    /// 引数 observed（int）は段階、id（int）は参加者です。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:4)]
    public void Confirm(int observed,int id)
    {
        if(!Networking.IsOwner(gameObject) || observed!=stage || firstId==id) return;
        if(firstId<0) {firstId=id; return;}
        if(stage==14)
        {
            int self=Networking.LocalPlayer.playerId;
            transferPlayer=Networking.GetOwner(service.gameObject).playerId==self ? other.playerId : self;
        }
        Advance(stage+1);
    }

    /// <summary>
    /// 両端末に次の移動手順を送ります。引数 number（int）は段階です。返り値はvoidです。
    /// </summary>
    private void Advance(int number) {firstId=-1; stage=number; RequestSerialization();}
}

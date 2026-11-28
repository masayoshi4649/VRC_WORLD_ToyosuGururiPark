using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

/// <summary>二つの談話室の声、参加者名簿、入退室通知、鏡と動画を各端末で管理します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuTentRooms : UdonSharpBehaviour
{
    public BoxCollider[] rooms;
    public BoxCollider[] lockGates;
    public Transform[] lockExits;
    public GameObject[] lockSigns;
    public Text[] lockLabels;
    [UdonSynced] private int[] lockVersions=new int[2];
    [UdonSynced] private int[] allowedOne=new int[0],allowedTwo=new int[0];
    private int[] forfeited=new int[]{-1,-1};
    private bool[] leavingGate=new bool[2];
    private int lastAccess;
    private bool lockReceived,lockResend;
    private float lockReviewAt,lockRetryAt;
    private int pendingRoom,pendingVersion;
    private bool pendingLock;
    private float pendingUntil,pendingSend;
    public UdonBehaviour[] videos;
    public GameObject[] mirrors;
    public Material[] fabric;
    public Material[] roomSurfaces;
    public Renderer[] displayMeshes;
    public Canvas[] displayCanvases;
    public Collider[] displayHits;
    public int[] meshEnds, canvasEnds, hitEnds;
    public AudioSource[] bells;
    public AudioClip enterBell, leaveBell;
    public Text[] totals, names, pageNumbers, notices, mirrorLabels, videoLabels, bellLabels, fabricLabels;
    public Button[] previous, next;
    [System.NonSerialized] public int LocalRoom;
    private const int Slots=80, PerPage=8;
    private VRCPlayerApi[] people=new VRCPlayerApi[Slots];
    private int[] ids=new int[Slots], audibleRoom=new int[Slots], listedRoom=new int[Slots];
    private string[] labels=new string[Slots];
    private bool[] muted=new bool[Slots];
    private float[] originalFar=new float[Slots], originalNear=new float[Slots], originalRadius=new float[Slots], originalGain=new float[Slots];
    private float[] changedAt=new float[Slots];
    private int[] pages=new int[2], counts=new int[2];
    private bool[] mirrorOn=new bool[2], videoOn=new bool[]{true,true}, bellOn=new bool[]{true,true};
    private bool[] openInside=new bool[2];
    private float[] noticeUntil=new float[2];
    private float scanAt, quietUntil;
    private bool active, dirty, networkReady;
    [System.NonSerialized] public int noticesPlayed;

    /// <summary>
    /// この端末で既存の参加者を静かに登録し、名簿と視聴先を準備します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Start()
    {
        active=true;
        quietUntil=Time.realtimeSinceStartup+1.2f;
        var initial=new VRCPlayerApi[Slots];
        VRCPlayerApi.GetPlayers(initial);
        for(int i=0;i<initial.Length;i++) if(Utilities.IsValid(initial[i])) Track(initial[i]);
        // 最初の所有者は自分宛の受信を経ない。確定済みの状態を所有権を譲った後も覚えておく。
        if(Networking.IsOwner(gameObject) && (VRCPlayerApi.GetPlayerCount()<=1 || Networking.IsNetworkSettled))
            lockReceived=true;
        SampleNow();
        ApplyLocal();
        Redraw();
        if(lockReceived && Networking.IsOwner(gameObject)) RequestSerialization();
    }

    // ----------------------------------------

    /// <summary>
    /// ワールド座標を各テントの回転した室内箱で判定します。
    /// 引数 position（Vector3）は足元です。返り値（int）は屋外0・室1・室2です。
    /// </summary>
    public int RoomAt(Vector3 position)
    {
        for(int r=0;r<rooms.Length;r++)
        {
            BoxCollider box=rooms[r];
            Vector3 p=box.transform.InverseTransformPoint(position)-box.center;
            Vector3 h=box.size*.5f;
            if(Mathf.Abs(p.x)<=h.x && p.y>=-h.y-.065f && p.y<=h.y && Mathf.Abs(p.z)<=h.z) return r+1;
        }
        return 0;
    }

    /// <summary>
    /// プレイヤーの再利用されうる番号を、在室中の固定スロットに対応させます。
    /// 引数 player（VRCPlayerApi）は参加者です。返り値はvoidです。
    /// </summary>
    private void Track(VRCPlayerApi player)
    {
        if(!Utilities.IsValid(player)) return;
        int free=-1, id=player.playerId;
        for(int i=0;i<Slots;i++)
        {
            if(ids[i]==id && people[i]==player) return;
            if(free<0 && ids[i]==0) free=i;
        }
        if(free<0) return;
        ids[free]=id; people[free]=player; labels[free]=player.displayName;
        int r=RoomAt(player.GetPosition());
        audibleRoom[free]=listedRoom[free]=r;
        changedAt[free]=Time.realtimeSinceStartup;
        dirty=true;
    }

    /// <summary>
    /// 新規参加者の設定を登録します。引数 player（VRCPlayerApi）は参加者です。返り値はvoidです。
    /// </summary>
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        if(!active) return;
        Track(player); SampleNow();
        if(lockReceived && Networking.IsOwner(gameObject)) RequestSerialization();
    }

    /// <summary>
    /// 退出した人を以前の部屋の名簿から取り除きます。
    /// 引数 player（VRCPlayerApi）は離脱者です。返り値はvoidです。
    /// </summary>
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        if(!active) return;
        for(int i=0;i<Slots;i++) if(ids[i]!=0 && (people[i]==player || !Utilities.IsValid(people[i]))) Forget(i);
    }

    /// <summary>
    /// 名簿更新と退室通知を一度行い、音声設定記録を解放します。
    /// 引数 i（int）は離脱者のスロットです。返り値はvoidです。
    /// </summary>
    private void Forget(int i)
    {
        if(Networking.IsOwner(gameObject))
        {
            RemoveGuest(1,ids[i]);RemoveGuest(2,ids[i]);
        }
        Notice(listedRoom[i],labels[i],false);
        ids[i]=0; people[i]=null; labels[i]=""; muted[i]=false;
        listedRoom[i]=audibleRoom[i]=0; dirty=true;
    }

    // ----------------------------------------

    /// <summary>
    /// 毎フレーム自分の入退室を検出し、遠隔位置と通知表示を更新します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if(!active || !Utilities.IsValid(Networking.LocalPlayer)) return;
        float now=Time.realtimeSinceStartup;
        if(!networkReady && Networking.IsNetworkSettled) {networkReady=true; quietUntil=now+1.5f;}
        if(!lockReceived && networkReady && Networking.IsOwner(gameObject))
        {
            lockReceived=true;RequestSerialization();
        }
        if(RoomAt(Networking.LocalPlayer.GetPosition())!=LocalRoom || AccessRoomAt(Networking.LocalPlayer.GetPosition())!=lastAccess || now>=scanAt) SampleNow();
        if(pendingRoom!=0 && now>=pendingSend) SendLockIntent();
        if(lockResend && now>=lockRetryAt && Networking.IsOwner(gameObject)){lockResend=false;RequestSerialization();}
        if(now>=lockReviewAt && Networking.IsOwner(gameObject) && Networking.IsNetworkSettled)
        {
            lockReviewAt=now+.5f;ReviewGuests(1,now);ReviewGuests(2,now);
        }
        if(dirty) Redraw();
        for(int i=0;i<2;i++)
            if(noticeUntil[i]>0 && now>=noticeUntil[i]) {noticeUntil[i]=0; notices[i].text="";}
    }

    /// <summary>
    /// 境界トリガーと定期照合の両方から、音声を先に切り替えて名簿だけ短く安定を待ちます。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void SampleNow()
    {
        if(!active || !Utilities.IsValid(Networking.LocalPlayer)) return;
        float now=Time.realtimeSinceStartup; scanAt=now+.08f;
        var feet=Networking.LocalPlayer.GetPosition();
        int access=AccessRoomAt(feet);
        bool admitted=CheckLocalAccess(access,feet);
        int local=admitted ? RoomAt(feet) : 0;
        if(local!=LocalRoom) {LocalRoom=local; ApplyLocal();}
        for(int i=0;i<Slots;i++)
        {
            if(ids[i]==0) continue;
            var p=people[i];
            if(!Utilities.IsValid(p)) {Forget(i);continue;}
            int r=p.isLocal ? local : RoomAt(p.GetPosition());
            if(r>0 && IsLocked(r) && !HasGuest(r,ids[i])) r=0;
            if(!p.isLocal) SetMute(i,p,r!=local);
            if(r!=audibleRoom[i]) {audibleRoom[i]=r; changedAt[i]=now;}
            if(listedRoom[i]!=r && now-changedAt[i]>=.28f)
            {
                if(!p.isLocal) {Notice(listedRoom[i],labels[i],false); Notice(r,labels[i],true);}
                listedRoom[i]=r; dirty=true;
            }
        }
    }

    /// <summary>
    /// 別室の相手の実設定を退避し、到達距離をゼロにします。同室に戻れば全て復元します。
    /// 引数 i（int）はスロット、p（VRCPlayerApi）は相手、block（bool）は遮断する指定。返り値はvoidです。
    /// </summary>
    private void SetMute(int i,VRCPlayerApi p,bool block)
    {
        if(muted[i]==block) return;
        if(block)
        {
            originalFar[i]=p.GetVoiceDistanceFar();
            originalNear[i]=p.GetVoiceDistanceNear();
            originalRadius[i]=p.GetVoiceVolumetricRadius();
            originalGain[i]=p.GetVoiceGain();
            p.SetVoiceVolumetricRadius(0); p.SetVoiceDistanceNear(0); p.SetVoiceDistanceFar(0); p.SetVoiceGain(0);
        }
        else
        {
            p.SetVoiceDistanceFar(originalFar[i]); p.SetVoiceDistanceNear(originalNear[i]);
            p.SetVoiceVolumetricRadius(originalRadius[i]); p.SetVoiceGain(originalGain[i]);
        }
        muted[i]=block;
    }

    // ----------------------------------------

    /// <summary>
    /// 本人がいる室でのみ、入退室した人の名前を表示し音を鳴らします。
    /// 引数 room（int）は対象室、who（string）は名前、entered（bool）は入室かどうか。返り値はvoidです。
    /// </summary>
    private void Notice(int room,string who,bool entered)
    {
        if(!networkReady || room<=0 || room!=LocalRoom || Time.realtimeSinceStartup<quietUntil) return;
        int r=room-1;
        notices[r].text=who+(entered ? " さんが入室しました" : " さんが退室しました");
        noticeUntil[r]=Time.realtimeSinceStartup+5;
        if(bellOn[r]) {bells[r].PlayOneShot(entered ? enterBell : leaveBell); noticesPlayed++;}
    }

    /// <summary>
    /// 自分の室と個別の設定を、各上映装置・鏡・表示に反映します。引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplyLocal()
    {
        for(int r=0;r<2;r++)
        {
            mirrors[r].SetActive(LocalRoom==r+1 && mirrorOn[r]);
            DisplayRoom(r,LocalRoom==r+1,LocalRoom==r+1 && openInside[r]);
            if(LocalRoom!=r+1) {bells[r].Stop(); notices[r].text=""; noticeUntil[r]=0;}
            mirrorLabels[r].text=mirrorOn[r] ? "オン" : "オフ";
            videoLabels[r].text=videoOn[r] ? "オン" : "オフ";
            bellLabels[r].text=bellOn[r] ? "オン" : "オフ";
            fabricLabels[r].text=openInside[r] ? "透過" : "不透過";
        }
        for(int k=0;k<videos.Length;k++)
        {
            videos[k].SetProgramVariable("localRoom",LocalRoom);
            videos[k].SetProgramVariable("videoEnabled",k==0 || videoOn[k-1]);
            videos[k].SendCustomEvent("RefreshGate");
        }
    }

    /// <summary>
    /// この端末で入室している部屋だけの掲示物と操作面を有効にし、室内側の帆布・骨組み・入口床を整えます。
    /// 引数 r（int）は室番号0・1、inside（bool）は本人が室内か、clear（bool）は室内透過です。返り値はvoidです。
    /// </summary>
    public void DisplayRoom(int r,bool inside,bool clear)
    {
        int count=roomSurfaces.Length/2;
        for(int i=r*count;i<(r+1)*count;i++) roomSurfaces[i].SetFloat("_OpenInside",inside && clear ? 1f : 0f);
        for(int i=r==0 ? 0 : meshEnds[0];i<meshEnds[r];i++) displayMeshes[i].enabled=inside;
        for(int i=r==0 ? 0 : canvasEnds[0];i<canvasEnds[r];i++) displayCanvases[i].enabled=inside;
        for(int i=r==0 ? 0 : hitEnds[0];i<hitEnds[r];i++) displayHits[i].enabled=inside;
    }

    /// <summary>
    /// 両方の部屋の人数、現在のページに入る八人の名前、ページ送りを描画します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Redraw()
    {
        dirty=false;
        for(int r=0;r<2;r++)
        {
            int count=0;
            for(int i=0;i<Slots;i++) if(ids[i]!=0 && listedRoom[i]==r+1) count++;
            counts[r]=count;
            int maxPage=Mathf.Max(0,(count-1)/PerPage);
            pages[r]=Mathf.Clamp(pages[r],0,maxPage);
            int start=PerPage*pages[r], seen=0, shown=0;
            for(int i=0;i<Slots;i++)
            {
                if(ids[i]==0 || listedRoom[i]!=r+1) continue;
                if(seen>=start && shown<PerPage) {names[r*PerPage+shown].text=labels[i]; shown++;}
                seen++;
            }
            for(int i=shown;i<PerPage;i++) names[r*PerPage+i].text="";
            if(count==0) names[r*PerPage].text="現在、在室者はいません";
            totals[r].text=count.ToString()+"人";
            pageNumbers[r].text=(pages[r]+1).ToString()+" / "+(maxPage+1).ToString();
            previous[r].interactable=pages[r]>0; next[r].interactable=pages[r]<maxPage;
        }
    }

    /// <summary>
    /// 着席中の部屋の設定・名簿ページを操作します。
    /// 引数 action（int）は鏡1、動画2、チャイム3、前頁4、次頁5、室内透過6です。返り値はvoidです。
    /// </summary>
    private void Change(int action)
    {
        if(LocalRoom<=0) return;
        int r=LocalRoom-1;
        if(action==1) mirrorOn[r]=!mirrorOn[r];
        if(action==2) videoOn[r]=!videoOn[r];
        if(action==3) bellOn[r]=!bellOn[r];
        if(action==4) pages[r]--;
        if(action==5) pages[r]++;
        if(action==6) openInside[r]=!openInside[r];
        if(action==4 || action==5) Redraw(); else ApplyLocal();
    }

    /// <summary>
    /// 手元の鏡の表示を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleMirror() {Change(1);}
    /// <summary>
    /// 手元の上映の表示と音を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleVideo() {Change(2);}
    /// <summary>
    /// 手元の入退室音を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleBell() {Change(3);}
    /// <summary>
    /// 自分の端末でこの室の天井と側幕の透過・不透過を切り替えます。引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleFabric() {Change(6);}
    /// <summary>
    /// ひとつ前の名簿を開きます。引数はありません。返り値はvoidです。
    /// </summary>
    public void PreviousPage() {Change(4);}
    /// <summary>
    /// 次の名簿を開きます。引数はありません。返り値はvoidです。
    /// </summary>
    public void NextPage() {Change(5);}

    // ----------------------------------------

    /// <summary>
    /// 指定室の施錠状態を調べます。引数 room（int）は室１・２です。返り値（bool）は施錠中なら真です。
    /// </summary>
    public bool IsLocked(int room){return room==1 ? allowedOne.Length>0 : room==2 && allowedTwo.Length>0;}

    // ----------------------------------------

    /// <summary>
    /// 地図からの転移時に、施錠状態の受信を終えた部屋へ入れるか確認します。
    /// 引数はテントの部屋番号（int）、返り値は室内へ着地できるか（bool）です。
    /// </summary>
    public bool AllowsMapArrival(int room)
    {
        return active && lockReceived && (room == 1 || room == 2) && !IsLocked(room);
    }

    /// <summary>
    /// 指定室を施錠したときに在室し、今も退出していない人を調べます。
    /// 引数 room・id（int）は室とプレイヤー番号です。返り値（bool）は滞在を継続できるとき真です。
    /// </summary>
    private bool HasGuest(int room,int id)
    {
        int[] guests=room==1 ? allowedOne : allowedTwo;
        for(int i=0;i<guests.Length;i++)if(guests[i]==id)return true;
        return false;
    }

    /// <summary>
    /// 床から切妻の屋根下まで、室内への移動を判定します。
    /// 引数 feet（Vector3）は足元です。返り値（int）は部屋番号、外側なら０です。
    /// </summary>
    private int AccessRoomAt(Vector3 feet)
    {
        int room=RoomAt(feet);
        if(room!=0)return room;
        for(int r=0;r<2;r++)
        {
            var box=rooms[r];var p=box.transform.InverseTransformPoint(feet)-box.center;
            var half=box.size*.5f;
            float roof=3.16f+1.19f*(1f-Mathf.Abs(p.z)/4f);
            float floor=p.y+1.48f;
            if(Mathf.Abs(p.x)<=half.x && Mathf.Abs(p.z)<=half.z && floor>=0 && floor<roof-.035f)return r+1;
        }
        return 0;
    }

    /// <summary>
    /// 在室者だけが、今いる部屋の鍵を変更できます。引数はありません。返り値はありません（void）。
    /// </summary>
    public void ToggleLock()
    {
        if(NetworkCalling.InNetworkCall || !active || !Utilities.IsValid(Networking.LocalPlayer))return;
        int room=RoomAt(Networking.LocalPlayer.GetPosition());
        if(room<=0 || room!=LocalRoom || pendingRoom!=0 || !lockReceived)return;
        if(IsLocked(room) && (!HasGuest(room,Networking.LocalPlayer.playerId) || forfeited[room-1]==lockVersions[room-1]))return;
        pendingRoom=room;pendingVersion=lockVersions[room-1];pendingLock=!IsLocked(room);
        pendingUntil=Time.realtimeSinceStartup+3.2f;SendLockIntent();
    }

    /// <summary>
    /// 位置の配信が僅かに遅れても操作が届くよう、同じ世代・希望状態だけを短時間再送します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void SendLockIntent()
    {
        int r=pendingRoom;
        if(r<=0)return;
        float now=Time.realtimeSinceStartup;
        if(now>pendingUntil || RoomAt(Networking.LocalPlayer.GetPosition())!=r || lockVersions[r-1]!=pendingVersion)
        {pendingRoom=0;return;}
        pendingSend=now+.65f;
        if(Networking.IsOwner(gameObject)) ApplyLockIntent(r,pendingVersion,pendingLock,Networking.LocalPlayer);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(RequestRoomLock),r,pendingVersion,pendingLock);
    }

    /// <summary>
    /// 所有者がSDKから実際の送信者を取得して操作を検証します。
    /// 引数 room・version（int）は室と操作前の世代、desired（bool）は施錠希望です。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:10)]
    public void RequestRoomLock(int room,int version,bool desired)
    {
        if(Networking.IsOwner(gameObject))ApplyLockIntent(room,version,desired,NetworkCalling.CallingPlayer);
    }

    /// <summary>
    /// 所有者視点で操作した人の現在地を確かめ、施錠時の在室者だけを記録します。
    /// 引数 room・version（int）は室と世代、desired（bool）は施錠、who（VRCPlayerApi）は操作した人です。返り値はありません。
    /// </summary>
    private void ApplyLockIntent(int room,int version,bool desired,VRCPlayerApi who)
    {
        if(!lockReceived || room<1 || room>2 || !Utilities.IsValid(who) || lockVersions[room-1]!=version || IsLocked(room)==desired ||
            RoomAt(who.GetPosition())!=room || (!desired && !HasGuest(room,who.playerId))) return;
        int[] list=new int[0];
        if(desired)
        {
            var present=new VRCPlayerApi[Slots];VRCPlayerApi.GetPlayers(present);
            var collected=new int[Slots];int count=0;
            for(int i=0;i<present.Length;i++)
            {
                var p=present[i];
                if(Utilities.IsValid(p) && AccessRoomAt(p.GetPosition())==room)collected[count++]=p.playerId;
            }
            if(count==0)return;
            list=new int[count];for(int i=0;i<count;i++)list[i]=collected[i];
        }
        if(room==1)allowedOne=list;else allowedTwo=list;
        lockVersions[room-1]++;lockReviewAt=Time.realtimeSinceStartup+1.7f;
        pendingRoom=0;RequestSerialization();SampleNow();
    }

    // ----------------------------------------

    /// <summary>
    /// 屋外側の入口を物理的に塞ぎ、室外からのテレポートは遮音・名簿への反映前に園路へ戻します。
    /// 引数 room（int）は現在の占有室、feet（Vector3）はローカルの足元。返り値（bool）は入室可能なら真です。
    /// </summary>
    private bool CheckLocalAccess(int room,Vector3 feet)
    {
        int localId=Networking.LocalPlayer.playerId;
        bool known=lockReceived;
        if(lastAccess>0 && lastAccess!=room && IsLocked(lastAccess) && HasGuest(lastAccess,localId))
            ReportExit(lastAccess);
        bool admit=true;
        for(int r=0;r<2;r++)
        {
            int num=r+1;bool locked=IsLocked(num);
            if(known && locked && room!=num && HasGuest(num,localId) && forfeited[r]!=lockVersions[r])
                ReportExit(num);
            bool barred=!known || (locked && (!HasGuest(num,localId) || forfeited[r]==lockVersions[r]));
            if(lockGates!=null && lockGates.Length>r && lockGates[r])
            {
                var gate=lockGates[r];
                if(leavingGate[r])
                {
                    var p=gate.transform.InverseTransformPoint(feet)-gate.center;
                    if(!locked || Mathf.Abs(p.z)>gate.size.z*.5f+.82f || Mathf.Abs(p.x)>gate.size.x*.5f+.72f ||
                        Mathf.Abs(p.y)>gate.size.y*.5f+1f)leavingGate[r]=false;
                }
                gate.enabled=barred && !leavingGate[r];
                if(lockSigns!=null && lockSigns.Length>r && lockSigns[r] && lockSigns[r].activeSelf!=locked)
                    lockSigns[r].SetActive(locked);
                if(lockLabels!=null && lockLabels.Length>r && lockLabels[r])
                {
                    string label=locked ? "施錠中" : "解錠中";
                    if(lockLabels[r].text!=label)lockLabels[r].text=label;
                }
            }
            if(room!=num || !barred)continue;
            admit=false;var exit=lockExits[r];
            Networking.LocalPlayer.SetVelocity(Vector3.zero);
            Networking.LocalPlayer.TeleportTo(exit.position,exit.rotation);
        }
        lastAccess=admit ? room : 0;
        return admit;
    }

    /// <summary>
    /// 自分が一度外へ出た世代を端末に記録し、同じ鍵では戻れないよう所有者にも伝えます。
    /// 引数 room（int）は出た部屋です。返り値はありません（void）。
    /// </summary>
    private void ReportExit(int room)
    {
        int r=room-1;if(forfeited[r]==lockVersions[r])return;
        forfeited[r]=lockVersions[r];leavingGate[r]=true;
        if(Networking.IsOwner(gameObject))RemoveGuest(room,Networking.LocalPlayer.playerId);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(ReportRoomDeparture),room,lockVersions[r]);
    }

    /// <summary>
    /// 自分自身の在室資格だけを当該世代から削除します。
    /// 引数 room・version（int）は室と世代。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:12)]
    public void ReportRoomDeparture(int room,int version)
    {
        var who=NetworkCalling.CallingPlayer;
        if(Networking.IsOwner(gameObject) && room>=1 && room<=2 && version==lockVersions[room-1] && Utilities.IsValid(who))
            RemoveGuest(room,who.playerId);
    }

    /// <summary>
    /// 一人を施錠時の名簿から除き、最後の一人なら自動で開錠します。
    /// 引数 room・id（int）は室と退出者。返り値はありません（void）。
    /// </summary>
    private void RemoveGuest(int room,int id)
    {
        var old=room==1 ? allowedOne : allowedTwo;
        if(!HasGuest(room,id))return;
        var remaining=new int[old.Length-1];int at=0;
        for(int i=0;i<old.Length;i++)if(old[i]!=id)remaining[at++]=old[i];
        if(room==1)allowedOne=remaining;else allowedTwo=remaining;
        if(remaining.Length==0)lockVersions[room-1]++;
        RequestSerialization();
    }

    /// <summary>
    /// 切断・所有者交代・遅れた移動通知に備えて、登録者の実位置を所有者が再確認します。
    /// 引数 room（int）は室、now（float）はローカルの時刻。返り値はありません（void）。
    /// </summary>
    private void ReviewGuests(int room,float now)
    {
        var members=room==1 ? allowedOne : allowedTwo;
        for(int j=0;j<members.Length;j++)
        {
            int id=members[j];var p=VRCPlayerApi.GetPlayerById(id);
            if(!Utilities.IsValid(p)){RemoveGuest(room,id);continue;}
            if(AccessRoomAt(p.GetPosition())==room)continue;
            for(int i=0;i<Slots;i++)
                if(ids[i]==id && audibleRoom[i]!=room && now-changedAt[i]>1.45f){RemoveGuest(room,id);break;}
        }
    }

    /// <summary>
    /// 途中参加・状態変更の受信時に現在の位置と照合します。引数はありません。返り値はありません（void）。
    /// </summary>
    public override void OnDeserialization(){lockReceived=true;if(active)SampleNow();}

    /// <summary>
    /// 所有権を引き継いだ端末は既存の在室者を保持し、位置更新後に空室だけを解錠します。
    /// 引数 owner（VRCPlayerApi）は新しい所有者です。返り値はありません（void）。
    /// </summary>
    public override void OnOwnershipTransferred(VRCPlayerApi owner)
    {
        if(!Utilities.IsValid(owner) || !owner.isLocal)return;
        lockReviewAt=Time.realtimeSinceStartup+2.2f;
        if(lockReceived)RequestSerialization();
    }

    /// <summary>
    /// 混雑で同期送信が失敗した場合は現在の在室者と施錠状態を再送します。
    /// 引数 result（SerializationResult）は送信結果。返り値はありません（void）。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        lockResend=!result.success;lockRetryAt=Time.realtimeSinceStartup+.7f;
    }
}

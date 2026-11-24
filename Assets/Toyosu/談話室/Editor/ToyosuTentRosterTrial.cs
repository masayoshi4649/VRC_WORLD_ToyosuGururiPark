using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UdonSharpEditor;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;
using Object=UnityEngine.Object;

/// <summary>ClientSimで64人の名簿・参加・離脱・入退室通知と室外への遮音を検証します。</summary>
internal static class ToyosuTentRosterTrial
{
    const string Key="豊洲.談話室名簿検査";
    static UdonBehaviour service;
    static int step, bells, lastFrame;
    static double deadline, after;
    static VRCPlayerApi peer;
    static string departing;

    /// <summary>
    /// 保存済みの本番シーンを編集せずClientSimに入ります。引数はありません。返り値はvoidです。
    /// </summary>
    public static void Run()
    {
        if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene("Assets/Toyosu/豊洲ぐるり公園.unity",OpenSceneMode.Single);
        SessionState.SetBool(Key,true); Register(); EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// ドメインの再読み込み後に計測を再接続します。引数はありません。返り値はvoidです。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if(!SessionState.GetBool(Key,false)) return;
        step=0; service=null; lastFrame=-1; after=0; deadline=EditorApplication.timeSinceStartup+160;
        EditorApplication.update-=Tick; EditorApplication.update+=Tick;
    }

    /// <summary>
    /// 指定した実行中Udonの変数を読みます。引数 name（string）は変数名。返り値は指定型Tの値です。
    /// </summary>
    static T Read<T>(string name) {return (T)service.GetProgramVariable(name);}

    /// <summary>
    /// SDKから有効な参加者を取得します。引数はありません。返り値（VRCPlayerApi[]）は全参加者です。
    /// </summary>
    static VRCPlayerApi[] All() {return VRCPlayerApi.GetPlayers(new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]);}

    /// <summary>
    /// SDKのシミュレーション用参加者を室中央付近へ移動します。
    /// 引数 p（VRCPlayerApi）は人、room（int）は室番号です。返り値はvoidです。
    /// </summary>
    static void Place(VRCPlayerApi p,int room)
    {
        var box=Read<BoxCollider[]>("rooms")[room==0 ? 0 : room-1];
        Vector3 pos=box.transform.TransformPoint(box.center+new Vector3((p.playerId%7-3)*.13f,-box.size.y*.5f+.16f,room==0 ? -box.size.z*.5f-1.4f : .7f));
        var sim=p.GetClientSimPlayer();
        if(p.isLocal) p.TeleportTo(pos,Quaternion.identity);
        else if(sim.GetPlayerController()!=null) sim.GetPlayerController().Teleport(pos,Quaternion.identity,false);
        else sim.transform.position=pos;
    }

    /// <summary>
    /// 移動時間を待つ次の試験番号を設定します。引数 next（int）は段階、delay（float）は待機秒数です。返り値はvoidです。
    /// </summary>
    static void Advance(int next,float delay=.8f) {step=next;after=EditorApplication.timeSinceStartup+delay;}

    // ----------------------------------------

    /// <summary>
    /// 既に在室する人、全八ページ、実際の途中参加・離脱と室内だけの通知を検査します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    static void Tick()
    {
        try
        {
            if(EditorApplication.timeSinceStartup>deadline) throw new TimeoutException("談話室の名簿検査が段階 "+step+" で時間切れです。");
            if(!EditorApplication.isPlaying || !ClientSimMain.HasInstance() || !Networking.IsNetworkSettled ||
               !Utilities.IsValid(Networking.LocalPlayer) || lastFrame==Time.frameCount || EditorApplication.timeSinceStartup<after) return;
            lastFrame=Time.frameCount;
            if(!service)
            {
                var s=Object.FindObjectOfType<ToyosuTentRooms>();
                if(!s) throw new InvalidDataException("生成済みの談話室が見つかりません。");
                service=UdonSharpEditorUtility.GetBackingUdonBehaviour(s);
            }
            if(!service.HasDoneStart) return;
            if(step==0)
            {
                if(Read<int>("noticesPlayed")!=0) throw new InvalidDataException("初期登録だけでチャイムが鳴りました。");
                int current=VRCPlayerApi.GetPlayerCount();
                for(int i=current;i<64;i++) ClientSimMain.SpawnRemotePlayer("湾岸の来訪者"+(i+1).ToString("00"));
                Advance(1,2);
            }
            else if(step==1)
            {
                if(VRCPlayerApi.GetPlayerCount()!=64) return;
                foreach(var p in All()) if(!p.isLocal) Place(p,1);
                Advance(2,1.1f);
            }
            else if(step==2)
            {
                if(Read<Text[]>("totals")[0].text!="63人" || Read<int>("noticesPlayed")!=0)
                    throw new InvalidDataException("屋外から見た既存の在室者数・無音初期化が違います。 "+Read<Text[]>("totals")[0].text);
                Place(Networking.LocalPlayer,1); Advance(3);
            }
            else if(step==3)
            {
                if(Read<Text[]>("totals")[0].text!="64人" || Read<int>("noticesPlayed")!=0)
                    throw new InvalidDataException("64人への入室で既存の名簿が一斉通知されました。");
                var cloth=Read<Material[]>("fabric");
                var buttons=Read<Text[]>("fabricLabels");
                var glass=Read<GameObject[]>("mirrors");
                if(cloth[0]==cloth[1] || cloth[0].GetFloat("_OpenInside")!=0 || cloth[1].GetFloat("_OpenInside")!=0)
                    throw new InvalidDataException("室内は二室とも独立の不透過が初期設定です。");
                Read<Text[]>("mirrorLabels")[0].GetComponentInParent<Button>().onClick.Invoke();
                buttons[0].GetComponentInParent<Button>().onClick.Invoke();
                if(!glass[0].activeSelf || glass[1].activeSelf || cloth[0].GetFloat("_OpenInside")!=1 ||
                   cloth[1].GetFloat("_OpenInside")!=0 || buttons[0].text!="透過")
                    throw new InvalidDataException("全面鏡の前から室内の幕を透過に切り替えられません。");
                buttons[0].GetComponentInParent<Button>().onClick.Invoke();
                if(cloth[0].GetFloat("_OpenInside")!=0 || buttons[0].text!="不透過")
                    throw new InvalidDataException("鏡が表示された状態で室内の幕を不透過に戻せません。");
                Read<Text[]>("mirrorLabels")[0].GetComponentInParent<Button>().onClick.Invoke();
                var seen=new HashSet<string>();
                var next=Read<Button[]>("next")[0];
                for(int page=0;page<8;page++)
                {
                    var names=Read<Text[]>("names");
                    for(int row=0;row<8;row++) if(string.IsNullOrEmpty(names[row].text) || !seen.Add(names[row].text))
                        throw new InvalidDataException("名簿の表示名が空または重複しています。");
                    if(page<7) next.onClick.Invoke();
                }
                if(seen.Count!=64 || next.interactable || Read<Text[]>("pageNumbers")[0].text!="8 / 8")
                    throw new InvalidDataException("64人の最後のページを表示できません。");
                foreach(var p in All()) if(!p.isLocal) {peer=p;break;}
                departing=peer.displayName; bells=Read<int>("noticesPlayed");
                ClientSimMain.RemovePlayer(peer); Advance(4);
            }
            else if(step==4)
            {
                if(Read<Text[]>("totals")[0].text!="63人" || Read<int>("noticesPlayed")!=bells+1 || !Read<Text[]>("notices")[0].text.Contains(departing))
                    throw new InvalidDataException("ワールドを離れた人の名簿または退室音に差があります。");
                ClientSimMain.SpawnRemotePlayer("途中参加の来訪者"); Advance(5);
            }
            else if(step==5)
            {
                foreach(var p in All()) if(p.displayName=="途中参加の来訪者") {peer=p;break;}
                if(!Utilities.IsValid(peer) || peer.GetVoiceDistanceFar()>.01f || Read<int>("noticesPlayed")!=bells+1)
                    throw new InvalidDataException("屋外への途中参加者の遮音または通知に差があります。");
                Place(peer,1); Advance(6);
            }
            else if(step==6)
            {
                if(Read<Text[]>("totals")[0].text!="64人" || Read<int>("noticesPlayed")!=bells+2 ||
                   !Read<Text[]>("notices")[0].text.Contains("途中参加の来訪者") || peer.GetVoiceDistanceFar()<1)
                    throw new InvalidDataException("同室に来た途中参加者の声・入室音・名簿に差があります。");
                service.SendCustomEvent("ToggleBell"); Place(peer,2); Advance(7);
            }
            else if(step==7)
            {
                if(Read<Text[]>("totals")[0].text!="63人" || Read<Text[]>("totals")[1].text!="1人" ||
                   Read<int>("noticesPlayed")!=bells+2 || peer.GetVoiceDistanceFar()>.01f)
                    throw new InvalidDataException("別室への移動と自分のチャイム設定に差があります。");
                Debug.Log("談話室の64人・全8ページ、途中参加・離脱、室外との遮音、同室復帰、通知とチャイムの個別設定を確認しました。");
                PressLock(0);Advance(8);
            }
            else LockTrial();
        }
        catch(Exception e) {Debug.LogException(e); End(1);}
    }

    /// <summary>
    /// 室内の壁面ボタンから鍵を操作します。引数 index（int）は０または１です。返り値はありません（void）。
    /// </summary>
    static void PressLock(int index){Read<Text[]>("lockLabels")[index].GetComponentInParent<Button>().onClick.Invoke();}

    /// <summary>
    /// 室の状態表示・入口看板・実物理を両室独立で検査します。
    /// 引数 r（int）は室添字、locked・blocked（bool）は施錠と自分の通過可否です。返り値はありません（void）。
    /// </summary>
    static void Gate(int r,bool locked,bool blocked)
    {
        var gate=Read<BoxCollider[]>("lockGates")[r];
        var exit=Read<Transform[]>("lockExits")[r];
        var ray=new Ray(exit.position+Vector3.up*.86f,gate.transform.forward);
        Physics.SyncTransforms();
        if(gate.isTrigger || gate.enabled!=blocked || gate.Raycast(ray,out _,2.7f)!=blocked ||
            Read<Text[]>("lockLabels")[r].text!=(locked?"施錠中":"解錠中") || Read<GameObject[]>("lockSigns")[r].activeSelf!=locked)
            throw new InvalidDataException($"室{r+1}の施錠表示または入口の実コライダーに差があります。段階{step}。");
    }

    /// <summary>
    /// 室内の操作、自由退出、屋外操作拒否、再侵入、最後の退室・切断による自動解錠を実際の参加者で調べます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void LockTrial()
    {
        var local=Networking.LocalPlayer;
        if(step==8)
        {
            Gate(0,true,false);Gate(1,false,false);Place(local,0);Advance(9);
        }
        else if(step==9)
        {
            Gate(0,true,true);service.SendCustomEvent("ToggleLock");Place(local,1);Advance(10);
        }
        else if(step==10)
        {
            Gate(0,true,true);
            var landing=Read<Transform[]>("lockExits")[0].position;
            if(Read<int>("LocalRoom")!=0 || Vector3.ProjectOnPlane(local.GetPosition()-landing,Vector3.up).magnitude>.7f)
                throw new InvalidDataException("施錠後に一度出た人がテレポートでテントに戻れています。");
            foreach(var p in All())if(!p.isLocal && p!=peer)Place(p,0);
            Advance(11,3.5f);
        }
        else if(step==11)
        {
            Gate(0,false,false);Place(local,2);Advance(12);
        }
        else if(step==12)
        {
            PressLock(1);Advance(13);
        }
        else if(step==13)
        {
            Gate(0,false,false);Gate(1,true,false);PressLock(1);Advance(14);
        }
        else if(step==14)
        {
            Gate(1,false,false);PressLock(1);Advance(15);
        }
        else if(step==15)
        {
            Gate(1,true,false);Place(local,0);Advance(16);
        }
        else if(step==16)
        {
            Gate(1,true,true);ClientSimMain.RemovePlayer(peer);Advance(17,3f);
        }
        else
        {
            Gate(0,false,false);Gate(1,false,false);
            Debug.Log("二室の室内外の表示、入口の当たり、在室者と退出者の異なる通行を確認しました。外からの操作とテレポート侵入、最終退出・切断、独立した施錠・解錠に合格しました。");
            End(0);
        }
    }

    /// <summary>
    /// 計測を解除して終了します。引数 result（int）は終了コードです。返り値はvoidです。
    /// </summary>
    static void End(int result)
    {
        EditorApplication.update-=Tick; SessionState.EraseBool(Key);
        if(Application.isBatchMode) EditorApplication.Exit(result); else EditorApplication.ExitPlaymode();
    }
}

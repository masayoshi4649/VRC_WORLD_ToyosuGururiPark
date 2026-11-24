using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>公開用には配置しない、実クライアントのアバターの腿・膝の測定器です。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuAvatarSeatWitness : UdonSharpBehaviour
{
    public VRCStation[] chairs;
    private VRCPlayerApi player;
    private int index,phase,waited;
    private float original;
    private bool failed;

    /// <summary>
    /// アバターの読込みが完了した後に検査を始めます。引数はありません。返り値はありません。
    /// </summary>
    void Start() { Debug.LogError("[豊洲着席実機] 測定開始");SendCustomEventDelayedSeconds(nameof(Measure),4); }

    /// <summary>
    /// 二つの座席を異なる目の高さで利用し、骨から推定した腿下面と板前端の離れを採寸します。
    /// 引数はありません。返り値はありません。終わると元の身長に復元します。
    /// </summary>
    public void Measure()
    {
        player=Networking.LocalPlayer;
        if(!Utilities.IsValid(player) || !Networking.IsNetworkSettled || player.GetBonePosition(HumanBodyBones.LeftUpperLeg)==Vector3.zero)
        {
            if(++waited>55){Debug.LogError("[豊洲着席実機] 判定不能・ヒューマノイドの腿を取得できません。");return;}
            SendCustomEventDelayedSeconds(nameof(Measure),1);return;
        }
        if(index==chairs.Length)
        {
            player.SetAvatarEyeHeightByMeters(original);
            Debug.LogError(failed?"[豊洲着席実機] 不合格":"[豊洲着席実機] 全条件に合格");
            return;
        }
        var station=chairs[index];
        if(phase==0)
        {
            if(index==0)original=player.GetAvatarEyeHeightAsMeters();
            float scale=index==1?1.23f:(index==2?1.85f:original);
            player.SetAvatarEyeHeightByMeters(scale);
            var exit=station.stationExitPlayerLocation;
            player.TeleportTo(exit.position,exit.rotation);
            phase=1;SendCustomEventDelayedSeconds(nameof(Measure),1.8f);return;
        }
        if(phase==1)
        {
            station.UseStation(player);phase=2;
            SendCustomEventDelayedSeconds(nameof(Measure),4.2f);return;
        }
        // ----------------------------------------
        var hip=(player.GetBonePosition(HumanBodyBones.LeftUpperLeg)+player.GetBonePosition(HumanBodyBones.RightUpperLeg))*.5f;
        var knee=(player.GetBonePosition(HumanBodyBones.LeftLowerLeg)+player.GetBonePosition(HumanBodyBones.RightLowerLeg))*.5f;
        float length=Vector3.Distance(hip,knee);
        var seat=station.transform;
        float thigh=Mathf.Lerp(hip.y,knee.y,.27f)-Mathf.Clamp(length*.2f,.033f,.17f)-seat.position.y;
        float beyond=seat.InverseTransformPoint(knee).z-.16f;
        bool ok=Mathf.Abs(thigh)<.085f && beyond>-.01f && beyond<.34f && Vector3.Dot(knee-hip,seat.forward)>length*.4f;
        if(!ok)failed=true;
        Debug.LogError("[豊洲着席実機] 席"+index+" 目の高さ "+player.GetAvatarEyeHeightAsMeters()+"m 腿下面と板の差 "+thigh
            +"m 膝の前出 "+beyond+"m 結果 "+(ok?"合格":"不合格"));
        station.ExitStation(player);index++;phase=0;SendCustomEventDelayedSeconds(nameof(Measure),1.0f);
    }
}

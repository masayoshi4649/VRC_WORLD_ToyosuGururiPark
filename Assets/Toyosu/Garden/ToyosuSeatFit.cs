using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

/// <summary>着席したアバターの腿と膝の位置から、段板に合う個別の着席高さと奥行きを共有します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuSeatFit : UdonSharpBehaviour
{
    public Transform enter;
    public Vector3 restingPosition;
    public float surfaceHeight;
    [UdonSynced] private float heightAdjustment;
    [UdonSynced] private float depthAdjustment;
    [UdonSynced] private int occupantId;
    private int remaining;
    private bool queued;
    private VRCPlayerApi occupant;

    /// <summary>
    /// 着席者だけが初期位置を復元し、着席姿勢に遷移したあと骨位置の観測を開始します。
    /// 引数は座った人（VRCPlayerApi）。返り値はありません（void）。
    /// </summary>
    public override void OnStationEntered(VRCPlayerApi player)
    {
        occupant=player;
        if(!player.isLocal) { Apply();return; }
        Networking.SetOwner(player,gameObject);
        heightAdjustment=0;depthAdjustment=0;occupantId=player.playerId;remaining=6;
        Apply();RequestSerialization();Queue();
    }

    /// <summary>
    /// 利用中のアバターの身長が変わった時に、座面からの距離を再び合わせます。
    /// 引数は対象者（VRCPlayerApi）と以前の目の高さ（float）。返り値はありません（void）。
    /// </summary>
    public override void OnAvatarEyeHeightChanged(VRCPlayerApi player,float previousEyeHeightAsMeters)
    {
        if(!Utilities.IsValid(occupant) || !player.isLocal || player.playerId!=occupant.playerId) return;
        remaining=5;Queue();
    }

    /// <summary>
    /// 腰・膝を測れる姿勢のとき、腿の下面を木の板に合わせ、膝が蹴込みの外へ出るよう補正します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public void Fit()
    {
        queued=false;
        if(remaining<=0 || !Utilities.IsValid(occupant) || !occupant.isLocal || !Networking.IsOwner(gameObject)) return;
        remaining--;
        var upper=occupant.GetBonePosition(HumanBodyBones.LeftUpperLeg);
        var knee=occupant.GetBonePosition(HumanBodyBones.LeftLowerLeg);
        var otherUpper=occupant.GetBonePosition(HumanBodyBones.RightUpperLeg);
        var otherKnee=occupant.GetBonePosition(HumanBodyBones.RightLowerLeg);
        if(upper!=Vector3.zero && knee!=Vector3.zero && otherUpper!=Vector3.zero && otherKnee!=Vector3.zero)
        {
            var hip=transform.InverseTransformPoint((upper+otherUpper)*.5f);
            var front=transform.InverseTransformPoint((knee+otherKnee)*.5f);
            float length=Vector3.Distance(hip,front);
            if(length>.12f && length<1.8f && front.z-hip.z>length*.40f && Mathf.Abs(front.y-hip.y)<length*.75f)
            {
                float radius=Mathf.Clamp(length*.20f,.033f,.17f);
                float thigh=Mathf.Lerp(hip.y,front.y,.27f)-radius;
                float vertical=Mathf.Clamp(heightAdjustment+Mathf.Clamp((surfaceHeight-thigh)*.77f,-.10f,.10f),-.25f,.58f);
                float forward=Mathf.Clamp(depthAdjustment+Mathf.Clamp((.16f+length*.19f-front.z)*.66f,-.085f,.085f),-.18f,.27f);
                if(Mathf.Abs(vertical-heightAdjustment)+Mathf.Abs(forward-depthAdjustment)>.008f)
                {
                    heightAdjustment=vertical;depthAdjustment=forward;
                    Apply();RequestSerialization();
                }
            }
        }
        if(remaining>0)Queue();
    }

    // ----------------------------------------

    /// <summary>
    /// 校正中だけ次の計測を予約します。引数はありません。返り値はありません（void）。
    /// </summary>
    private void Queue()
    {
        if(queued)return;
        queued=true;SendCustomEventDelayedSeconds(nameof(Fit),.42f);
    }

    /// <summary>
    /// 入室者の補正または自分の観測結果を、着席用の基準点に適用します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Apply()
    {
        bool matches=Utilities.IsValid(occupant) && occupantId==occupant.playerId;
        enter.localPosition=restingPosition+(matches?new Vector3(0,heightAdjustment,depthAdjustment):Vector3.zero);
    }

    /// <summary>
    /// 通信で届いた着席者の高さと奥行きを反映します。引数はありません。返り値はありません（void）。
    /// </summary>
    public override void OnDeserialization() { Apply(); }

    /// <summary>
    /// 離席した座席の基準を復元し、次の人に前の校正値が引き継がれないようにします。
    /// 引数は離席した人（VRCPlayerApi）。返り値はありません（void）。
    /// </summary>
    public override void OnStationExited(VRCPlayerApi player)
    {
        if(Utilities.IsValid(occupant) && occupant.playerId!=player.playerId)return;
        remaining=0;occupant=null;
        Apply();
        if(player.isLocal && Networking.IsOwner(gameObject)){occupantId=0;heightAdjustment=0;depthAdjustment=0;RequestSerialization();}
    }
}

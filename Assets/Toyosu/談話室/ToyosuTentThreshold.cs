using UdonSharp;
using VRC.SDKBase;

/// <summary>室の境界通過時に、距離更新を待たず端末の音声制御を呼び出します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuTentThreshold : UdonSharpBehaviour
{
    public ToyosuTentRooms rooms;

    /// <summary>
    /// 境界への接触時に室を調べます。引数 player（VRCPlayerApi）は接触者です。返り値はvoidです。
    /// </summary>
    public override void OnPlayerTriggerEnter(VRCPlayerApi player) { rooms.SampleNow(); }

    /// <summary>
    /// 境界を離れた時点でも室を調べます。引数 player（VRCPlayerApi）は接触者です。返り値はvoidです。
    /// </summary>
    public override void OnPlayerTriggerExit(VRCPlayerApi player) { rooms.SampleNow(); }
}

using UdonSharp;
using VRC.SDKBase;
using VRC.SDK3.Components;

/// <summary>台にある呼び戻しボタンから、使っていないペンを元の位置に戻します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuPenRecall : UdonSharpBehaviour
{
    public VRCObjectSync pen;
    public VRC_Pickup grip;

    /// <summary>
    /// ペンが置かれている場合に所有権を取り、同期された初期位置に戻します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public override void Interact()
    {
        if (grip.IsHeld || !Utilities.IsValid(Networking.LocalPlayer)) return;
        Networking.SetOwner(Networking.LocalPlayer, pen.gameObject);
        pen.Respawn();
    }
}

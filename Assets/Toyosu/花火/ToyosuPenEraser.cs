using UdonSharp;

/// <summary>道具掛けの消去ボタンから、対応する区域と色だけに操作を送ります。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuPenEraser : UdonSharpBehaviour
{
    public ToyosuInkBoard board;
    public int slot;
    /// <summary>
    /// 板に刻まれた色または全色の筆跡を消します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void Interact() { board.RequestErase(slot); }
}

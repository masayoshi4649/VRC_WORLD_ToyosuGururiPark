using UdonSharp;

/// <summary>各利用者のスクロール一覧から、その場で押した行の登録を選びます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuVideoRow : UdonSharpBehaviour
{
    public ToyosuVideoController deck;
    public int index;

    /// <summary>
    /// 再生や編集の対象を自分の一覧で選択します。引数はありません。返り値はvoidです。
    /// </summary>
    public void Choose() { deck.SelectAbsolute(index); }
}

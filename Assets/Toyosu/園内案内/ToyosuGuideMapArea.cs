using UdonSharp;
using UnityEngine;

/// <summary>地図の上で測量区画の形を直接押すと、紐付いた園路またはテントへ移動します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuGuideMapArea : UdonSharpBehaviour
{
    public ToyosuParkGuide guide;
    public int area;

    /// <summary>
    /// デスクトップの照準かVRコントローラーが命中した区画の転移を要求します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public override void Interact()
    {
        if (area < 0) guide.CloseBoard(); else guide.Travel(area);
    }
}

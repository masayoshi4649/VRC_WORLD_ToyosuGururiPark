using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon.Common;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>一つの開演時刻を共有し、各プレイヤーの画面で同じ花火と遅れて届く音を再生します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuFireworkShow : UdonSharpBehaviour
{
    public MeshRenderer[] shells;
    public float[] burstTimes;
    public Vector3[] centers;
    public Vector4[] shapes;
    public Color[] colors;
    public AudioSource reportSource;
    public AudioClip[] reports;
    public Material water;
    public Text switchLabel;
    public GameObject switchOn, switchOff;
    [UdonSynced] private int startMillis;
    [UdonSynced] private int stateVersion;
    [UdonSynced] private bool playing;
    private Material[] materials;
    private int[] slots;
    private int nextVisual;
    private int nextSound;
    private int observedStart;
    private int observedCycle = -1, observedVersion = -1;
    private bool active, retry;
    private float retryAt;

    /// <summary>
    /// 描画枠ごとに専用の材質を取得します。
    /// 引数はありません。返り値はありません。
    /// </summary>
    private void Start()
    {
        materials = new Material[shells.Length];
        water.SetVector("_FireworkLight",Vector4.zero);
        water.SetVector("_FireworkOrigin",Vector4.zero);
        ShowSwitch();
        slots = new int[shells.Length];
        for (int i = 0; i < shells.Length; i++)
        {
            materials[i] = shells[i].material;
            slots[i] = -1;
            shells[i].enabled = false;
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 現地のボタンと同じ操作を行います。引数はありません。返り値はvoidです。
    /// </summary>
    public override void Interact() { ToggleFromPanel(); }

    /// <summary>
    /// 現在の所有者に一押し分を送り、複数人が続けて押しても所有者が受信順に反転します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    public void ToggleFromPanel()
    {
        if (Networking.IsOwner(gameObject)) ToggleAtOwner();
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ToggleAtOwner));
    }

    /// <summary>
    /// 従来の操作盤からの入力を同じスイッチへ渡します。引数はありません。返り値はvoidです。
    /// </summary>
    public void StartFromPanel() { ToggleFromPanel(); }

    /// <summary>
    /// 所有者が上演状態を反転し、開始する際だけ新しいサーバー時刻を共有します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond: 20)]
    public void ToggleAtOwner()
    {
        if (!Networking.IsOwner(gameObject))
        {
            // 通信中に所有者が交代した場合は、受信済みの一押しを新しい所有者に引き渡します。
            SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(ToggleAtOwner));
            return;
        }
        playing = !playing;
        stateVersion++;
        if (playing) startMillis = Networking.GetServerTimeInMilliseconds();
        ApplySwitch();
        RequestSerialization();
    }

    /// <summary>
    /// 色、つまみ、文字を最新の同期状態に合わせます。引数はありません。返り値はvoidです。
    /// </summary>
    private void ShowSwitch()
    {
        if (switchOn) switchOn.SetActive(playing);
        if (switchOff) switchOff.SetActive(!playing);
        if (switchLabel) switchLabel.text = playing ? "ON" : "OFF";
    }

    /// <summary>
    /// 手動同期の到着時に表示と残響を更新します。引数はありません。返り値はvoidです。
    /// </summary>
    public override void OnDeserialization() { ApplySwitch(); }

    /// <summary>
    /// 交代後の所有者が現在の上演と開始時刻を引き継ぎます。引数は新しい所有者（VRCPlayerApi）です。
    /// 返り値はvoidです。
    /// </summary>
    public override void OnOwnershipTransferred(VRCPlayerApi owner)
    {
        if (owner.isLocal) RequestSerialization();
    }

    /// <summary>
    /// 混雑で失敗した場合に、最新の状態を再送します。引数は直前の送信結果（SerializationResult）です。
    /// 返り値はvoidです。
    /// </summary>
    public override void OnPostSerialization(SerializationResult result)
    {
        retry = !result.success;
        if (retry) retryAt = Time.realtimeSinceStartup + 1f;
    }

    // ----------------------------------------

    /// <summary>
    /// 停止・再始動時の以前の粒、反射、遅延中と再生中の音を破棄します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void ClearOutput()
    {
        active = false;
        observedCycle = -1;
        nextSound = 0;
        nextVisual = 0;
        reportSource.Stop();
        water.SetVector("_FireworkLight",Vector4.zero);
        water.SetVector("_FireworkOrigin",Vector4.zero);
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = -1;
            materials[i].SetFloat("_Age",-30f);
            shells[i].enabled = false;
        }
    }

    /// <summary>
    /// 状態の受信とボタン操作を同じ手順で表示へ反映します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void ApplySwitch()
    {
        ShowSwitch();
        if (materials == null) return;
        if (observedVersion != stateVersion || !playing) ClearOutput();
        observedVersion = stateVersion;
    }

    /// <summary>
    /// サーバー時計を5分の演目に折り返し、今見える花火と今届く音だけを再現します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (retry && Time.realtimeSinceStartup >= retryAt)
        {
            retry = false;
            if (Networking.IsOwner(gameObject)) RequestSerialization();
        }
        if (materials == null) return;
        if (observedVersion != stateVersion) ApplySwitch();
        if (!playing) return;

        // 32ビットのサーバー時計が負に折り返した場合にも、経過時間を無符号32ビットとして扱います。
        double elapsedMs = (double)Networking.GetServerTimeInMilliseconds() - startMillis;
        if (elapsedMs < -10000.0) elapsedMs += 4294967296.0;
        if (elapsedMs < 0.0) elapsedMs = 0.0;
        int cycle = (int)(elapsedMs / 300000.0);
        float elapsed = (float)((elapsedMs - cycle * 300000.0) * .001);
        if (!active || observedStart != startMillis || observedCycle != cycle)
        {
            ClearOutput();
            active = true;
            observedStart = startMillis;
            observedCycle = cycle;
        }
        while (nextVisual < burstTimes.Length && elapsed >= burstTimes[nextVisual] - 2.4f)
        {
            int cue = nextVisual++;
            if (elapsed > burstTimes[cue] + 6.5f) continue;
            int slot = cue % slots.Length;
            slots[slot] = cue;
            shells[slot].transform.position = centers[cue];
            materials[slot].SetVector("_Shape", shapes[cue]);
            materials[slot].SetColor("_Tint", colors[cue]);
            shells[slot].enabled = true;
        }
        Vector3 glow = Vector3.zero;
        Vector3 weightedPosition = Vector3.zero;
        float weight = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] < 0) continue;
            float age = elapsed - burstTimes[slots[i]];
            if (age > 6.5f)
            {
                shells[i].enabled = false;
                slots[i] = -1;
            }
            else
            {
                materials[i].SetFloat("_Age", age);
                if(age < 0) continue;
                int cue = slots[i];
                float light = Mathf.Exp(-age*.87f)*Mathf.Min(1,age*18)*(shapes[cue].x/80f);
                Color tint = colors[cue];
                glow += new Vector3(tint.r,tint.g,tint.b)*light;
                weightedPosition += centers[cue]*light;
                weight += light;
            }
        }
        water.SetVector("_FireworkLight",new Vector4(glow.x,glow.y,glow.z,weight));
        if(weight>.0001f) water.SetVector("_FireworkOrigin",weightedPosition/weight);
        // ----------------------------------------
        while (nextSound < burstTimes.Length)
        {
            float arrival = burstTimes[nextSound] + Vector3.Distance(Networking.LocalPlayer.GetPosition(), centers[nextSound]) / 343f;
            if (elapsed < arrival) break;
            int cue = nextSound++;
            if (elapsed - arrival < .22f)
                reportSource.PlayOneShot(reports[cue % reports.Length], Mathf.Lerp(.24f, .74f, shapes[cue].x / 100f));
        }
    }
}


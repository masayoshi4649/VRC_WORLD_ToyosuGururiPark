using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.SDK3.Components;

/// <summary>持ち手の動きに沿ってススキの穂のような金色の噴流と垂れる火の粉を各端末で描きます。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Continuous)]
public class ToyosuHandSparkler : UdonSharpBehaviour
{
    public ParticleSystem sparks;
    public ParticleSystem cinders;
    public ParticleSystem core;
    public Transform ember;
    public VRCObjectSync movement;
    public VRC_Pickup grip;
    public ToyosuSparklerState state;
    private int seen;
    private bool glowing;
    private float returnAt;
    private float lastEmissionAge;
    private float jetRemainder;
    private float cinderRemainder;
    private float coreRemainder;

    /// <summary>
    /// 火の玉と粒子を消した状態から開始します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Start()
    {
        ember.gameObject.SetActive(false);
        sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    /// <summary>
    /// 持ち主が引き金を引いた時刻を記録します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public override void OnPickupUseDown()
    {
        if (!Networking.IsOwner(gameObject)) return;
        state.Toggle();
    }

    /// <summary>
    /// 手を離した花火を板の掛け位置へ戻す時刻を決めます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public override void OnDrop()
    {
        returnAt = Time.time + 35f;
    }

    // ----------------------------------------
    /// <summary>
    /// 全端末で同じ点火段階を描き、放置された花火を持ち主の端末から掛け位置に戻します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        if (returnAt > 0 && Time.time >= returnAt)
        {
            returnAt = 0;
            if (Networking.IsOwner(gameObject) && !grip.IsHeld) movement.Respawn();
        }
        float age = state.Age();
        bool active = state.IsBurning();
        if (glowing != active || seen!=state.Generation())
        {
            seen=state.Generation();
            glowing = active;
            ember.gameObject.SetActive(active);
            sparks.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            if (active) sparks.Play(true);
            grip.UseText=active?"消火する":"点火する";
            lastEmissionAge = age-.025f;
            jetRemainder = 0f;
            cinderRemainder = 0f;
            coreRemainder = 0f;
        }
        if (!active) return;
        float intensity = Mathf.Clamp01((18f-age)/1.6f)*(.88f+.12f*Mathf.Sin(age*19f));
        ember.localScale = Vector3.one*(.008f+.014f*intensity);
        float elapsed = Mathf.Clamp(age-lastEmissionAge,0f,.12f);
        lastEmissionAge=age;
        jetRemainder+=elapsed*224f*intensity;
        cinderRemainder+=elapsed*96f*intensity;
        coreRemainder+=elapsed*174f*intensity;
        int jetCount=Mathf.FloorToInt(jetRemainder);
        int cinderCount=Mathf.FloorToInt(cinderRemainder);
        int coreCount=Mathf.FloorToInt(coreRemainder);
        jetRemainder-=jetCount;
        cinderRemainder-=cinderCount;
        coreRemainder-=coreCount;
        if (jetCount>0) sparks.Emit(jetCount);
        if (cinderCount>0) cinders.Emit(cinderCount);
        if (coreCount>0) core.Emit(coreCount);
    }
}

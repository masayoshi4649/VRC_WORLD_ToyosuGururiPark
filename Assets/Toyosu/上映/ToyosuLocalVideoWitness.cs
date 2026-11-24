using UdonSharp;
using UnityEngine;
using VRC.SDK3.Rendering;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>ローカルの試験シーンで実プレイヤーの画像変化・左右音声・再生時計を測ります。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class ToyosuLocalVideoWitness : UdonSharpBehaviour
{
    public ToyosuVideoController control;
    public AudioSource speaker;
    public VRCUrl address;
    private RenderTexture sample;
    private Color32[] image = new Color32[576];
    private float[] spectrum = new float[128];
    private float startedAt, nextSample, firstTime = -1, leftPeak, rightPeak;
    private float reportAt;
    private int imageCount, changedFrames, previousHash, heard, position;
    private bool submitted, complete, pending;

    /// <summary>
    /// 計測用の小さな画像と時計を準備します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Start()
    {
        startedAt = Time.realtimeSinceStartup;
        sample = new RenderTexture(32, 18, 0, RenderTextureFormat.ARGB32);
        Debug.LogError("[豊洲実機上映] 入場");
    }

    // ----------------------------------------

    /// <summary>
    /// 実入力、画像、左右音声、遠隔位置での再生を順に計測します。引数はありません。返り値はvoidです。
    /// </summary>
    private void Update()
    {
        if (complete || !Utilities.IsValid(Networking.LocalPlayer)) return;
        float now = Time.realtimeSinceStartup;
        if (!submitted)
        {
            if (now-startedAt < 5) return;
            control.input.SetUrl(address);
            control.PlayInput();
            submitted = true;
            Debug.LogError("[豊洲実機上映] 指定URLを確定");
        }
        if (now > startedAt + 210)
        {
            complete = true;
            Debug.LogError("[豊洲実機上映] 未完了 " + control.status.text + " 更新画像 " + changedFrames + " 有音回数 " + heard);
            return;
        }
        if (now > reportAt && submitted)
        {
            reportAt = now + 12;
            Debug.LogError("[豊洲実機上映] 状態 " + control.status.text + " 再生秒 " + control.decoder.GetTime() + " 更新画像 " + changedFrames + " 有音回数 " + heard);
        }
        if (now < nextSample) return;
        nextSample = now + .45f;
        if (!control.decoder.IsPlaying || control.picture.sharedMaterial.GetFloat("_Mode") < .5f) return;
        float seconds = control.decoder.GetTime();
        if (firstTime < 0) firstTime = seconds;
        var frame = control.picture.sharedMaterial.GetTexture("_MainTex");
        if (!pending && Utilities.IsValid(frame) && frame.width > 32 && frame.height > 18)
        {
            VRCGraphics.Blit(frame,sample);
            pending = true;
            VRCAsyncGPUReadback.Request(sample,0,(IUdonEventReceiver)this);
        }
        speaker.GetSpectrumData(spectrum,0,FFTWindow.BlackmanHarris);
        float left = 0, right = 0;
        for (int i = 0; i<spectrum.Length; i++) left = Mathf.Max(left,spectrum[i]);
        speaker.GetSpectrumData(spectrum,1,FFTWindow.BlackmanHarris);
        for (int i = 0; i<spectrum.Length; i++) right = Mathf.Max(right,spectrum[i]);
        leftPeak = Mathf.Max(leftPeak,left);
        rightPeak = Mathf.Max(rightPeak,right);
        if (left > .000002f && right > .000002f) heard++;
        if (seconds-firstTime < 3 || changedFrames < 3 || heard < 3 || speaker.spatialBlend > .001f) return;
        Debug.LogError("[豊洲実機上映] 測定位置 " + position + " 再生秒 " + seconds + " 更新画像 " + changedFrames +
            " 有音回数 " + heard + " 左ピーク " + leftPeak + " 右ピーク " + rightPeak + " 空間混合 " + speaker.spatialBlend);
        if (position == 0)
        {
            Networking.LocalPlayer.TeleportTo(new Vector3(-7.5f,2.05f,-23),Quaternion.Euler(0f,231f,0f));
            position = 1;
            firstTime = -1; changedFrames = 0; heard = 0; leftPeak = 0; rightPeak = 0;
        }
        else
        {
            complete = true;
            Debug.LogError("[豊洲実機上映] 合格");
            control.StopPlayback();
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 実デコーダーのフレームを読み、空画像を除いて画像変化を数えます。
    /// 引数は読み取り結果（VRCAsyncGPUReadbackRequest）です。返り値はvoidです。
    /// </summary>
    public override void OnAsyncGpuReadbackComplete(VRCAsyncGPUReadbackRequest request)
    {
        pending = false;
        if (request.hasError || !request.TryGetData(image)) return;
        int hash = 17, brightest = 0, darkest = 255;
        for (int i = 0; i<image.Length; i++)
        {
            int value = (image[i].r*3 + image[i].g*5 + image[i].b*2)/10;
            brightest = Mathf.Max(brightest,value);
            darkest = Mathf.Min(darkest,value);
            hash = hash*31 + value;
        }
        if (brightest-darkest < 3) return;
        if (imageCount>0 && hash != previousHash) changedFrames++;
        previousHash = hash;
        imageCount++;
    }
}


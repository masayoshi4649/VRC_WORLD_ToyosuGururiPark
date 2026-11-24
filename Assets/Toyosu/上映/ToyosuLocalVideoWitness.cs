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
    public VRCUrl[] titleAddresses;
    public string[] expectedNames;
    public Camera titleCamera;
    private const int TitleWidth=384,TitleHeight=90;
    private int titlePhase,titleEntry,officialCount;
    private bool titleSelected;
    private float titleNext,titleLastEntry;
    private Color32[] titleBefore,titleAfter;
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
        if(titleCamera)
        {
            sample=new RenderTexture(TitleWidth,TitleHeight,24,RenderTextureFormat.ARGB32);
            titleBefore=new Color32[TitleWidth*TitleHeight];titleAfter=new Color32[TitleWidth*TitleHeight];
            titleCamera.targetTexture=sample;
            Debug.LogError("[豊洲曲名実機] 三行の登録・曲名・描画の計測開始");
            return;
        }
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
        if(titleCamera){TitleTick(now);return;}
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
        if(titleCamera){TitlePixels(request);return;}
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

    // ----------------------------------------

    /// <summary>
    /// 入力欄と追加ボタンの本番経路で三曲を登録し、選曲後の三行を比較撮影します。
    /// 引数は実時間（float、秒）。返り値はありません（void）。
    /// </summary>
    private void TitleTick(float now)
    {
        if(now-startedAt>145f){TitleEnd(false,"制限時間内に三行の比較を完了できませんでした");return;}
        if(!Networking.IsNetworkSettled || now-startedAt<5f || now<titleNext || pending)return;
        if(titlePhase==0)
        {
            var panel=control.popupRoot.transform;var place=panel.position-panel.forward*1.6f;
            place.y=5.46f;Networking.LocalPlayer.TeleportTo(place,Quaternion.LookRotation(panel.forward));
            control.TogglePopup();titlePhase=1;titleNext=now+1f;return;
        }
        if(titlePhase==1)
        {
            if(!control.popupRoot.activeInHierarchy){TitleEnd(false,"本人のリストを開けませんでした");return;}
            control.input.SetUrl(titleAddresses[titleEntry]);control.AddInput();
            titleEntry++;titleNext=now+1.35f;
            if(titleEntry==3){titlePhase=2;titleLastEntry=now;}
            return;
        }
        if(titlePhase==2)
        {
            if(!control.popupButtons[2].gameObject.activeInHierarchy)return;
            if(!titleSelected){control.SelectAbsolute(1);titleSelected=true;}
            // 読込締切42秒の候補が二つ並んでも、両方を待ってから代替結果を数えます。
            if((string.IsNullOrEmpty(control.OfficialTitleAt(0)) || string.IsNullOrEmpty(control.OfficialTitleAt(1))) && now-titleLastEntry<100f)
            {titleNext=now+1f;return;}
            if(!TitleLabels())return;
            var first=control.popupRows[0].rectTransform;var third=control.popupRows[2].rectTransform;
            var a=first.TransformPoint(first.rect.center);var b=third.TransformPoint(third.rect.center);
            var face=control.popupRoot.transform;
            titleCamera.transform.SetPositionAndRotation((a+b)*.5f-face.forward*.36f,Quaternion.LookRotation(face.forward,face.up));
            titleCamera.orthographicSize=Vector3.Distance(a,b)*.80f;titleCamera.aspect=(float)TitleWidth/TitleHeight;
            titleCamera.enabled=true;titlePhase=3;titleNext=now+.65f;return;
        }
        if(titlePhase==3 || titlePhase==4)
        {
            pending=true;VRCAsyncGPUReadback.Request(sample,0,(IUdonEventReceiver)this);
        }
    }

    /// <summary>
    /// 公式題名・動画IDへの代替・直接MP4のファイル名を、本人が開いた表示行の文字と照合します。
    /// 引数はありません。返り値は三行が内容・選択状態とも一致した場合に真（bool）です。
    /// </summary>
    private bool TitleLabels()
    {
        if(control.popupButtons[3].gameObject.activeSelf || !control.popupRoot.activeInHierarchy)
        {TitleEnd(false,"登録数または本人の表示状態が違います");return false;}
        for(int i=0;i<3;i++)
        {
            var text=control.popupRows[i];string label=text.text;string official=control.OfficialTitleAt(i);
            if(!text.enabled || !text.gameObject.activeInHierarchy || string.IsNullOrEmpty(label) || label!=control.TitleAt(i))
            {TitleEnd(false,"表示行と曲名データが一致しません 行"+(i+1));return false;}
            if(i<2)
            {
                if(!string.IsNullOrEmpty(official))
                {
                    if(official.Replace("ボ","ボ")!=expectedNames[i] || label!=official)
                    {TitleEnd(false,"YouTube公式情報との不一致 行"+(i+1));return false;}
                    officialCount++;Debug.LogError("[豊洲曲名実機] 行"+(i+1)+" 正式名取得「"+label+"」");
                }
                else
                {
                    string id=i==0?"FTlR26Cf1gE":"QoUay_eD0FE";
                    if(!label.Contains(id)){TitleEnd(false,"公式名の未取得時に動画IDが無い 行"+(i+1));return false;}
                    Debug.LogError("[豊洲曲名実機] 行"+(i+1)+" 正式名未取得、動画IDによる代替「"+label+"」");
                }
            }
            else if(!label.Contains("sintel") || !label.Contains("1080p") || label.Contains("source="))
            {TitleEnd(false,"直接動画のファイル名を表示できませんでした");return false;}
            else Debug.LogError("[豊洲曲名実機] 行3 直接動画のファイル名「"+label+"」");
        }
        return true;
    }

    /// <summary>
    /// 文字がある実画像から、同じ三つの文字だけを非表示にした画像を引いて、各行の描画画素を調べます。
    /// 引数はGPUからの描画結果（VRCAsyncGPUReadbackRequest）。返り値はありません（void）。
    /// </summary>
    private void TitlePixels(VRCAsyncGPUReadbackRequest request)
    {
        if(complete)return;
        pending=false;
        if(request.hasError){TitleEnd(false,"GPUから読み戻せません");return;}
        if(titlePhase==3)
        {
            if(!request.TryGetData(titleBefore)){TitleEnd(false,"文字あり画像の読取失敗");return;}
            for(int i=0;i<3;i++)control.popupRows[i].enabled=false;
            titlePhase=4;titleNext=Time.realtimeSinceStartup+.65f;return;
        }
        if(titlePhase!=4 || !request.TryGetData(titleAfter)){TitleEnd(false,"文字なし画像の読取失敗");return;}
        int[] glyphs=new int[3];
        for(int y=2;y<TitleHeight-2;y+=2)
        {
            int row=2-y/(TitleHeight/3);
            for(int x=2;x<TitleWidth-2;x+=2)
            {
                int n=y*TitleWidth+x;var a=titleBefore[n];var b=titleAfter[n];
                if(Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)>65)glyphs[row]++;
            }
        }
        Debug.LogError("[豊洲曲名実機] 三行の文字によるGPU差分画素（２画素間隔） "+glyphs[0]+" / "+glyphs[1]+" / "+glyphs[2]);
        bool drawn=glyphs[0]>=15 && glyphs[1]>=15 && glyphs[2]>=15;
        TitleEnd(drawn,drawn ? "三行描画、YouTube正式名"+officialCount+"/2、IDによる代替"+(2-officialCount)+"/2" : "文字の画素を検出できない行があります");
    }

    /// <summary>
    /// 比較用に非表示にした文字を復帰し、試験結果を一回だけ報告します。
    /// 引数は合格の有無（bool）と検査結果（string）。返り値はありません（void）。
    /// </summary>
    private void TitleEnd(bool passed,string detail)
    {
        for(int i=0;i<3;i++)control.popupRows[i].enabled=true;
        titleCamera.enabled=false;complete=true;
        Debug.LogError("[豊洲曲名実機] "+(passed?"合格 ":"不合格 ")+detail);
    }
}


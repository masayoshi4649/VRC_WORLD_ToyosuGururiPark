using UdonSharp;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

/// <summary>試験室の二人が案内所を回り、各端末の六枚の地図と現地の人数を読み返します。</summary>
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ToyosuGuidePairWitness : UdonSharpBehaviour
{
    public ToyosuParkGuide guide;
    [UdonSynced] private int stage;
    private int entered = -1, reported = -1, firstPlayer = -1;
    private float next, retryMove, retryReport, diagnosticAt;
    private bool finished;

    /// <summary>
    /// 一緒に移動する場合と二手に分かれる場合の転移先を指定します。
    /// 引数は段階（int）と先発かどうか（bool）。返り値は案内所番号（int）です。
    /// </summary>
    private int Destination(int step, bool first)
    {
        if (step == 2) return first ? 4 : 5;
        if (step == 3) return 2;
        if (step == 4) return first ? 1 : 3;
        return 0;
    }

    /// <summary>
    /// 案内板のボタンに登録したUdonイベントを実行します。
    /// 引数は目的地番号（int）。返り値はありません（void）。
    /// </summary>
    private void Travel(int area)
    {
        string[] events = { "GoToyosuPark","GoHarumiBridge","GoToyosuBridge","GoMarket","GoTerrace","GoFujimi" };
        guide.SendCustomEvent(events[area]);
    }

    // ----------------------------------------
    /// <summary>
    /// 到着位置、全区画の掲示、手元の現在地印が同時に正しくなるまで待ちます。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    private void Update()
    {
        var local = Networking.LocalPlayer;
        float now = Time.realtimeSinceStartup;
        if (finished || now < next || !Utilities.IsValid(local)) return;
        next = now + .32f;
        bool host = Networking.IsOwner(gameObject);
        int area = Destination(stage, host);
        if (entered != stage)
        {
            entered = stage;
            retryMove = now + 3;
            Travel(area);
            Debug.LogError("[豊洲案内試験] "+(host ? "先発" : "後発")+" 転移開始 "+stage+" 行き先 "+area);
            return;
        }
        var feet = local.GetPosition();
        if (now > diagnosticAt && reported != stage)
        {
            diagnosticAt = now + 15;
            Debug.LogError("[豊洲案内試験] 照合中 "+stage+" 参加者 "+VRCPlayerApi.GetPlayerCount()
                +" 到着誤差 "+Vector3.Distance(feet,guide.landings[area].position)
                +" 掲示 "+guide.floatingCounts[area].text);
        }
        if (Vector3.Distance(feet,guide.landings[area].position) > 1.2f)
        {
            if (now >= retryMove) { retryMove = now + 3; Travel(area); }
            return;
        }
        int population = VRCPlayerApi.GetPlayerCount();
        if (stage == 0 && host && population == 2) { Advance(); return; }
        if (stage == 0 && !host) return;
        if (stage > 0 && stage < 6 && population != 2) return;
        if (stage == 6 && (!host || population != 1)) return;
        var pos = new Vector2(feet.x, feet.z);
        var marker = new Vector2((Vector2.Dot(pos,guide.mapRight)-guide.mapLeft)*guide.mapScale,
            (Vector2.Dot(pos,guide.mapUp)-guide.mapTop)*guide.mapScale);
        if ((guide.markers[area].anchoredPosition - marker).sqrMagnitude > 1f) return;
        for (int zone = 0; zone < 6; zone++)
        {
            int expected = zone == area ? 1 : 0;
            if (population == 2 && zone == Destination(stage, !host)) expected++;
            string value = expected + "人";
            if (guide.floatingCounts[zone].text != "このエリアに " + expected + " 人") return;
            for (int board = 0; board < 6; board++)
            {
                int index = board*6 + zone;
                if (guide.boardCounts[index].text != value || guide.mapCounts[index].text != value) return;
            }
        }
        if (!guide.floatingSigns[area].gameObject.activeSelf) return;
        if (reported != stage)
        {
            reported = stage;
            // 公式クライアントのローカル試験ログに保存される出力レベルを使います。
            Debug.LogError("[豊洲案内試験] " + (host ? "先発" : "後発") + " 確認 段階 " + stage
                + " 区画 " + area + " 人数 " + population + " 浮遊表示 " + guide.floatingCounts[area].text);
        }
        if (stage == 6) { finished = true; return; }
        if (stage == 0 || now < retryReport) return;
        retryReport = now + 1;
        if (host) Acknowledge(stage,local.playerId);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner,nameof(Acknowledge),stage,local.playerId);
    }

    /// <summary>
    /// 先発・後発がそれぞれ独立に画面と現在位置を確認した段階だけを完了します。
    /// 引数は段階と参加者番号（int）。返り値はありません（void）。
    /// </summary>
    [NetworkCallable(maxEventsPerSecond:4)]
    public void Acknowledge(int seen, int id)
    {
        if (!Networking.IsOwner(gameObject) || seen != stage || stage < 1 || stage > 5 || id == firstPlayer) return;
        if (firstPlayer < 0) { firstPlayer = id; return; }
        if (stage == 5) Debug.LogError("[豊洲案内試験] 二端末の全区画照合を完了。後発の退出待ち。");
        Advance();
    }

    /// <summary>
    /// 次の実機測定の番号を両端末に同期します。引数はありません。返り値はありません（void）。
    /// </summary>
    private void Advance()
    {
        firstPlayer = -1;
        stage++;
        RequestSerialization();
    }
}

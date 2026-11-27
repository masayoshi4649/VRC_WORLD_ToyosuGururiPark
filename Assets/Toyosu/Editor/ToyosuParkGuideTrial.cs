using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDK3.ClientSim;
using VRC.SDK3.Components;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

/// <summary>保存シーンの図面と物理通行、ClientSimでの転移・入退域・入退室を照合します。</summary>
public static class ToyosuParkGuideTrial
{
    const string Session = "豊洲.水辺案内の実動検査";
    static ToyosuParkGuide guide;
    static UdonBehaviour program;
    static int phase, lastFrame;
    static double after, deadline;
    static VRCPlayerApi firstGuest, secondGuest;

    /// <summary>
    /// 案内板の左側配置、足場と頭上の空き、地図・入力・表示の全接続を検査します。
    /// 引数はありません。返り値はありません（void）。不一致時は例外を送出します。
    /// </summary>
    public static void Verify()
    {
        Physics.SyncTransforms();
        var service = Object.FindObjectOfType<ToyosuParkGuide>();
        var data = JObject.Parse(File.ReadAllText(ToyosuParkGuideBuilder.DataPath))["案内所"];
        if (!service || service.landings.Length != 6 || service.boardCounts.Length != 36 ||
            service.mapCounts.Length != 36 || service.floatingCounts.Length != 6 || service.markers.Length != 6)
            throw new InvalidDataException("六つの案内所に地図・転移・人数表示がそろっていません。");
        for (int i = 0; i < service.landings.Length; i++)
        {
            Transform target = service.landings[i], board = target.parent;
            Vector3 feet = target.position;
            Vector3 side = new Vector3((float)data[i]["陸側"][0], 0f, (float)data[i]["陸側"][1]);
            if (service.ZoneAt(feet) != i || service.ZoneAt(feet + Vector3.up * 30f) != -1 ||
                Mathf.Abs(Vector3.Dot(board.position - feet, side) - 1.85f) > .025f ||
                Vector3.Dot(target.forward, side) < .99f || Mathf.Abs(feet.y - ToyosuParkGuideBuilder.Road(feet).y) > .09f)
                throw new InvalidDataException(board.name + "の位置・陸側の向きまたは着地点の区画が不正です。");
            var low = feet + Vector3.up * .26f;
            var high = feet + Vector3.up * 1.55f;
            var stops = Physics.OverlapCapsule(low, high, .24f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (stops.Length != 0)
                throw new InvalidDataException(board.name + "の到着地点が塞がれています。" + string.Join("、", stops.Select(c => c.name)));

            // ----------------------------------------
            var buttons = board.GetComponentsInChildren<Button>(true);
            var face = board.GetComponentInChildren<VRCUiShape>().GetComponent<BoxCollider>();
            if (buttons.Length != 6 || !face.isTrigger || !service.floatingSigns[i] ||
                !service.floatingCounts[i].transform.IsChildOf(service.floatingSigns[i]))
                throw new InvalidDataException(board.name + "の浮遊表示または操作面が不足しています。");
            for (int row = 0; row < buttons.Length; row++)
            {
                var button = buttons[row];
                if (button.name != "転移・" + (string)data[row]["名称"] || button.interactable != (row != i) ||
                    !service.boardCounts[i * 6 + row].transform.IsChildOf(button.transform) ||
                    service.mapCounts[i * 6 + row].transform.parent != service.markers[i].parent ||
                    button.onClick.GetPersistentEventCount() != 1 ||
                    button.onClick.GetPersistentTarget(0) != UdonSharpEditorUtility.GetBackingUdonBehaviour(service))
                    throw new InvalidDataException(board.name + "と行き先・人数の対応が違います。行 " + row);
                var rect = (RectTransform)button.transform;
                var goal = rect.TransformPoint(rect.rect.center);
                ClearView(feet + Vector3.up * 1.5f, goal, face, board.name);
            }
            foreach (float x in new[] { -.76f, .76f })
                ClearView(feet + Vector3.up * 1.35f, board.TransformPoint(new Vector3(x, .80f, -.051f)), face, board.name);
        }
        if (service.ZoneAt(new Vector3(-400, 2f, 0f)) >= 0)
            throw new InvalidDataException("湾内の位置が陸上の区画に計上されています。");
        Debug.Log("水辺案内所６か所の左手への設置・足元・身体と視線の空き・36行の地図と転移先・区画番号を照合しました。");
    }

    /// <summary>
    /// 地図の下端と行き先に向けた目線が筐体や支柱に遮られないことを調べます。
    /// 引数 eye・goal（Vector3）は目と対象、face（BoxCollider）は操作面、name（string）は設置名です。
    /// 返り値はありません（void）。
    /// </summary>
    static void ClearView(Vector3 eye, Vector3 goal, BoxCollider face, string name)
    {
        Vector3 ray = goal - eye;
        var nearest = Physics.RaycastAll(eye, ray, ray.magnitude + .03f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)
            .Where(h => !h.collider.isTrigger || h.collider.GetComponent<VRCUiShape>())
            .OrderBy(h => h.distance).FirstOrDefault();
        if (nearest.collider != face)
            throw new InvalidDataException(name + "のボタンまたは図の下端への視線を遮る物があります。" + nearest.collider);
    }

    // ----------------------------------------

    /// <summary>
    /// 保存済みの本番シーンの案内所を利用し、通常のローカルSDKプレイを開始します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath, OpenSceneMode.Single);
        Verify();
        SessionState.SetBool(Session, true);
        Register();
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// 再読み込みされたエディターでも同じ試験を続行します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    [InitializeOnLoadMethod]
    static void Register()
    {
        if (!SessionState.GetBool(Session, false)) return;
        phase = 0;
        guide = null;
        program = null;
        firstGuest = null;
        secondGuest = null;
        lastFrame = -1;
        after = 0;
        deadline = EditorApplication.timeSinceStartup + 170;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    /// <summary>
    /// 位置が確定した次のフレームで、地図の実ボタンやSDKの参加・離脱を通じて検査します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("水辺案内の実動検査が段階" + phase + "で時間切れです。");
            if (!EditorApplication.isPlaying || !ClientSimMain.HasInstance() || !Networking.IsNetworkSettled ||
                !Utilities.IsValid(Networking.LocalPlayer) || lastFrame == Time.frameCount ||
                EditorApplication.timeSinceStartup < after) return;
            lastFrame = Time.frameCount;
            if (!guide)
            {
                guide = Object.FindObjectOfType<ToyosuParkGuide>();
                program = UdonSharpEditorUtility.GetBackingUdonBehaviour(guide);
            }
            if (!program || !program.HasDoneStart) return;
            if (phase == 0)
            {
                ClientSimMain.SpawnRemotePlayer("水辺の来訪者・甲");
                ClientSimMain.SpawnRemotePlayer("水辺の来訪者・乙");
            }
            else if (phase == 1)
            {
                var people = VRCPlayerApi.GetPlayers(new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()]);
                firstGuest = people.First(p => p.displayName == "水辺の来訪者・甲");
                secondGuest = people.First(p => p.displayName == "水辺の来訪者・乙");
                Place(firstGuest, guide.landings[0].position);
                Place(secondGuest, guide.landings[4].position);
                Press(4, 0);
            }
            else if (phase >= 2 && phase <= 7)
            {
                int here = phase - 2;
                VerifyArrival(here);
                int[] totals = { 1, 0, 0, 0, 1, 0 };
                totals[here]++;
                VerifyCounts(totals);
                if (here < 5) Press(here, here + 1);
                else
                {
                    Place(firstGuest, guide.landings[5].position);
                    Place(secondGuest, new Vector3(-400f, 2f, 0));
                }
            }
            else if (phase == 8)
            {
                VerifyCounts(new[] { 0, 0, 0, 0, 0, 2 });
                ClientSimMain.RemovePlayer(firstGuest);
                Press(5, 0);
            }
            else if (phase == 9)
            {
                VerifyArrival(0);
                VerifyCounts(new[] { 1, 0, 0, 0, 0, 0 });
                for (int i = VRCPlayerApi.GetPlayerCount(); i < 64; i++)
                    ClientSimMain.SpawnRemotePlayer("湾岸の団体客" + i.ToString("00"));
            }
            else if (phase == 10)
            {
                if (VRCPlayerApi.GetPlayerCount() != 64) return;
                var people = VRCPlayerApi.GetPlayers(new VRCPlayerApi[64]);
                foreach (var other in people)
                    if (!other.isLocal) Place(other, guide.landings[1].position);
                Press(0, 1);
            }
            else
            {
                VerifyArrival(1);
                VerifyCounts(new[] { 0, 64, 0, 0, 0, 0 });
                Debug.Log("水辺案内の実ボタンで全６地点を巡回して出発点へ戻りました。遠隔参加者の移動・退出、区画外、現在地印、同一区画の64人表示をClientSimで確認しました。");
                Finish(0);
                return;
            }
            phase++;
            after = EditorApplication.timeSinceStartup + 1.4;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Finish(1);
        }
    }

    /// <summary>
    /// 案内所に置いたボタンの保存済み入力イベントを発火します。
    /// 引数 from・to（int）は出発と到着の区画番号です。返り値はありません（void）。
    /// </summary>
    static void Press(int from, int to)
    {
        Button button = guide.landings[from].parent.GetComponentsInChildren<Button>(true)[to];
        if (!button.interactable) throw new InvalidDataException("目的地への操作が有効になっていません。");
        button.onClick.Invoke();
    }

    /// <summary>
    /// 模擬の遠隔参加者をSDKの位置情報に反映される経路で移動します。
    /// 引数 who（VRCPlayerApi）は参加者、feet（Vector3）は足元座標です。返り値はありません（void）。
    /// </summary>
    static void Place(VRCPlayerApi who, Vector3 feet)
    {
        var sim = who.GetClientSimPlayer();
        var controller = sim.GetPlayerController();
        if (controller != null) controller.Teleport(feet, Quaternion.identity, false);
        else sim.transform.position = feet;
    }

    /// <summary>
    /// SDKの足元と地図の現在地印が実際に同じ地点へ移ったことを調べます。
    /// 引数 area（int）は到着区画番号です。返り値はありません（void）。
    /// </summary>
    static void VerifyArrival(int area)
    {
        Vector3 feet = Networking.LocalPlayer.GetPosition();
        if (Vector3.Distance(feet, guide.landings[area].position) > .55f)
            throw new InvalidDataException("ボタンで案内所に到着できません。区画 " + area + "、位置 " + feet);
        Vector2 flat = new Vector2(feet.x, feet.z);
        var expected = new Vector2((Vector2.Dot(flat, guide.mapRight) - guide.mapLeft) * guide.mapScale,
            (Vector2.Dot(flat, guide.mapUp) - guide.mapTop) * guide.mapScale);
        foreach (var marker in guide.markers)
            if (!marker.gameObject.activeSelf || Vector2.Distance(marker.anchoredPosition, expected) > .4f)
                throw new InvalidDataException("転移後の現在地印が地図の座標と違います。");
        if (!guide.floatingSigns[area].gameObject.activeSelf || !guide.boardFaces[area].enabled)
            throw new InvalidDataException("到着した区画の地図または浮遊人数が表示されていません。");
    }

    /// <summary>
    /// 各区画の期待人数を、案内板・図中の表示と現地の浮遊表示から読み取ります。
    /// 引数 totals（int[]）は各区画の人数です。返り値はありません（void）。
    /// </summary>
    static void VerifyCounts(int[] totals)
    {
        for (int area = 0; area < totals.Length; area++)
        {
            string value = totals[area] + "人";
            for (int board = 0; board < totals.Length; board++)
                if (guide.boardCounts[board * 6 + area].text != value || guide.mapCounts[board * 6 + area].text != value)
                    throw new InvalidDataException("図面上の人数が一致しません。案内板 " + board + "、区画 " + area + "、期待 " + value);
            if (guide.floatingCounts[area].text != "このエリアに " + totals[area] + " 人")
                throw new InvalidDataException("浮遊人数が一致しません。区画 " + area);
        }
    }

    /// <summary>
    /// 試験フックを解除し、対話画面またはバッチ実行を終了します。
    /// 引数 code（int）は終了コードです。返り値はありません（void）。
    /// </summary>
    static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseBool(Session);
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }

    // ----------------------------------------

    /// <summary>
    /// 歩道から案内板に近づいた視点と、文字が読める正面を保存シーンから撮影します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    public static void Photograph()
    {
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath);
        var service = Object.FindObjectOfType<ToyosuParkGuide>();
        Transform board = service.landings[2].parent;
        Camera camera = new GameObject("案内板の検証カメラ").AddComponent<Camera>();
        var texture = new RenderTexture(1600, 960, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 };
        try
        {
            Directory.CreateDirectory("Build");
            texture.Create();
            camera.targetTexture = texture;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .04f;
            camera.farClipPlane = 14000;
            Canvas.ForceUpdateCanvases();
            Vector3 center = board.position + Vector3.up * 1.49f;
            ToyosuWorld.Capture(camera, texture, center - board.forward * 2.65f + Vector3.up * .11f, center, 44,
                "転移と人数を示す水辺案内図");
            Vector3 approach = center - board.right * 5.6f - board.forward * 3.2f + Vector3.up * .16f;
            Vector3 forwardPath = center + board.right * 1.6f - board.forward * 1.2f;
            ToyosuWorld.Capture(camera, texture, approach, forwardPath, 54, "遊歩道の陸側にある水辺案内所");
        }
        finally
        {
            camera.targetTexture = null;
            RenderTexture.active = null;
            Object.DestroyImmediate(camera.gameObject);
            texture.Release();
            Object.DestroyImmediate(texture);
        }
    }
}

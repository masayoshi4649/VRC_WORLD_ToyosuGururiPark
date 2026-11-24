using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UdonSharpEditor;
using VRC.SDK3.ClientSim;
using VRC.SDKBase;
using VRC.Udon;
using Station = VRC.SDK3.Components.VRCStation;

public static class ToyosuSeatTrial
{
    private const string ActiveKey = "豊洲ぐるり公園.着席試遊";
    private const string ScenePath = "Assets/Toyosu/豊洲ぐるり公園.unity";
    private static Station[] stations;
    private static int index;
    private static int phase;
    private static int lastFrame = -1;

    /// <summary>
    /// 完成シーンでクライアントシミュレーターを起動し、各席の選択・着席維持・離席を試す。
    /// 引数はない。返り値はない（void）。バッチ実行の終了コードは成功時０、失敗時１。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/全段の全席で入退席を試す")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("停止中のエディターから試遊を開始してください。");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetBool(ActiveKey, true);
        SessionState.SetFloat(ActiveKey + ".開始", (float)EditorApplication.timeSinceStartup);
        Register();
        EditorApplication.EnterPlaymode();
    }

    /// <summary>
    /// ローカル試験シーンだけに、実際の座位の骨と板の距離を測る観測器を配置します。
    /// 引数は複製したシーン（Scene）です。返り値はありません。
    /// </summary>
    internal static void Attach(Scene scene)
    {
        var array=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Station>()).OrderBy(k=>k.name).ToArray();
        ToyosuTerrace.VerifySeatLayout(array.Select(s=>s.transform));
        var tester=new GameObject("実機の座位計測");SceneManager.MoveGameObjectToScene(tester,scene);
        var witness=tester.AddUdonSharpComponent<ToyosuAvatarSeatWitness>();
        witness.chairs=new VRC.SDKBase.VRCStation[]{array[array.Length/7],array[array.Length/2],array[array.Length*6/7]};
        UdonSharpEditorUtility.CopyProxyToUdon(witness);
    }

    // ----------------------------------------
    /// <summary>
    /// 再生開始時のドメイン再読み込みをまたいで試遊の監視を再開する。
    /// 引数はない。返り値はない（void）。
    /// </summary>
    [InitializeOnLoadMethod]
    private static void Register()
    {
        if (!SessionState.GetBool(ActiveKey, false)) return;
        stations = null;
        index = phase = 0;
        lastFrame = -1;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    // ----------------------------------------
    /// <summary>
    /// プレイヤーと各椅子のＵｄｏｎの準備を待ち、フレームを分けてシミュレーターを操作する。
    /// 引数はない。返り値はない（void）。
    /// </summary>
    private static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".開始", 0) > 120+ToyosuTerrace.SeatLayout.Count*.9f)
                throw new TimeoutException("シミュレーターの試遊が制限時間を超えました。対象席 " + (index + 1));
            if (!EditorApplication.isPlaying || !ClientSimMain.HasInstance() ||
                !Networking.IsNetworkSettled || Networking.LocalPlayer == null) return;
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;

            if (stations == null)
            {
                stations = UnityEngine.Object.FindObjectsOfType<Station>().OrderBy(s => s.name).ToArray();
                ToyosuTerrace.VerifySeatLayout(stations.Select(s=>s.transform));
            }
            var station = stations[index];
            if (!station.GetComponent<UdonBehaviour>().HasDoneStart) return;
            TrialFrame(station, Networking.LocalPlayer);
        }
        catch (Exception problem)
        {
            Debug.LogException(problem);
            Finish(1);
        }
    }

    // ----------------------------------------
    /// <summary>
    /// 離席先からの視線で選択し、着席中の位置と正面、移動入力による解放と着地位置を検証する。
    /// 引数 station（Station）は両方の基準点を持つ席、player（VRCPlayerApi）は仮想のローカルプレイヤー。
    /// 返り値はない（void）。観測した状態が異なる場合は例外を送出する。
    /// </summary>
    private static void TrialFrame(Station station, VRCPlayerApi player)
    {
        var client = player.GetClientSimPlayer();
        var handler = client.GetStationHandler();
        var exit = station.stationExitPlayerLocation;
        var enter = station.stationEnterPlayerLocation;
        var helper = station.GetComponent<ClientSimStationHelper>();
        if (phase == 0)
        {
            player.TeleportTo(exit.position, Quaternion.LookRotation(-enter.forward));
            phase++;
            return;
        }
        if (phase == 1)
        {
            var trigger = station.GetComponent<BoxCollider>();
            var origin = player.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            var aim = trigger.transform.TransformPoint(trigger.center) - origin;
            var hits = Physics.RaycastAll(origin, aim.normalized, aim.magnitude + .03f, ~0, QueryTriggerInteraction.Collide);
            var hit = hits.Where(h => h.collider == trigger).OrderBy(h => h.distance).FirstOrDefault();
            if (hit.collider == null || hits.Any(h => h.distance < hit.distance - .002f &&
                h.collider.gameObject.scene == station.gameObject.scene &&
                h.collider.GetComponentInParent<ClientSimPlayer>() == null &&
                (!h.collider.isTrigger || h.collider.GetComponent<UdonBehaviour>() != null)))
                throw new InvalidOperationException(station.name + " の着席判定に正面から視線が届きません。");

            var input = new ClientSimInteractManager(client.GetTrackingProvider(), client.pickupData);
            if (input.Interact(station.gameObject, hit.distance).Count == 0)
                throw new InvalidOperationException(station.name + " に標準の選択入力が届きません。");
            phase++;
            return;
        }

        // ----------------------------------------
        if (helper.GetCurrentSittingPlayer() != player || handler.GetCurrentStation()?.GetStation() != station ||
            !handler.IsLockedInStation() || Vector3.Distance(player.GetPosition(), enter.position) > .025f ||
            Vector3.Angle(player.GetRotation() * Vector3.forward, enter.forward) > 1f)
            throw new InvalidOperationException(station.name + " で着席の維持・向き・位置を確認できません。");
        if (!handler.CanPlayerMove(1) || handler.InStation() || helper.IsOccupied() ||
            Vector3.Distance(player.GetPosition(), exit.position) > .04f)
            throw new InvalidOperationException(station.name + " の通常の離席操作・移動先を確認できません。");
        phase = 0;
        if (++index < stations.Length) return;
        Debug.Log($"着席試遊に合格しました。全{stations.Length}席で視線の到達、Ｕｄｏｎ選択、着席維持、移動入力による離席を確認しました。");
        Finish(0);
    }

    // ----------------------------------------
    /// <summary>
    /// 試遊を止めて監視を解除し、バッチでは結果を呼び出し元へ伝える。
    /// 引数 code（int）はプロセスの終了コード。返り値はない（void）。
    /// </summary>
    private static void Finish(int code)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseBool(ActiveKey);
        SessionState.EraseFloat(ActiveKey + ".開始");
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }
}


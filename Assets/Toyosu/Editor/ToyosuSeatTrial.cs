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
        witness.chairs=new VRC.SDKBase.VRCStation[]{
            array.First(s=>s.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal)),
            array.First(s=>s.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal)),
            array.First(s=>s.name.StartsWith(ToyosuShoreStructures.SeatPrefix,StringComparison.Ordinal)),
            array.First(s=>s.name.StartsWith(ToyosuCafeSeats.Prefix,StringComparison.Ordinal)),
            array.First(s=>!s.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal) &&
                !s.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal) &&
                !s.name.StartsWith(ToyosuShoreStructures.SeatPrefix,StringComparison.Ordinal) &&
                !s.name.StartsWith(ToyosuCafeSeats.Prefix,StringComparison.Ordinal))};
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
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(ActiveKey + ".開始", 0) > 160+(stations==null ? 500 : stations.Length)*.9f)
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
    /// <summary>操作の起点はアバターの目、向きは対象の座板です。選択・遮蔽・距離は公式のレイキャスターに渡します。</summary>
    private sealed class SeatRay : IClientSimRayProvider
    {
        internal Ray Eye;
        /// <summary>
        /// 両眼中央から座面へ向かう光線を返します。
        /// 引数はありません。返り値は実際の選択方向（Ray）です。
        /// </summary>
        public Ray GetRay() => Eye;
    }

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
            var input=new ClientSimInteractManager(client.GetTrackingProvider(),client.pickupData);
            using(var events=new ClientSimEventDispatcher())
            using(var layers=new ClientSimInteractiveLayerProvider(events))
            {
                var ray=new SeatRay{Eye=new Ray(origin,aim.normalized)};
                var hit=new ClientSimRaycaster(ray,layers,input).CheckForInteracts();
                bool bench=station.name.StartsWith(ToyosuPromenadeFixtures.BenchSeatPrefix,StringComparison.Ordinal)
                    || station.name.StartsWith(ToyosuPromenadeFixtures.PicnicPrefix,StringComparison.Ordinal);
                bool cafe=station.name.StartsWith(ToyosuCafeSeats.Prefix,StringComparison.Ordinal);
                string action=cafe ? "椅子に座る" : bench ? "ベンチに座る" : "腰掛ける";
                if(hit.hitObject!=station.gameObject || hit.interactable==null ||
                    hit.interactable.GetInteractText()!=action ||
                    Vector3.Distance(hit.interactable.GetInteractTextPlacement(),station.transform.position)>1.0f)
                    throw new InvalidOperationException(station.name+" の座板に標準ポインターの選択表示が出ません。選択物="+hit.hitObject);
                if(input.Interact(hit.hitObject,hit.distance).Count==0)
                    throw new InvalidOperationException(station.name + " に標準の選択入力が届きません。");
            }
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


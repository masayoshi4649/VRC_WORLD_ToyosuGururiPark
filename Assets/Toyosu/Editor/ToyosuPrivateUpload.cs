using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using VRC.Core;
using VRC.SDK3.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

/// <summary>
/// 検証済みの公園を新しい自分用ワールドとして登録し、同じ登録の再実行時は結果を照合します。
/// </summary>
public static partial class ToyosuPrivateUpload
{
    private const string ScenePath = "Assets/Toyosu/豊洲ぐるり公園.unity";
    private const string LocalBundle = "Build/豊洲ぐるり公園.vrcw";
    private const string LocalReceipt = "Build/ローカル検証.json";
    private const string Report = "Build/非公開アップロード.json";
    private const string Thumbnail = "Build/夜のベンチ.png";
    private const string WorldDescription = "富士見橋手前から豊洲公園まで、約2.3kmの夜の遊歩道を歩けます。PCはEキー、VRは両手を空けて左右のグリップを同時に長押しすると、公園全体の地図が開きます。地図上で人数を見て、行きたい場所を直接押すと移動できます。\n" +
        "水辺のベンチや橋下の段席に座って東京湾の夜景を眺められます。" +
        "テント内の音声は隔離されます。\n\n" +
        "Created By KUSOPANDA\nhttps://github.com/masayoshi4649/VRC_WORLD_ToyosuGururiPark";
    private enum SdkOperation { CreatePrivate, Update, Publish }
    private static bool running;

    /// <summary>
    /// 通常の Unity エディターから SDK の画面を表示し、ログイン完了後に非公開登録を開始します。
    /// 引数はありません。返り値は void 型です。コマンドラインの -executeMethod から呼び出せます。
    /// </summary>
    public static void OpenSdkAndUpload()
    {
        if (Application.isBatchMode)
            throw new InvalidOperationException("認証と権利確認の画面を表示するため、通常の Unity で起動してください。");
        EditorApplication.delayCall += () => OpenInteractivePanel(SdkOperation.CreatePrivate);
    }

    /// <summary>
    /// 公式アカウント画面で保存済みセッションを復元し、必要な場合は本人のログインを待ちます。
    /// 引数 operation（SdkOperation）は新規登録、通常更新、既存ワールド公開の指定です。返り値はありません（void）。
    /// </summary>
    private static async void OpenInteractivePanel(SdkOperation operation)
    {
        try
        {
            if (running || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            WorldBuilderSessionState.WorldPlatforms = new List<BuildTarget> { BuildTarget.StandaloneWindows64 };
            if (SceneManager.GetActiveScene().path != ScenePath || SceneManager.sceneCount != 1)
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel"))
                throw new InvalidOperationException("VRChat SDK のコントロールパネルを開けません。");

            double deadline = EditorApplication.timeSinceStartup + 90;
            while (VRCSdkControlPanel.window == null ||
                   VRCSdkControlPanel.window.rootVisualElement.Q<IMGUIContainer>() == null)
            {
                if (EditorApplication.timeSinceStartup >= deadline)
                    throw new TimeoutException("VRChat SDK のコントロールパネルの初期化を確認できません。");
                await Task.Delay(200);
            }
            var panel = VRCSdkControlPanel.window;
            panel.Focus();
            // SDK の InitAccount は保存済み資格情報の読込と本人アカウントの照会を実行します。
            VRCSdkControlPanel.InitAccount();
            Debug.Log("VRChat SDK のアカウント画面でログイン完了を待っています。");
            while (!APIUser.IsLoggedIn || APIUser.CurrentUser == null || string.IsNullOrEmpty(APIUser.CurrentUser.id))
            {
                if (!panel) return;
                await Task.Delay(300);
            }
            // SDK がログインイベントの後にビルダータブを表示する更新を待ちます。
            await Task.Delay(600);
            if (!panel) return;
            if (operation == SdkOperation.CreatePrivate) Upload();
            else await UpdateExisting(operation == SdkOperation.Publish);
        }
        catch (Exception exception)
        {
            Debug.LogError("VRChat SDK のワールド操作を完了できませんでした。" + exception.Message);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// SDK にログイン済みの本人のアカウントに、定員64人の非公開ワールドを新規作成します。
    /// 引数はありません。返り値は void 型です。バッチ処理では照合成功時に終了コード 0 を返します。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/自分用ワールドを新規アップロード")]
    public static async void Upload()
    {
        if (running) return;
        running = true;
        int exitCode = 1;
        var previousType = VRC_SdkBuilder.ActiveBuildType;
        try
        {
            Directory.CreateDirectory("Build");
            using (var guard = new FileStream("Build/非公開アップロード.lock", FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None))
            {
                if (APIUser.CurrentUser == null || string.IsNullOrEmpty(APIUser.CurrentUser.id))
                    throw new InvalidOperationException("VRChat SDK のログインを完了してから実行してください。");
                string owner = APIUser.CurrentUser.id;
                JObject prior = File.Exists(Report) ? JObject.Parse(File.ReadAllText(Report)) : null;
                if (prior != null && (string)prior["状態"] != "送信前の停止")
                {
                    await VerifyRemote(prior, owner);
                }
                else
                {
                    if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder))
                        throw new InvalidOperationException("VRChat SDK のビルドパネルを開いてください。");
                    if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                        throw new InvalidOperationException("Windows 64ビットのワールドを選択してください。");
                    if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                    if (SceneManager.GetActiveScene().path != ScenePath || SceneManager.sceneCount != 1)
                        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                    var pipeline = CurrentPipeline();
                    if (!string.IsNullOrWhiteSpace(pipeline.blueprintId))
                        throw new InvalidOperationException("このシーンには既存のワールドIDが設定されています。");
                    if (!File.Exists(Thumbnail) || !File.Exists(LocalBundle) || !File.Exists(LocalReceipt))
                        throw new InvalidDataException("ローカルビルドの検証記録、バンドル、サムネイルを確認してください。");
                    var receipt = JObject.Parse(File.ReadAllText(LocalReceipt));
                    if ((string)receipt["シーン"] != ScenePath ||
                        (string)receipt["依存関係"] != AssetDatabase.GetAssetDependencyHash(ScenePath).ToString() ||
                        (string)receipt["バンドル照合値"] != ToyosuLocalBuild.BundleHash(LocalBundle))
                        throw new InvalidDataException("シーンかバンドルがローカル検証時から変更されています。");
                    if (!builder.IsValidBuilder(out string error)) throw new InvalidDataException(error);
                    await CreatePrivateWorld(builder, owner, receipt);
                }
                exitCode = 0;
            }
        }
        catch (Exception e)
        {
            Debug.LogError("非公開ワールドの登録または照合を完了できませんでした。" + e.Message);
        }
        finally
        {
            VRC_SdkBuilder.ActiveBuildType = previousType;
            running = false;
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// SDK の新規登録を一度だけ実行し、SDK 発行のワールドIDと送信段階を保存します。
    /// 引数 builder（IVRCSdkWorldBuilderApi 型）は公式ビルダー、owner（string 型）は認証ユーザーID、
    /// receipt（JObject 型）は照合済みローカルビルドの記録です。返り値は Task 型の非同期処理です。
    /// </summary>
    private static async Task CreatePrivateWorld(IVRCSdkWorldBuilderApi builder, string owner, JObject receipt)
    {
        var report = new JObject
        {
            ["状態"] = "SDKの確認・ビルド中", ["シーン"] = ScenePath, ["期待する公開範囲"] = "private",
            ["設定定員"] = 64, ["ローカル検証"] = receipt, ["開始日時"] = DateTimeOffset.UtcNow.ToString("o")
        };
        StoreReport(report);
        bool uploadStarted = false;
        string allocatedId = null;
        EventHandler starts = (sender, args) =>
        {
            uploadStarted = true;
            report["状態"] = "送信中";
            report["ワールドID"] = CurrentPipeline().blueprintId;
            StoreReport(report);
        };
        EventHandler<string> completed = (sender, id) =>
        {
            report["状態"] = "SDK送信完了";
            report["ワールドID"] = id;
            StoreReport(report);
        };
        builder.OnSdkUploadStart += starts;
        builder.OnSdkUploadSuccess += completed;
        try
        {
            var world = new VRCWorld
            {
                Name = "豊洲ぐるり公園の夜",
                Description = WorldDescription,
                Tags = new List<string>(), ReleaseStatus = "private", Capacity = 64, RecommendedCapacity = 64
            };
            VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Publish;
            var pipelineAtStart = CurrentPipeline();
            // SDK が確認画面の間も新規IDを保持する、対象プラットフォームを指定した公式経路を使用します。
            var operation = builder.BuildAndUploadMultiPlatform(world, thumbnailPath: Path.GetFullPath(Thumbnail));
            while (!operation.IsCompleted && pipelineAtStart && string.IsNullOrEmpty(pipelineAtStart.blueprintId))
                await Task.WhenAny(operation, Task.Delay(100));
            allocatedId = pipelineAtStart != null ? pipelineAtStart.blueprintId : null;
            if (!string.IsNullOrWhiteSpace(allocatedId))
            {
                report["ワールドID"] = allocatedId;
                StoreReport(report);
            }
            await operation;
            if (!uploadStarted)
                throw new InvalidOperationException("SDK からアップロード開始が通知されませんでした。");
            await VerifyRemote(report, owner);
        }
        catch
        {
            if (!uploadStarted)
            {
                // 新規作成に失敗したビルドでは、SDK が割り当てた未送信のIDがシーンに残ることがあります。
                // この呼出しの開始時に保存済みの対象シーンが空IDであることを検証済みです。
                if (SceneManager.GetActiveScene().path == ScenePath)
                {
                    var pipeline = CurrentPipeline();
                    if (!string.IsNullOrEmpty(allocatedId) && pipeline.blueprintId == allocatedId)
                    {
                        pipeline.blueprintId = "";
                        EditorUtility.SetDirty(pipeline);
                        EditorSceneManager.SaveScene(pipeline.gameObject.scene);
                    }
                }
                report["状態"] = "送信前の停止";
                StoreReport(report);
            }
            throw;
        }
        finally
        {
            builder.OnSdkUploadStart -= starts;
            builder.OnSdkUploadSuccess -= completed;
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 記録済みIDをサーバーで再取得し、所有者・非公開・定員・Windows版を照合して記録します。
    /// 引数 report（JObject 型）は送信記録、owner（string 型）は現在の認証ユーザーIDです。
    /// 返り値は Task 型です。この処理からワールドを再送信することはありません。
    /// </summary>
    private static async Task VerifyRemote(JObject report, string owner)
    {
        string id = (string)report["ワールドID"];
        if (string.IsNullOrEmpty(id) || !id.StartsWith("wrld_", StringComparison.Ordinal) ||
            !Guid.TryParseExact(id.Substring(5), "D", out _))
            throw new InvalidDataException("未確定の送信記録にワールドIDがありません。SDK の完了記録を確認してください。");
        if (report.Value<string>("シーン") != ScenePath)
            throw new InvalidDataException("アップロード記録の対象シーンが一致しません。");
        bool confirmedEarlier = report.Value<string>("状態") == "照合完了" && report.Value<string>("サーバーのID") == id &&
                                report.Value<bool>("本人所有");
        var remote = await VRCApi.GetWorld(id, true);
        report["サーバーのID"] = remote.ID;
        report["公開範囲"] = remote.ReleaseStatus;
        report["最大人数"] = remote.Capacity;
        report["推奨人数"] = remote.RecommendedCapacity;
        report["本人所有"] = remote.AuthorId == owner;
        report["Windows版"] = !string.IsNullOrEmpty(remote.GetLatestAssetUrlForPlatform("standalonewindows"));
        report["照合日時"] = DateTimeOffset.UtcNow.ToString("o");
        if (remote.ID != id || remote.AuthorId != owner || (remote.ReleaseStatus != "private" && !(confirmedEarlier && remote.ReleaseStatus == "public")) ||
            remote.Capacity != 64 || remote.RecommendedCapacity != 64 || !(bool)report["Windows版"])
            throw new InvalidDataException("サーバーのワールドID、所有者、公開範囲、定員またはWindows版が一致しません。");

        if (SceneManager.GetActiveScene().path == ScenePath)
        {
            var pipeline = CurrentPipeline();
            if (string.IsNullOrEmpty(pipeline.blueprintId)) pipeline.blueprintId = id;
            if (pipeline.blueprintId != id)
                throw new InvalidDataException("現在のシーンとサーバーのワールドIDが一致しません。");
            EditorUtility.SetDirty(pipeline);
            if (!EditorSceneManager.SaveScene(pipeline.gameObject.scene))
                throw new IOException("ワールドID付きのシーンを保存できません。");
        }
        report["状態"] = "照合完了";
        report["URL"] = "https://vrchat.com/home/world/" + id;
        StoreReport(report);
        Debug.Log("本人所有のワールドと定員64人を確認しました。" + id + " " + remote.ReleaseStatus);
    }

    /// <summary>
    /// 現在の対象シーンに属するパイプライン管理コンポーネントを取得します。
    /// 引数はありません。返り値は PipelineManager 型です。
    /// </summary>
    private static PipelineManager CurrentPipeline()
    {
        return UnityEngine.Object.FindObjectsOfType<PipelineManager>(true)
            .Single(p => p.gameObject.scene.path == ScenePath);
    }

    /// <summary>
    /// 次の実行で送信中と完了を区別できるように、記録を一時ファイルから置換します。
    /// 引数 report（JObject 型）は保存する経過または結果、destination（string 型）は記録の保存先です。返り値は void 型です。
    /// </summary>
    private static void StoreReport(JObject report, string destination = Report)
    {
        string staged = destination + ".tmp";
        File.WriteAllText(staged, report.ToString(), new UTF8Encoding(false));
        if (File.Exists(destination)) File.Replace(staged, destination, null);
        else File.Move(staged, destination);
    }
}





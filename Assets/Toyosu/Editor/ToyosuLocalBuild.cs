using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Editor;
using VRC.SDK3.Components;
using VRC.SDKBase.Editor;
using VRC.Udon;

/// <summary>
/// 着席操作と足場を検査し、VRChat SDK で Windows 向けのローカルワールドを生成します。
/// </summary>
public static class ToyosuLocalBuild
{
    private const string ScenePath = "Assets/Toyosu/豊洲ぐるり公園.unity";
    private const string StationProgramGuid = "4715e20276be3b141a6a216230cab4e9";
    private const string Destination = "Build/豊洲ぐるり公園.vrcw";
    private static bool building;

    /// <summary>
    /// 保存済みのシーンを開き、着席・離席・スポーンの静的検査後にローカルビルドします。
    /// 引数はありません。返り値は void 型です。バッチ実行の終了コードは成功時 0、失敗時 1 です。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/ローカルワールドをビルド")]
    public static async void Build()
    {
        if (building) return;
        building = true;
        int exitCode = 1;
        var previous = VRCSdkControlPanel.window;
        VRCSdkControlPanel temporary = null;
        var previousBuildType = VRC_SdkBuilder.ActiveBuildType;
        try
        {
            if (!File.Exists(ScenePath))
                throw new FileNotFoundException("ワールドシーンが見つかりません。", ScenePath);
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Windows 64ビットをビルド対象に設定してください。");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!UpdateLayers.AreLayersSetup()) UpdateLayers.SetupEditorLayers();
            if (!UpdateLayers.IsCollisionLayerMatrixSetup()) UpdateLayers.SetupCollisionLayerMatrix();
            ValidateStations();
            ToyosuBoundaryTrial.Verify();
            ToyosuShowPanel.VerifyWestAccess();
            ToyosuParkGuideTrial.Verify();
            ToyosuSkyline.VerifyPort();
            ToyosuBridgeUndersides.Verify();
            ToyosuShoreStructures.Verify();
            AssetDatabase.SaveAssets();

            // ----------------------------------------

            if (previous == null)
            {
                temporary = ScriptableObject.CreateInstance<VRCSdkControlPanel>();
                temporary.hideFlags = HideFlags.HideAndDontSave;
            }
            if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder))
                throw new InvalidOperationException("VRChat SDK のワールドビルダーを取得できません。");
            if (!builder.IsValidBuilder(out string reason))
                throw new InvalidOperationException("VRChat SDK のシーン検査に失敗しました。" + reason);
            VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Test;
            string path = await builder.Build();
            StoreBundle(path);
            var receipt = new JObject { ["シーン"] = ScenePath, ["依存関係"] = AssetDatabase.GetAssetDependencyHash(ScenePath).ToString(),
                ["バンドル照合値"] = BundleHash(Destination) };
            File.WriteAllText("Build/ローカル検証.json", receipt.ToString(), new UTF8Encoding(false));
            Debug.Log("ローカルワールドを保存しました。" + Path.GetFullPath(Destination));
            exitCode = 0;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
        finally
        {
            VRC_SdkBuilder.ActiveBuildType = previousBuildType;
            if (temporary != null) UnityEngine.Object.DestroyImmediate(temporary);
            if (previous != null) VRCSdkControlPanel.window = previous;
            building = false;
            if (Application.isBatchMode) EditorApplication.Exit(exitCode);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// SDK の椅子操作グラフ、触れられるトリガー、個別の着席位置、各離席先とスポーンの足場を照合します。
    /// 引数はありません。返り値は void 型です。検査に失敗すると例外を送出します。
    /// </summary>
    private static void ValidateStations()
    {
        Physics.SyncTransforms();
        var stations = UnityEngine.Object.FindObjectsOfType<VRCStation>();
        var descriptors = UnityEngine.Object.FindObjectsOfType<VRCSceneDescriptor>();
        if (descriptors.Length != 1)
            throw new InvalidDataException("公開範囲に１つのシーン記述子が必要です。");
        ToyosuTerrace.VerifySeatLayout(stations.Select(s=>s.transform));
        var spawns = descriptors[0].spawns;
        if (spawns == null || spawns.Length == 0)
            throw new InvalidDataException("スポーン位置を確認できません。");
        foreach (Transform spawn in spawns)
        {
            if (spawn == null) throw new InvalidDataException("未設定のスポーン位置があります。");
            CheckFloor(spawn.position, spawn.name, 2f);
        }
        foreach (var station in stations)
        {
            var area = station.GetComponent<BoxCollider>();
            var interaction = station.GetComponent<UdonBehaviour>();
            Transform seat = station.stationEnterPlayerLocation;
            Transform exit = station.stationExitPlayerLocation;
            if (!station.enabled || !station.seated || station.disableStationExit || !seat || !exit ||
                area == null || !area.enabled || !area.isTrigger ||
                interaction == null || !interaction.enabled || interaction.proximity <= 0 ||
                AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(interaction.programSource)) != StationProgramGuid)
                throw new InvalidDataException(station.name + " の着席操作、トリガーまたは退出設定を確認してください。");
            var fit=station.GetComponent<ToyosuSeatFit>();
            if(!fit || fit.enter!=seat || Vector3.Distance(fit.restingPosition,seat.localPosition)>.001f)
                throw new InvalidDataException(station.name+" の体格別座高・奥行き補正が未接続です。");
            CheckSeatSurface(seat.position, area, station.name);
            CheckFloor(exit.position, station.name + " の離席先", 1.1f);
        }
        int places = stations.Select(s => s.stationEnterPlayerLocation.position).Distinct().Count();
        if (places != stations.Length)
            throw new InvalidDataException("複数のステーションが同じ着席位置を共有しています。");
        Debug.Log("着席・離席の設定と足場を " + places + " 席、スポーンを " + spawns.Length + " 箇所確認しました。");
    }

    /// <summary>
    /// SDK の着席用足元原点の上にある実座面を検出し、操作用トリガーと位置を照合します。
    /// 引数 feet（Vector3 型）は足元原点、area（BoxCollider 型）は操作判定、label（string 型）は座席名です。
    /// 返り値は void 型です。高さまたは操作判定の位置が一致しない場合は例外を送出します。
    /// </summary>
    private static void CheckSeatSurface(Vector3 feet, BoxCollider area, string label)
    {
        bool surface = Physics.Raycast(feet + Vector3.up * .8f, Vector3.down, out var hit, .8f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float seatHeight = surface ? hit.point.y - feet.y : 0;
        if (!surface || hit.normal.y < .8f || Mathf.Abs(seatHeight - .405f) > .033f)
            throw new InvalidDataException(label + " の足元原点と物理座面の高さ差が合いません。" + seatHeight + "m");
        if(!Physics.Raycast(hit.point+area.transform.forward*.30f+Vector3.up*.14f,Vector3.down,out var step,.9f,
            Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) || hit.point.y-step.point.y<.26f)
            throw new InvalidDataException(label+" の膝下に蹴込みの落差が確保されていません。");
        Vector3 touch = hit.point + Vector3.up * .03f;
        if ((area.ClosestPoint(touch) - touch).sqrMagnitude > .001f)
            throw new InvalidDataException(label + " の物理座面に着席操作判定がありません。");
    }

    /// <summary>
    /// 位置の直下に上を向いた移動可能な床面があることを物理判定で確認します。
    /// 引数 point（Vector3 型）は確認位置、label（string 型）は対象名、distance（float 型）は許容落差です。
    /// 返り値は void 型です。足場がない場合は例外を送出します。
    /// </summary>
    private static void CheckFloor(Vector3 point, string label, float distance)
    {
        bool floor = Physics.Raycast(point + Vector3.up * .25f, Vector3.down, out var hit, distance + .25f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (!floor || hit.normal.y < .55f)
            throw new InvalidDataException(label + " の直下に歩ける床がありません。" + point);
    }

    // ----------------------------------------

    /// <summary>
    /// 完成したバンドルの照合値をストリームで計算します。
    /// 引数 path（string 型）は対象ファイルです。返り値は string 型の SHA-256 です。
    /// </summary>
    internal static string BundleHash(string path)
    {
        using (var input = File.OpenRead(path))
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    /// <summary>
    /// SDK の出力の署名を検査し、完全に複製できたワールドファイルを保存先に反映します。
    /// 引数 source（string 型）は SDK が返したバンドルファイルのパスです。返り値は void 型です。
    /// </summary>
    private static void StoreBundle(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
            throw new InvalidDataException("SDK からビルド済みファイルが返りませんでした。");
        using (var reader = new BinaryReader(File.OpenRead(source)))
            if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "UnityFS\0")
                throw new InvalidDataException("ワールドのアセットバンドル署名を確認できません。");
        string dest = Path.GetFullPath(Destination);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        string staged = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staged);
            File.SetLastWriteTimeUtc(staged, DateTime.UtcNow);
            if (File.Exists(dest)) File.Replace(staged, dest, null);
            else File.Move(staged, dest);
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
        }
    }
}





using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Editor;
using VRC.SDKBase;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

public static partial class ToyosuPrivateUpload
{
    private const string UpdateReport = "Build/非公開更新.json";
    private const string SignatureCache = "Library/豊洲更新の署名.json";
    private const string PendingBundle = "Library/豊洲更新の送信待ち.vrcw";
    private const string SdkBuildPath = "VRC.SDK3.Editor_patToLastBuild";
    private const string SdkBuildSignature = "VRC.SDK3.Editor_worldSignatureLastBuild";

    /// <summary>
    /// 通常エディターで、登録済みの公園を同じＩＤのまま更新する経路を起動する。
    /// 引数はない。コマンドラインの -toyosuWorldId に照合対象のＩＤを任意で指定できる。返り値はない（void）。
    /// </summary>
    public static void OpenSdkAndUpdate()
    {
        if (Application.isBatchMode)
            throw new InvalidOperationException("公式の権利確認画面を表示できる通常のUnityで起動してください。");
        EditorApplication.delayCall += () => OpenInteractivePanel(SdkOperation.Update);
    }

    // ----------------------------------------
    /// <summary>
    /// 同じ登録記録とシーンが指すワールドを更新し、新旧のWindowsファイル版を実際のサーバーで検証する。
    /// 引数 publish（bool）はバンドルと説明文の照合後に既存ワールドを公開する指定。返り値（Task）は更新と検証を含む非同期処理。
    /// </summary>
    private static async Task UpdateExisting(bool publish)
    {
        if (running) return;
        running = true;
        var oldType = VRC_SdkBuilder.ActiveBuildType;
        try
        {
            using (new FileStream("Build/非公開アップロード.lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                var identity = JObject.Parse(File.ReadAllText(Report));
                string id = identity.Value<string>("ワールドID");
                string owner = APIUser.CurrentUser?.id;
                if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrEmpty(id) ||
                    !id.StartsWith("wrld_", StringComparison.Ordinal) || !Guid.TryParseExact(id.Substring(5), "D", out _) ||
                    identity.Value<string>("サーバーのID") != id || identity.Value<string>("シーン") != ScenePath ||
                    identity.Value<string>("状態") != "照合完了" || !identity.Value<bool>("本人所有"))
                    throw new InvalidDataException("認証済みアカウントまたは既存ワールドの照合記録を確認してください。");
                string[] args = Environment.GetCommandLineArgs();
                int arg = Array.IndexOf(args, "-toyosuWorldId");
                if (arg >= 0 && (arg + 1 >= args.Length || args[arg + 1] != id))
                    throw new InvalidDataException("指定された対象ＩＤが、以前の登録記録に一致しません。");
                CheckUpdateTarget(id);
                var receipt = JObject.Parse(File.ReadAllText(LocalReceipt));
                if (receipt.Value<string>("シーン") != ScenePath ||
                    receipt.Value<string>("バンドル照合値") != ToyosuLocalBuild.BundleHash(LocalBundle))
                    throw new InvalidDataException("最新のシーンとローカルビルド検証記録が一致しません。");
                // 配信が完了した版の掲載情報だけを扱う場合、サーバーの署名済みファイルと検証記録を照合します。
                if (publish && Array.IndexOf(args, "-toyosuResumeListing") >= 0)
                {
                    await ApplyWorldListing(id, owner, receipt, true);
                    return;
                }
                if (receipt.Value<string>("依存関係") != AssetDatabase.GetAssetDependencyHash(ScenePath).ToString())
                    throw new InvalidDataException("現在のシーンをローカルビルドしてから配信を更新してください。");

                var before = await ReadWindowsVersion(id, owner);
                var prior = File.Exists(UpdateReport) ? JObject.Parse(File.ReadAllText(UpdateReport)) : null;
                if (prior != null && prior.Value<string>("ワールドID") != id)
                    throw new InvalidDataException("過去の更新記録が別のワールドを指しています。");
                bool sameBuild = prior != null && JToken.DeepEquals(prior["ローカル検証"], receipt);
                bool alreadyInstalled = false;
                if (prior != null && (sameBuild || prior.Value<string>("状態") != "照合完了"))
                {
                    bool recovered = await ReconcileUpdate(id, owner, before, prior);
                    alreadyInstalled = recovered && sameBuild;
                    if (recovered && !sameBuild) before = await ReadWindowsVersion(id, owner);
                }
                if (!alreadyInstalled)
                {
                    var update = sameBuild && prior.Value<string>("状態") != "照合完了" ? prior : new JObject
                    {
                        ["ワールドID"] = id, ["シーン"] = ScenePath, ["ローカル検証"] = receipt,
                        ["更新前"] = before.Proof(), ["開始日時"] = DateTimeOffset.UtcNow.ToString("o")
                    };
                    await PublishExisting(id, owner, before, update);
                }
                await ApplyWorldListing(id, owner, receipt, publish);
            }
        }
        finally
        {
            VRC_SdkBuilder.ActiveBuildType = oldType;
            running = false;
        }
    }

    /// <summary>
    /// 現行シーンに有効なＩＤが含まれ、対象がWindowsであることを確認する。
    /// 引数 id（string）は以前登録したＩＤ。返り値はない（void）。
    /// </summary>
    private static void CheckUpdateTarget(string id)
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64 ||
            SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != ScenePath ||
            SceneManager.GetActiveScene().isDirty || CurrentPipeline().blueprintId != id)
            throw new InvalidDataException("現在のシーン、パイプラインＩＤ、またはWindowsのビルド対象が一致しません。");
    }

    // ----------------------------------------
    private sealed class WindowsVersion
    {
        public VRCWorld World;
        public VRCFile File;
        public int Version;
        public VRCFile.VersionEntry Entry => File.Versions[Version];

        /// <summary>
        /// 期限付きURLを含めず、APIで読み取った版と内容の証跡をまとめる。
        /// 引数はない。返り値（JObject）はWindowsバンドルの照合記録。
        /// </summary>
        public JObject Proof() => new JObject
        {
            ["ファイルID"] = File.ID, ["ファイル版"] = Version, ["ワールド版"] = World.Version,
            ["MD5"] = Entry.File.MD5, ["バイト数"] = Entry.File.SizeInBytes,
            ["本人所有"] = true, ["公開範囲"] = World.ReleaseStatus, ["最大人数"] = World.Capacity,
            ["推奨人数"] = World.RecommendedCapacity, ["プラットフォーム"] = "standalonewindows"
        };
    }

    /// <summary>
    /// ワールドとファイルの両方を取得し、公開状態・定員・所有者と現在配信中の内容を照合する。
    /// 引数 id と owner（string）はワールドと本人のＩＤ。返り値（Task&lt;WindowsVersion&gt;）は現在配信されている版。
    /// </summary>
    private static async Task<WindowsVersion> ReadWindowsVersion(string id, string owner)
    {
        var world = await VRCApi.GetWorld(id, true);
        if (world.ID != id || APIUser.CurrentUser?.id != owner || world.AuthorId != owner ||
            (world.ReleaseStatus != "private" && world.ReleaseStatus != "public") || world.Capacity != 64 || world.RecommendedCapacity != 64)
            throw new InvalidDataException("更新対象のＩＤ、本人所有、有効な公開範囲、または定員64人を確認できません。");
        var address = world.GetLatestAssetUrlForPlatform("standalonewindows");
        if (!Uri.TryCreate(address, UriKind.Absolute, out var source))
            throw new InvalidDataException("Windows配信用のファイルを取得できません。");
        string fileId = ApiFile.ParseFileIdFromFileAPIUrl(address);
        if (string.IsNullOrEmpty(fileId) || !fileId.StartsWith("file_", StringComparison.Ordinal))
            throw new InvalidDataException("Windows版のファイルＩＤを確認できません。");
        var file = await VRCApi.Get<VRCFile>("file/" + fileId, forceRefresh: true);
        if (file.ID != fileId || file.OwnerId != owner || file.Versions == null)
            throw new InvalidDataException("配信ファイルの実際の版一覧を確認できません。");
        string[] segments = source.AbsolutePath.Trim('/').Split('/');
        int pos = Array.IndexOf(segments, fileId);
        int version = -1;
        if (pos >= 0 && pos + 1 < segments.Length) int.TryParse(segments[pos + 1], out version);
        if (version <= 0 || version >= file.Versions.Count)
            version = file.Versions.FindIndex(entry => entry?.File?.URL == address);
        if (version <= 0 || version >= file.Versions.Count || file.Versions[version] == null ||
            file.Versions[version].Deleted || file.Versions[version].File?.Status != "complete" ||
            string.IsNullOrEmpty(file.Versions[version].File.MD5))
            throw new InvalidDataException("ワールドが参照するWindowsファイルの完了版と照合値を確認できません。");
        return new WindowsVersion { World = world, File = file, Version = version };
    }

    // ----------------------------------------
    /// <summary>
    /// 通信中断後に既に反映された版を検出し、ファイルだけ送信済みの場合は同じ版への関連付けを再開する。
    /// 引数 id と owner（string）は対象と本人、current（WindowsVersion）は配信版、report（JObject）は前回の送信記録。
    /// 返り値（Task&lt;bool&gt;）は前回の内容をサーバー上で確認できたかどうか。
    /// </summary>
    private static async Task<bool> ReconcileUpdate(string id, string owner, WindowsVersion current, JObject report)
    {
        var baseline = (JObject)report["更新前"];
        if (baseline == null || baseline.Value<string>("ファイルID") != current.File.ID)
            throw new InvalidDataException("前回記録と現在のWindowsファイルＩＤが一致しません。");
        string expected = report.Value<string>("送信MD5");
        int start = baseline.Value<int>("ファイル版");
        long size = report.Value<long>("送信バイト数");
        if (!string.IsNullOrEmpty(expected) && current.Version >= start &&
            current.Entry.File.MD5 == expected && current.Entry.File.SizeInBytes == size)
        {
            CompleteUpdate(current, report);
            return true;
        }
        if (current.Version != start || current.Entry.File.MD5 != baseline.Value<string>("MD5"))
            throw new InvalidDataException("記録外のWindows版に切り替わっています。自動の再送信を停止しました。");
        int latest = current.File.GetLatestVersion();
        if (latest <= current.Version || string.IsNullOrEmpty(expected)) return false;
        var orphan = current.File.Versions[latest];
        if (orphan == null || orphan.Deleted) return false;
        if (orphan.File?.MD5 != expected || orphan.File.SizeInBytes != size)
            throw new InvalidDataException("本人の更新記録と異なる内容の未反映ファイルがあります。");
        if (orphan.File.Status != "complete" || orphan.Signature?.Status != "complete") return false;
        var signed = JObject.Parse(File.ReadAllText(SignatureCache));
        if (signed.Value<string>("ワールドID") != id || signed.Value<string>("送信MD5") != expected)
            throw new InvalidDataException("送信済みの内容とSDK署名の対応を確認できません。");
        await VRCCopyrightAgreement.CheckCopyrightAgreement(CurrentPipeline(), current.World);
        CheckUpdateTarget(id);
        var renewed = await ReadWindowsVersion(id, owner);
        if (renewed.File.ID == current.File.ID && renewed.Version == latest && renewed.Entry.File.MD5 == expected &&
            renewed.Entry.File.SizeInBytes == size)
        {
            CompleteUpdate(renewed, report);
            return true;
        }
        if (renewed.File.ID != current.File.ID || renewed.Version != current.Version ||
            renewed.File.GetLatestVersion() != latest || renewed.File.Versions[latest]?.Deleted != false ||
            renewed.File.Versions[latest].File?.Status != "complete" || renewed.File.Versions[latest].Signature?.Status != "complete" ||
            renewed.File.Versions[latest].File.MD5 != expected || renewed.File.Versions[latest].File.SizeInBytes != size)
            throw new InvalidDataException("権利確認中にサーバーのWindowsファイルが変わったため、再照合が必要です。");
        orphan = renewed.File.Versions[latest];
        CheckUpdateTarget(id);

        // ----------------------------------------
        // SDKのUpdateWorldBundleと同じ関連付けを、前回の本人の署名・送信済みURLで完了する。
        var change = new Dictionary<string, object>
        {
            ["name"] = renewed.World.Name, ["assetUrl"] = orphan.File.URL, ["platform"] = "standalonewindows",
            ["unityVersion"] = signed.Value<string>("Unity版"), ["assetVersion"] = 4,
            ["udonProducts"] = signed["Udon製品"]?.ToObject<List<string>>(), ["worldSignature"] = signed.Value<string>("署名")
        };
        await VRCApi.Put<object, VRCWorld>("worlds/" + id, change);
        await ConfirmUpdate(id, owner, report);
        return true;
    }

    // ----------------------------------------
    /// <summary>
    /// SDKで署名付きWindows版を生成し、配信中のファイルと比較して必要な場合に同じワールドだけを更新する。
    /// 引数 id と owner（string）は対象と本人、before（WindowsVersion）は現在の版、report（JObject）は今回の記録。
    /// 返り値（Task）はSDKの送信と実際の配信ファイルの照合までの処理。
    /// </summary>
    private static async Task PublishExisting(string id, string owner, WindowsVersion before, JObject report)
    {
        if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkWorldBuilderApi>(out var builder) ||
            builder == null) throw new InvalidOperationException("SDKのワールドビルダーを開けません。");
        if (!builder.IsValidBuilder(out var reason)) throw new InvalidDataException(reason);
        report["状態"] = "確認・署名付きビルド中";
        StoreReport(report, UpdateReport);
        await VRCCopyrightAgreement.CheckCopyrightAgreement(CurrentPipeline(), before.World);
        CheckUpdateTarget(id);
        VRC_SdkBuilder.ActiveBuildType = VRC_SdkBuilder.BuildType.Publish;
        var products = UnityEngine.Object.FindObjectOfType<VRC.SDK3.Components.VRCSceneDescriptor>().udonProducts;
        string signature;
        if (report["送信MD5"] != null && File.Exists(PendingBundle) && File.Exists(SignatureCache))
        {
            var saved = JObject.Parse(File.ReadAllText(SignatureCache));
            if (saved.Value<string>("ワールドID") != id || saved.Value<string>("送信MD5") != report.Value<string>("送信MD5") ||
                new FileInfo(PendingBundle).Length != report.Value<long>("送信バイト数") || BundleMd5(PendingBundle) != report.Value<string>("送信MD5"))
                throw new InvalidDataException("中断前のSDK署名と保存済みWindowsビルドの内容を照合できません。");
            signature = saved.Value<string>("署名");
        }
        else
        {
            var built = await builder.BuildWithSignature();
            string staged = PendingBundle + ".tmp";
            File.Copy(built.path, staged, true);
            if (File.Exists(PendingBundle)) File.Replace(staged, PendingBundle, null);
            else File.Move(staged, PendingBundle);
            string md5 = BundleMd5(PendingBundle);
            signature = built.signature;
            var signed = new JObject
            {
                ["ワールドID"] = id, ["送信MD5"] = md5, ["署名"] = signature, ["Unity版"] = VRC.Tools.UnityVersion.ToString(),
                ["Udon製品"] = products == null ? JValue.CreateNull() : JToken.FromObject(products)
            };
            StoreReport(signed, SignatureCache);
            report["送信MD5"] = md5;
            report["送信バイト数"] = new FileInfo(PendingBundle).Length;
        }
        report["状態"] = "配信版の最終確認";
        StoreReport(report, UpdateReport);

        // ----------------------------------------
        CheckUpdateTarget(id);
        before = await ReadWindowsVersion(id, owner);
        if (await ReconcileUpdate(id, owner, before, report)) return;
        CheckUpdateTarget(id);
        report["状態"] = "同じワールドに送信中";
        StoreReport(report, UpdateReport);
        var world = before.World;
        world.UdonProducts = products;
        // 公式のUploadLastBuildに、照合した署名付きビルドと完全に同じ入力を渡す。
        // 中断後にエディターを開き直しても、新しいファイル版を作らずに同じ送信を再開できる。
        string savedPath = SessionState.GetString(SdkBuildPath, "");
        string savedSignature = SessionState.GetString(SdkBuildSignature, "");
        string path = Path.GetFullPath(PendingBundle);
        try
        {
            SessionState.SetString(SdkBuildPath, path);
            SessionState.SetString(SdkBuildSignature, signature ?? "");
            await builder.UploadLastBuild(world);
        }
        catch
        {
            var actual = await ReadWindowsVersion(id, owner);
            if (await ReconcileUpdate(id, owner, actual, report)) return;
            report["状態"] = "送信未完了・再実行可能";
            StoreReport(report, UpdateReport);
            throw;
        }
        finally
        {
            if (SessionState.GetString(SdkBuildPath, "") == path)
            {
                SessionState.SetString(SdkBuildPath, savedPath);
                SessionState.SetString(SdkBuildSignature, savedSignature);
            }
        }
        await ConfirmUpdate(id, owner, report);
    }

    /// <summary>
    /// SDKと同じ形式で、送信するバンドル全体の内容照合値を計算する。
    /// 引数 path（string）はファイルのパス。返り値（string）はBase64表記のMD5。
    /// </summary>
    private static string BundleMd5(string path)
    {
        using (var input = File.OpenRead(path))
        using (var digest = MD5.Create())
            return Convert.ToBase64String(digest.ComputeHash(input));
    }

    /// <summary>
    /// SDKの応答後、Windowsで実際に配信される版と送信バンドルの照合値が一致するまで確認する。
    /// 引数 id と owner（string）はワールドと本人、report（JObject）は更新前の版と送信内容の記録。
    /// 返り値（Task）はサーバーでの照合完了を示す。
    /// </summary>
    private static async Task ConfirmUpdate(string id, string owner, JObject report)
    {
        var before = (JObject)report["更新前"];
        for (int attempt = 0; attempt < 12; attempt++)
        {
            var result = await ReadWindowsVersion(id, owner);
            if (result.File.ID != before.Value<string>("ファイルID"))
                throw new InvalidDataException("更新後のWindowsファイルＩＤが変わりました。");
            if (result.Version > before.Value<int>("ファイル版") &&
                result.Entry.File.MD5 == report.Value<string>("送信MD5") &&
                result.Entry.File.SizeInBytes == report.Value<long>("送信バイト数"))
            {
                CompleteUpdate(result, report);
                return;
            }
            await Task.Delay(1500);
        }
        throw new InvalidDataException("配信版の更新をまだ確認できません。再実行時に実際の版を再照合します。");
    }

    /// <summary>
    /// 確認済みの結果を再実行できる形で保存する。
    /// 引数 result（WindowsVersion）は実際の配信版、report（JObject）は今回の記録。返り値はない（void）。
    /// </summary>
    private static void CompleteUpdate(WindowsVersion result, JObject report)
    {
        report["更新後"] = result.Proof();
        report["状態"] = "照合完了";
        report["照合日時"] = DateTimeOffset.UtcNow.ToString("o");
        StoreReport(report, UpdateReport);
        Debug.Log("同じワールドとWindows配信ファイルを照合しました。" + result.World.ID +
                  "、ファイル版 " + report["更新前"]["ファイル版"] + " → " + result.Version);
    }
}

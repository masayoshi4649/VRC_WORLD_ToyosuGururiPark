using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using VRC.SDKBase.Editor.Api;

public static partial class ToyosuPrivateUpload
{
    private const string PublicationReport = "Build/公開結果.json";

    /// <summary>
    /// 保存済みのSDKログインで、既存の同じワールドを更新してCommunity Labsへの公開を申請します。
    /// 引数はありません。返り値はvoidです。通常のエディターの -executeMethod からも呼び出せます。
    /// </summary>
    [MenuItem("豊洲ぐるり公園/既存ワールドを更新してCommunity Labsへ公開")]
    public static void OpenSdkAndPublish()
    {
        if (Application.isBatchMode)
            throw new InvalidOperationException("SDKの権利確認画面を表示するため、通常のUnityから起動してください。");
        EditorApplication.delayCall += () => OpenInteractivePanel(SdkOperation.Publish);
    }

    // ----------------------------------------

    /// <summary>
    /// 配信済みのWindows版とローカル検証の対応を確認し、説明文を更新します。公開が明示されたときはSDKで公開します。
    /// 引数 id と owner（string）は対象と本人のID、receipt（JObject）は今回のローカル検証、publish（bool）は公開指定です。
    /// 返り値はサーバーでの再照合が完了するまでのTaskです。
    /// </summary>
    private static async Task ApplyWorldListing(string id, string owner, JObject receipt, bool publish)
    {
        CheckUpdateTarget(id);
        var update = JObject.Parse(File.ReadAllText(UpdateReport));
        if (update.Value<string>("ワールドID") != id || update.Value<string>("状態") != "照合完了" ||
            update.Value<string>("シーン") != ScenePath || !JToken.DeepEquals(update["ローカル検証"], receipt) ||
            !(update["更新後"] is JObject expected) || expected.Value<string>("MD5") != update.Value<string>("送信MD5") ||
            expected.Value<long>("バイト数") != update.Value<long>("送信バイト数"))
            throw new InvalidDataException("今回の検証済みバンドルに対応するWindows配信記録がありません。");
        WindowsVersion current = await ReadWindowsVersion(id, owner);
        VerifyPublishedFile(current, expected);
        string originalScope = current.World.ReleaseStatus;
        var result = new JObject
        {
            ["状態"] = "配信版を照合済み", ["ワールドID"] = id, ["所有者ID"] = owner,
            ["URL"] = "https://vrchat.com/home/world/" + id, ["対象シーン"] = ScenePath, ["ローカル検証"] = receipt.DeepClone(),
            ["開始時の公開範囲"] = originalScope, ["開始日時"] = DateTimeOffset.UtcNow.ToString("o"),
            ["指定した説明文"] = WorldDescription
        };
        if (publish) StoreReport(result, PublicationReport);
        try
        {
            if (!MatchesListingDescription(current.World.Description))
            {
                var info = current.World;
                info.Description = WorldDescription;
                var updated = await VRCApi.UpdateWorldInfo(id, info);
                result["説明文の送信内容"] = WorldDescription;
                result["説明文の保存応答"] = updated.Description;
                current = await ReadWindowsVersion(id, owner);
                result["サーバーで再取得した説明文"] = current.World.Description;
                VerifyPublishedFile(current, expected);
                if (!MatchesListingDescription(current.World.Description))
                    throw new InvalidDataException("サーバーに保存された説明文が指定内容と一致しません。");
            }
            if (current.World.ReleaseStatus != originalScope)
                throw new InvalidDataException("説明文の確認中にワールドの公開範囲が変更されました。");

            // ----------------------------------------
            if (publish && current.World.ReleaseStatus == "private")
            {
                bool canPublish = await VRCApi.GetCanPublishWorld(id);
                result["SDKの公開可否"] = canPublish;
                result["状態"] = canPublish ? "Community Labs公開を要求" : "SDKの公開条件により保留";
                StoreReport(result, PublicationReport);
                if (!canPublish) throw new InvalidOperationException("VRChat SDKが現在のワールドのCommunity Labsへの公開を許可していません。");
                try
                {
                    await VRCApi.PublishWorld(id);
                }
                catch (Exception error)
                {
                    // 送信後に接続が切れた場合も、再送する前にサーバーの確定状態を調べる。
                    current = await ReadWindowsVersion(id, owner);
                    if (current.World.ReleaseStatus != "public") throw;
                    Debug.LogWarning("公開応答は完了しませんでしたが、再照会で公開状態を確認しました。" + error.Message);
                }
            }
            string desiredScope = publish ? "public" : originalScope;
            for (int attempt = 0; attempt < 12; attempt++)
            {
                current = await ReadWindowsVersion(id, owner);
                VerifyPublishedFile(current, expected);
                if (!MatchesListingDescription(current.World.Description))
                    throw new InvalidDataException("配信中の説明文が指定内容と一致しません。");
                bool publicDate = current.World.LabsPublicationDate != DateTime.MinValue || current.World.PublicationDate != DateTime.MinValue;
                if (current.World.ReleaseStatus == desiredScope && (!publish || publicDate)) break;
                if (attempt == 11) throw new InvalidDataException("サーバーの公開状態と公開日を確認できません。再実行時に実際の状態を再照合します。");
                await Task.Delay(1500);
            }
            result["状態"] = "照合完了";
            result["公開範囲"] = current.World.ReleaseStatus;
            result["サーバーの所有者ID"] = current.World.AuthorId;
            result["サーバーのワールドID"] = current.World.ID;
            result["最大人数"] = current.World.Capacity;
            result["推奨人数"] = current.World.RecommendedCapacity;
            result["説明文"] = current.World.Description;
            result["説明文の保存形式"] = current.World.Description == WorldDescription ? "指定した原文" : "VRChatによる改行とURL記号の変換";
            // 型付きのSDK応答は時刻の再解析でタイムゾーンと小数秒を落とすため、配信元のJSONから日付を保存します。
            // SDKは同じURLを型付きでキャッシュするため、同じ型で取得し、日付だけ応答本文から読み取ります。
            var response = await VRCApi.MakeRequestWithResponse<object, VRCWorld>("worlds/" + id, HttpMethod.Get, forceRefresh: true);
            JObject listing;
            using (var message = response.responseMessage)
                listing = JObject.Parse(await message.Content.ReadAsStringAsync());
            if (listing.Value<string>("id") != id || listing.Value<string>("releaseStatus") != desiredScope)
                throw new InvalidDataException("公開日の取得中にワールドの配信情報が変わりました。");
            result["Community Labs公開日"] = ReportDate(listing["labsPublicationDate"]);
            result["公開日"] = ReportDate(listing["publicationDate"]);
            result["Windows配信版"] = current.Proof();
            result["照合日時"] = DateTimeOffset.UtcNow.ToString("o");
            if (publish) StoreReport(result, PublicationReport);
            update["更新後"] = current.Proof();
            update["サーバーの説明文"] = current.World.Description;
            StoreReport(update, UpdateReport);
            Debug.Log("ワールドの説明文・公開範囲・定員64人・Windows配信版を確認しました。" + id + " " + current.World.ReleaseStatus);
        }
        catch (Exception error)
        {
            if (publish)
            {
                result["照合エラー"] = error.Message;
                result["確認日時"] = DateTimeOffset.UtcNow.ToString("o");
                StoreReport(result, PublicationReport);
            }
            throw;
        }
    }

    /// <summary>
    /// 指定原文と、同じ原文の保存時にVRChatが実際に返した表記を照合します。
    /// 引数 value（string）はサーバーの説明文です。返り値（bool）は全文がいずれかの表記と一致するときに真です。
    /// </summary>
    private static bool MatchesListingDescription(string value)
    {
        var stored = WorldDescription.Replace("\n\n", " ").Replace('\n', ' ')
            .Replace(':', '˸').Replace('/', '⁄').Replace('.', '․');
        return string.Equals(value, WorldDescription, StringComparison.Ordinal) ||
               string.Equals(value, stored, StringComparison.Ordinal);
    }

    /// <summary>
    /// 説明文の変更・公開の前後で、検証したWindows版と同じファイルが配信されていることを確認します。
    /// 引数 actual（WindowsVersion）は強制再取得した配信版、expected（JObject）はバンドルの送信記録です。返り値はvoidです。
    /// </summary>
    private static void VerifyPublishedFile(WindowsVersion actual, JObject expected)
    {
        if (actual.File.ID != expected.Value<string>("ファイルID") || actual.Version != expected.Value<int>("ファイル版") ||
            actual.Entry.File.MD5 != expected.Value<string>("MD5") || actual.Entry.File.SizeInBytes != expected.Value<long>("バイト数"))
            throw new InvalidDataException("配信中のWindowsファイルID・版・MD5・バイト数が今回の送信記録と一致しません。");
    }

    /// <summary>
    /// 配信元が返した公開日時を保持し、未設定の項目はJSONのnullとします。
    /// 引数 value（JToken）は公開日の生データです。返り値（JToken）は公開日時またはnullです。
    /// </summary>
    private static JToken ReportDate(JToken value)
    {
        return value == null || value.Type == JTokenType.String && value.Value<string>() == "none"
            ? JValue.CreateNull() : value.DeepClone();
    }
}

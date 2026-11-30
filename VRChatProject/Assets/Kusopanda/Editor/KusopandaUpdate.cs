using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Core;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace Kusopanda.Editor
{
    /// <summary>シーンから取得したIDを使い、本人所有の既存非公開アバターをSDK公開APIで更新します。</summary>
    public static class KusopandaUpdate
    {
        private static bool running;

        /// <summary>
        /// 機能: 既存ID・所有者・公開範囲を確認し、説明とサムネイルを修正版へ更新します。
        /// 引数: なし。Unityメニューから実行します。
        /// 返り値: void。非同期の結果はSDK更新アップロード.jsonへ保存します。
        /// </summary>
        [MenuItem("くそぱんだ/既存の本人用非公開アバターを更新")]
        public static async void UpdateExistingPrivateAvatar()
        {
            if (running) return;
            running = true;
            var report = new UpdateReport();
            var errors = new List<string>();
            IVRCSdkAvatarBuilderApi builder = null;
            PipelineManager pipeline = null;
            EventHandler<string> onError = (sender, message) => errors.Add(message);
            EventHandler<string> onSuccess = (sender, id) => report.SDK完了通知のID = id ?? "";
            try
            {
                Require(!Application.isBatchMode && !EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling,
                    "再生・コンパイルが完了したUnity画面から実行してください。");
                Require(APIUser.IsLoggedIn && APIUser.CurrentUser != null && APIUser.CurrentUser.canPublishAvatars,
                    "アップロード権限のある本人アカウントでSDKへログインしてください。");
                Require(EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64, "Windows 64ビットを選択してください。");
                GameObject avatar = KusopandaRevision.ValidateCurrentRevision();
                Require(!avatar.scene.isDirty, "既存シーンを保存してから更新してください。");
                pipeline = avatar.GetComponent<PipelineManager>();
                string expectedAvatarId = pipeline.blueprintId;
                Require(!string.IsNullOrWhiteSpace(expectedAvatarId), "このシーンに更新先アバターのBlueprint IDを設定してください。");
                report.開始時のBlueprintID = expectedAvatarId;

                // ----------------------------------------

                VRCAvatar existing = await VRCApi.GetAvatar(expectedAvatarId, true);
                CheckRemote(existing, expectedAvatarId);
                Require(!existing.PendingUpload, "既存アバターの登録が完了していません。");
                report.事前の本人所有と非公開確認 = true;
                report.名前 = existing.Name;
                report.更新前バージョン = existing.Version;
                VRCAvatar metadata = existing;
                metadata.Description = "頭と両手に小さな巻きウンチを載せた、丸いパンダのアバターです。PC版向け。";
                string workspaceRoot = Directory.GetParent(Directory.GetParent(Application.dataPath).FullName).FullName;
                string thumbnailPath = Path.Combine(workspaceRoot, "previews", "07_VRChatサムネイル.png");
                Require(File.Exists(thumbnailPath), "修正版のサムネイル画像が見つかりません。");
                report.説明 = metadata.Description;
                report.サムネイル = thumbnailPath;
                Require(pipeline != null && pipeline.blueprintId == existing.ID, "確認中に対象IDが変更されました。");
                Require(VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out builder), "VRChat SDKパネルを開いてください。");
                Require(builder.BuildState != SdkBuildState.Building && builder.UploadState != SdkUploadState.Uploading,
                    "SDKの別処理が実行中です。");
                builder.OnSdkBuildError += onError;
                builder.OnSdkUploadError += onError;
                builder.OnSdkUploadSuccess += onSuccess;
                report.結果 = "既存の非公開アバターを更新中";
                WriteReport(report);

                // ----------------------------------------

                // 取得したID・名前・公開範囲・タグを維持し、説明と画像を更新します。
                // 権利確認はBuildAndUpload内部のSDK正規フローに従います。
                await builder.BuildAndUpload(avatar, metadata, thumbnailPath);
                report.アップロードAPI完了 = true;
                Require(pipeline != null && pipeline.blueprintId == expectedAvatarId, "更新後のBlueprint IDが変更されています。");
                Require(report.SDK完了通知のID == expectedAvatarId, "SDKの完了通知IDが一致しません。");
                VRCAvatar updated = await VRCApi.GetAvatar(expectedAvatarId, true);
                CheckRemote(updated, expectedAvatarId);
                report.事後の本人所有と非公開確認 = true;
                report.更新後バージョン = updated.Version;
                report.意図したメタ情報を確認 = updated.Name == existing.Name && updated.Description == metadata.Description &&
                    (updated.Tags ?? new List<string>()).SequenceEqual(existing.Tags ?? new List<string>()) &&
                    updated.ReleaseStatus == existing.ReleaseStatus;
                Require(report.意図したメタ情報を確認, "更新後のメタ情報が指定内容と一致しません。");
                Require(errors.Count == 0, "SDKのエラーイベントが記録されています。");
                EditorSceneManager.MarkSceneDirty(avatar.scene);
                Require(EditorSceneManager.SaveScene(avatar.scene), "更新後の既存シーンを保存できませんでした。");
                report.成功 = true;
                report.結果 = "既存IDを維持した本人用非公開アバターの更新成功";
            }
            catch (Exception exception)
            {
                report.結果 = report.アップロードAPI完了 ? "送信完了後の確認に失敗" : "更新アップロード未完了";
                report.例外の内容 = exception.GetType().Name + ": " + exception.Message;
                if (exception is ValidationException validation && validation.Errors != null) errors.AddRange(validation.Errors);
                Debug.LogException(exception);
            }
            finally
            {
                if (builder != null)
                {
                    builder.OnSdkBuildError -= onError;
                    builder.OnSdkUploadError -= onError;
                    builder.OnSdkUploadSuccess -= onSuccess;
                }
                report.SDKのエラー = errors.Distinct().ToArray();
                report.終了時のBlueprintID = pipeline != null ? pipeline.blueprintId ?? "" : "";
                report.終了時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o");
                try { WriteReport(report); }
                catch (Exception exception) { Debug.LogError("更新結果を保存できませんでした: " + exception.Message); }
                running = false;
                Debug.Log(report.結果);
            }
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: サーバー情報が対象ID・本人所有・非公開であることを確認します。
        /// 引数: avatar（VRCAvatar型）はサーバーから取得したアバター、expectedAvatarId（string型）は更新開始時にシーンから取得したID。
        /// 返り値: void。不一致時は例外。
        /// </summary>
        private static void CheckRemote(VRCAvatar avatar, string expectedAvatarId)
        {
            Require(avatar.ID == expectedAvatarId && APIUser.CurrentUser != null &&
                avatar.AuthorId == APIUser.CurrentUser.id && avatar.ReleaseStatus == "private", "対象ID・本人所有・非公開の条件が一致しません。");
        }

        /// <summary>
        /// 機能: 更新処理の進行と結果をUTF-8の日本語JSONで保存します。
        /// 引数: report（UpdateReport型）記録する結果。
        /// 返り値: void。
        /// </summary>
        private static void WriteReport(UpdateReport report)
        {
            string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDK更新アップロード.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
        }

        /// <summary>
        /// 機能: 必須条件の不成立を例外で通知します。
        /// 引数: condition（bool型）条件、message（string型）理由。
        /// 返り値: void。不成立時は例外。
        /// </summary>
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class UpdateReport
        {
            public bool 成功;
            public string 結果 = "更新アップロード未完了";
            public string 開始時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o");
            public string 終了時刻 = "";
            public string 名前 = "";
            public string 説明 = "";
            public string サムネイル = "";
            public string 開始時のBlueprintID = "";
            public string 終了時のBlueprintID = "";
            public string SDK完了通知のID = "";
            public bool 事前の本人所有と非公開確認;
            public bool アップロードAPI完了;
            public bool 事後の本人所有と非公開確認;
            public bool 意図したメタ情報を確認;
            public int 更新前バージョン;
            public int 更新後バージョン;
            public string 例外の内容 = "";
            public string[] SDKのエラー = Array.Empty<string>();
            public string 実行範囲 = "既存アバターの更新のみ。新規登録・Detach・IDの書き換えは行いません。";
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;
using VRC.SDKBase.Editor.Api;

namespace Kusopanda.Editor
{
    /// <summary>
    /// 明示的なメニュー操作で、くそぱんだを本人用の新規非公開アバターとして送信します。
    /// 既存IDの切り離しや上書き、自動実行、SDK内部への反射呼び出しは行いません。
    /// </summary>
    public static class KusopandaPublish
    {
        private const string ExpectedScenePath = "Assets/Kusopanda/Kusopanda.unity";
        private const string AvatarName = "くそぱんだ";
        private const string AvatarDescription = "頭と両手に小さな巻きウンチを載せた、丸いパンダのアバターです。PC版向け。";
        private static bool running;

        // ----------------------------------------

        /// <summary>
        /// 機能: 空のBlueprint IDを持つ1体のアバターを、SDK公開APIで新規非公開アップロードします。
        /// 引数: なし。メニューから明示的に実行します。
        /// 返り値: void。非同期処理の成功・失敗はJSONとコンソールに記録します。
        /// </summary>
        [MenuItem("くそぱんだ/本人用の非公開アバターとしてアップロード")]
        public static async void PublishNewPrivateAvatar()
        {
            if (running)
            {
                Debug.LogWarning("くそぱんだのアップロードは既に実行中です。");
                return;
            }
            running = true;
            var report = new PublishReport
            {
                開始時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o")
            };
            var errors = new List<string>();
            IVRCSdkAvatarBuilderApi builder = null;
            PipelineManager pipeline = null;
            EventHandler<string> onError = (sender, message) => errors.Add(message);
            EventHandler<string> onSuccess = (sender, id) => report.アバターID = id ?? "";

            try
            {
                if (Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                    EditorApplication.isCompiling)
                {
                    throw new InvalidOperationException("再生・コンパイルが終了したUnityの画面から実行してください。");
                }
                if (!APIUser.IsLoggedIn || APIUser.CurrentUser == null)
                {
                    throw new InvalidOperationException("VRChat SDKへのログインを完了してください。");
                }
                report.SDKログイン確認 = true;
                if (!APIUser.CurrentUser.canPublishAvatars)
                {
                    throw new InvalidOperationException("このVRChatアカウントにはアバターのアップロード権限がありません。New User以上が必要です。");
                }
                report.アップロード権限確認 = true;
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                {
                    throw new InvalidOperationException("Windows 64ビット向けのビルド対象で実行してください。");
                }
                GameObject avatar = FindExpectedAvatar();
                pipeline = avatar.GetComponent<PipelineManager>();
                if (pipeline == null)
                {
                    throw new InvalidOperationException("アバターのルートにPipelineManagerがありません。");
                }
                report.開始時のBlueprintID = pipeline.blueprintId ?? "";
                if (!string.IsNullOrWhiteSpace(pipeline.blueprintId))
                {
                    throw new InvalidOperationException("Blueprint IDが設定されているため送信を中止しました。新規作成する対象かを確認し、必要な場合はSDKの正規UIで切り離してください。この処理ではIDを変更しません。");
                }

                // ----------------------------------------

                string projectRoot = Directory.GetParent(Application.dataPath).FullName;
                string workspaceRoot = Directory.GetParent(projectRoot).FullName;
                string thumbnailPath = Path.Combine(workspaceRoot, "previews", "07_VRChatサムネイル.png");
                if (!File.Exists(thumbnailPath))
                {
                    throw new FileNotFoundException("確認済みのサムネイル画像が見つかりません。", thumbnailPath);
                }
                report.サムネイル = thumbnailPath;
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out builder))
                {
                    throw new InvalidOperationException("VRChat SDKのコントロールパネルを開いてください。");
                }
                if (builder.BuildState == SdkBuildState.Building || builder.UploadState == SdkUploadState.Uploading)
                {
                    throw new InvalidOperationException("SDKで別のビルドまたはアップロードが実行中です。");
                }
                var metadata = new VRCAvatar
                {
                    Name = AvatarName,
                    Description = AvatarDescription,
                    ReleaseStatus = "private",
                    Tags = new List<string>()
                };
                builder.OnSdkBuildError += onError;
                builder.OnSdkUploadError += onError;
                builder.OnSdkUploadSuccess += onSuccess;

                // ----------------------------------------

                report.結果 = "新規の非公開アバターをアップロード中";
                WriteReport(report);
                await builder.BuildAndUpload(avatar, metadata, thumbnailPath);
                report.アップロードAPI完了 = true;
                report.アバターID = pipeline.blueprintId ?? "";
                if (string.IsNullOrWhiteSpace(report.アバターID))
                {
                    throw new InvalidOperationException("アップロード後のアバターIDを確認できませんでした。");
                }

                // ----------------------------------------

                VRCAvatar uploaded = await VRCApi.GetAvatar(report.アバターID, true);
                report.サーバー上の公開範囲 = uploaded.ReleaseStatus ?? "";
                report.非公開確認 = uploaded.ReleaseStatus == "private";
                report.本人所有を確認 = APIUser.CurrentUser != null && uploaded.AuthorId == APIUser.CurrentUser.id;
                report.名前一致を確認 = uploaded.Name == AvatarName;
                if (!report.非公開確認 || !report.本人所有を確認 || !report.名前一致を確認)
                {
                    throw new InvalidOperationException("送信は完了しましたが、サーバー上の所有者・名前・非公開設定が期待と一致しません。記録したIDを確認してください。");
                }
                report.成功 = true;
                report.結果 = "本人用の新規非公開アバターとしてアップロード成功";
            }
            catch (Exception exception)
            {
                report.結果 = report.アップロードAPI完了 ? "アップロード後の確認に失敗" : "アップロード未完了";
                report.例外の種類 = exception.GetType().FullName;
                report.例外の内容 = exception.Message;
                if (exception is ValidationException validationException && validationException.Errors != null)
                {
                    errors.AddRange(validationException.Errors);
                }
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
                report.終了時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o");
                report.SDKのエラー = errors.Distinct().ToArray();
                report.終了時のBlueprintID = pipeline != null ? pipeline.blueprintId ?? "" : "";
                try
                {
                    WriteReport(report);
                }
                catch (Exception exception)
                {
                    Debug.LogError("SDK非公開アップロード.jsonを保存できませんでした: " + exception.Message);
                }
                running = false;
                Debug.Log("くそぱんだ: " + report.結果 + "。詳細はSDK非公開アップロード.jsonを確認してください。");
            }
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 指定の保存済みシーンにある、唯一のくそぱんだを取得します。
        /// 引数: なし。
        /// 返り値: GameObject型。シーンや対象数が異なる場合は例外。
        /// </summary>
        private static GameObject FindExpectedAvatar()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ExpectedScenePath)
            {
                throw new InvalidOperationException("確認済みのKusopanda.unityシーンを開いてください。");
            }
            var descriptors = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<VRCAvatarDescriptor>(true)).ToArray();
            if (descriptors.Length != 1 || descriptors[0].gameObject.name != "Kusopanda" ||
                !descriptors[0].gameObject.activeInHierarchy)
            {
                throw new InvalidOperationException("シーン内のアバターが有効なくそぱんだ1体だけであることを確認してください。");
            }
            return descriptors[0].gameObject;
        }

        /// <summary>
        /// 機能: 非公開アップロードの状態と結果をプロジェクト直下へUTF-8で保存します。
        /// 引数: report（PublishReport型）保存する結果。
        /// 返り値: void。保存に失敗した場合は例外。
        /// </summary>
        private static void WriteReport(PublishReport report)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string path = Path.Combine(projectRoot, "SDK非公開アップロード.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
        }

        // ----------------------------------------

        [Serializable]
        private sealed class PublishReport
        {
            public string 結果 = "実行準備中";
            public bool 成功;
            public string 開始時刻 = "";
            public string 終了時刻 = "";
            public bool SDKログイン確認;
            public bool アップロード権限確認;
            public string 名前 = AvatarName;
            public string 説明 = AvatarDescription;
            public string 指定した公開範囲 = "private";
            public string サーバー上の公開範囲 = "未確認";
            public bool 非公開確認;
            public bool 本人所有を確認;
            public bool 名前一致を確認;
            public string サムネイル = "";
            public string 開始時のBlueprintID = "";
            public string 終了時のBlueprintID = "";
            public string アバターID = "";
            public bool アップロードAPI完了;
            public string 例外の種類 = "";
            public string 例外の内容 = "";
            public string[] SDKのエラー = Array.Empty<string>();
            public string 実行範囲 = "Windows用の新規非公開アップロードとサーバー上の設定確認。既存IDがある場合は変更せず停止。SDKの権限検査と著作権確認を正規フローで実行。";
        }
    }
}

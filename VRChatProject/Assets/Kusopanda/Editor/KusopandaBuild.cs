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

namespace Kusopanda.Editor
{
    /// <summary>
    /// 明示的なメニュー操作で、SDK公開APIによるPC向けローカルテストを実行します。
    /// 自動実行、認証操作、アップロード、内部APIへの反射呼び出しは行いません。
    /// </summary>
    public static class KusopandaBuild
    {
        private const string MenuPath = "くそぱんだ/PC版のローカルテストを作成";
        private static bool running;

        // ----------------------------------------

        /// <summary>
        /// 機能: 現在のシーンのアバターに対してSDKのBuildAndTestを実行し、結果を記録します。
        /// 引数: なし。メニュー操作によって明示的に実行します。
        /// 返り値: void。非同期処理の例外は捕捉し、JSONとコンソールに記録します。
        /// </summary>
        [MenuItem(MenuPath)]
        public static async void BuildLocalTest()
        {
            if (running)
            {
                Debug.LogWarning("くそぱんだのローカルテスト作成は既に実行中です。");
                return;
            }

            running = true;
            var report = new BuildReport { 開始時刻 = GetJapanTime() };
            var eventErrors = new List<string>();
            var validationErrors = new List<string>();
            var consoleErrors = new List<string>();
            var consoleWarnings = new List<string>();
            var progressMessages = new List<string>();
            IVRCSdkAvatarBuilderApi builder = null;
            VRCAvatarDescriptor descriptor = null;

            EventHandler<string> onError = (sender, message) => eventErrors.Add(message);
            EventHandler<string> onProgress = (sender, message) => progressMessages.Add(message);
            EventHandler<string> onSuccess = (sender, path) => report.生成バンドルのパス = path ?? "";
            Application.LogCallback onLog = (message, stackTrace, logType) =>
            {
                if (logType == LogType.Error || logType == LogType.Exception || logType == LogType.Assert)
                {
                    consoleErrors.Add(message);
                }
                else if (logType == LogType.Warning)
                {
                    consoleWarnings.Add(message);
                }
            };

            try
            {
                if (Application.isBatchMode)
                {
                    throw new InvalidOperationException("SDKにログインしたUnityの画面から実行してください。");
                }
                if (!APIUser.IsLoggedIn || APIUser.CurrentUser == null)
                {
                    throw new InvalidOperationException("VRChat SDKへのログインが完了していません。");
                }
                report.SDKログイン確認 = true;
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
                {
                    throw new InvalidOperationException("再生やコンパイルの終了後に実行してください。");
                }
                BuildTarget targetPlatform = EditorUserBuildSettings.activeBuildTarget;
                if (targetPlatform != BuildTarget.StandaloneWindows64 && targetPlatform != BuildTarget.StandaloneWindows)
                {
                    throw new InvalidOperationException("Unityのビルド対象をWindowsに設定してから実行してください。");
                }
                report.Unityバージョン = Application.unityVersion;
                report.ビルド対象 = targetPlatform.ToString();

                // ----------------------------------------

                descriptor = FindCurrentAvatar();
                GameObject avatar = descriptor.gameObject;
                report.アバター名 = avatar.name;
                report.シーン = avatar.scene.path;
                if (avatar.GetComponent<PipelineManager>() == null)
                {
                    throw new InvalidOperationException("アバターのルートにPipelineManagerがありません。");
                }
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out builder))
                {
                    throw new InvalidOperationException("VRChat SDKのコントロールパネルを開いてください。");
                }
                if (builder.BuildState == SdkBuildState.Building || builder.UploadState == SdkUploadState.Uploading)
                {
                    throw new InvalidOperationException("SDKで別のビルドまたはアップロードが実行中です。");
                }
                Selection.activeGameObject = avatar;
                builder.SelectAvatar(avatar);
                report.開始前のSDK検証エラー = ReadPanelErrors(descriptor);

                // ----------------------------------------

                builder.OnSdkBuildError += onError;
                builder.OnSdkBuildProgress += onProgress;
                builder.OnSdkBuildSuccess += onSuccess;
                Application.logMessageReceived += onLog;
                report.結果 = "ローカルテスト用アバターを作成中";
                WriteReport(report);
                await builder.BuildAndTest(avatar);
                report.結果 = "ローカルテスト用アバターの作成に成功";
                report.成功 = true;
                report.生成バンドルあり = !string.IsNullOrWhiteSpace(report.生成バンドルのパス) &&
                    File.Exists(report.生成バンドルのパス);
                if (report.生成バンドルあり)
                {
                    report.生成バンドル容量バイト = new FileInfo(report.生成バンドルのパス).Length;
                }
            }
            catch (Exception exception)
            {
                report.結果 = "ローカルテスト用アバターの作成に失敗";
                report.例外の種類 = exception.GetType().FullName;
                report.例外の内容 = exception.Message;
                if (exception is ValidationException validationException && validationException.Errors != null)
                {
                    validationErrors.AddRange(validationException.Errors);
                }
                Debug.LogException(exception);
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                if (builder != null)
                {
                    builder.OnSdkBuildError -= onError;
                    builder.OnSdkBuildProgress -= onProgress;
                    builder.OnSdkBuildSuccess -= onSuccess;
                }
                report.終了時刻 = GetJapanTime();
                report.SDKイベントのエラー = eventErrors.Distinct().ToArray();
                report.検証例外の詳細 = validationErrors.Distinct().ToArray();
                report.コンソールのエラー = consoleErrors.Distinct().ToArray();
                report.コンソールの警告 = consoleWarnings.Distinct().ToArray();
                report.SDK進行メッセージ = progressMessages.Distinct().ToArray();
                report.終了時のSDK検証エラー = ReadPanelErrors(descriptor);
                try
                {
                    WriteReport(report);
                }
                catch (Exception exception)
                {
                    Debug.LogError("SDKローカルテスト.jsonを保存できませんでした: " + exception.Message);
                }
                running = false;
                Debug.Log("くそぱんだ: " + report.結果 + "。詳細はプロジェクト直下のSDKローカルテスト.jsonを確認してください。");
            }
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 選択中のオブジェクト、または現在のシーンからアバターを一意に取得します。
        /// 引数: なし。
        /// 返り値: VRCAvatarDescriptor型。対象なし、または複数候補の場合は例外。
        /// </summary>
        private static VRCAvatarDescriptor FindCurrentAvatar()
        {
            Scene scene = SceneManager.GetActiveScene();
            GameObject selected = Selection.activeGameObject;
            VRCAvatarDescriptor selectedDescriptor = selected != null
                ? selected.GetComponentInParent<VRCAvatarDescriptor>() : null;
            if (selectedDescriptor != null && selectedDescriptor.gameObject.scene == scene &&
                selectedDescriptor.gameObject.activeInHierarchy)
            {
                return selectedDescriptor;
            }
            var candidates = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<VRCAvatarDescriptor>())
                .Where(candidate => candidate.gameObject.activeInHierarchy).ToArray();
            if (candidates.Length != 1)
            {
                throw new InvalidOperationException("現在のシーンで、テストするアバターを1体選択してください。");
            }
            return candidates[0];
        }

        /// <summary>
        /// 機能: SDKパネルの公開メソッドから、現在取得できる検証エラーを読み取ります。
        /// 引数: descriptor（VRCAvatarDescriptor型）対象。未取得の場合はnull。
        /// 返り値: string[]型。対象とプロジェクトに関するエラーの原文。
        /// </summary>
        private static string[] ReadPanelErrors(VRCAvatarDescriptor descriptor)
        {
            VRCSdkControlPanel panel = VRCSdkControlPanel.window;
            if (panel == null) return Array.Empty<string>();
            var messages = panel.GetGuiErrorsOrIssuesForItem(panel).Select(issue => issue.issueText).ToList();
            if (descriptor != null)
            {
                messages.AddRange(panel.GetGuiErrorsOrIssuesForItem(descriptor).Select(issue => issue.issueText));
            }
            return messages.Distinct().ToArray();
        }

        /// <summary>
        /// 機能: 日本時間の実行時刻を取得します。
        /// 引数: なし。
        /// 返り値: string型。時差を含む日時表記。
        /// </summary>
        private static string GetJapanTime()
        {
            return DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o");
        }

        /// <summary>
        /// 機能: ローカルテストの実行状態をプロジェクト直下へUTF-8で保存します。
        /// 引数: report（BuildReport型）保存する結果。
        /// 返り値: void。書き込みに失敗した場合は例外。
        /// </summary>
        private static void WriteReport(BuildReport report)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string path = Path.Combine(projectRoot, "SDKローカルテスト.json");
            File.WriteAllText(path, JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
        }

        // ----------------------------------------

        [Serializable]
        private sealed class BuildReport
        {
            public string 結果 = "実行準備中";
            public bool 成功;
            public string 開始時刻 = "";
            public string 終了時刻 = "";
            public bool SDKログイン確認;
            public string Unityバージョン = "";
            public string ビルド対象 = "";
            public string アバター名 = "";
            public string シーン = "";
            public string 生成バンドルのパス = "";
            public bool 生成バンドルあり;
            public long 生成バンドル容量バイト;
            public string 例外の種類 = "";
            public string 例外の内容 = "";
            public string[] 開始前のSDK検証エラー = Array.Empty<string>();
            public string[] 終了時のSDK検証エラー = Array.Empty<string>();
            public string[] SDKイベントのエラー = Array.Empty<string>();
            public string[] 検証例外の詳細 = Array.Empty<string>();
            public string[] コンソールのエラー = Array.Empty<string>();
            public string[] コンソールの警告 = Array.Empty<string>();
            public string[] SDK進行メッセージ = Array.Empty<string>();
            public string メッセージの扱い = "SDKの診断内容は原文を保存します。SDKパネルの警告一覧は公開取得APIがないため、コンソールに出た警告のみ収集します。";
            public string 実行範囲 = "SDK公開BuildAndTestによるWindows向けのビルドとローカルテスト登録。アップロードとVRChat内の見た目・動作確認は行いません。";
        }
    }
}

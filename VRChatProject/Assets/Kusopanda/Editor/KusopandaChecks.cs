using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Stats;
using AvatarValidation = VRC.SDK3.Validation.AvatarValidation;

namespace Kusopanda.Editor
{
    /// <summary>
    /// くそぱんだをSDKの公開静的APIで検査し、確認用の画面を開きます。
    /// 認証、ビルド、アップロード、およびSDK内部APIの呼び出しは行いません。
    /// </summary>
    public static class KusopandaChecks
    {
        private const string PrefabPath = "Assets/Kusopanda/Kusopanda.prefab";
        private const string ScenePath = "Assets/Kusopanda/Kusopanda.unity";

        // ----------------------------------------

        /// <summary>
        /// 機能: プレハブの複製を一時シーンで検査し、日本語の結果を保存します。
        /// 引数: なし。UnityのexecuteMethodからも呼び出せます。
        /// 返り値: void。検査項目の不備または実行失敗時には結果保存後に例外を送出します。
        /// </summary>
        public static void RunStaticChecks()
        {
            var report = new StaticCheckReport
            {
                検証時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o"),
                Unityバージョン = Application.unityVersion,
                バッチ実行 = Application.isBatchMode,
                プレハブ = PrefabPath
            };
            var errors = new List<string>();
            Scene temporaryScene = default;
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
                if (prefab == null)
                {
                    throw new InvalidOperationException("検証対象のプレハブが見つかりません: " + PrefabPath);
                }
                temporaryScene = EditorSceneManager.NewPreviewScene();
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, temporaryScene);
                if (instance == null)
                {
                    throw new InvalidOperationException("検証用のプレハブ複製を作成できませんでした。");
                }
                instance.SetActive(true);

                // ----------------------------------------

                report.Descriptorあり = instance.GetComponent<VRCAvatarDescriptor>() != null;
                report.PipelineManagerあり = instance.GetComponent<PipelineManager>() != null;
                var animator = instance.GetComponent<Animator>();
                report.有効なHumanoid = animator != null && animator.avatar != null &&
                    animator.avatar.isValid && animator.avatar.isHuman;
                if (!report.Descriptorあり) errors.Add("アバターのルートにDescriptorがありません。");
                if (!report.PipelineManagerあり) errors.Add("アバターのルートにPipelineManagerがありません。");
                if (!report.有効なHumanoid) errors.Add("有効なHumanoidアバターを確認できませんでした。");

                // ----------------------------------------

                report.禁止コンポーネント = AvatarValidation.FindIllegalComponents(instance)
                    .Where(component => component != null)
                    .Select(component => component.gameObject.name + ": " + component.GetType().FullName)
                    .Distinct().OrderBy(name => name).ToArray();
                if (report.禁止コンポーネント.Length > 0)
                {
                    errors.Add("SDKの許可対象に含まれないコンポーネントがあります。");
                }

                // ----------------------------------------

                // このAPIはモバイル用許可一覧を使用するため、PC版の失敗条件には含めません。
                report.モバイル用許可一覧外のシェーダー = AvatarValidation.FindIllegalShaders(instance)
                    .Where(shader => shader != null)
                    .Select(shader => shader.name).Distinct().OrderBy(name => name).ToArray();
                var renderers = instance.GetComponentsInChildren<Renderer>(true);
                report.使用シェーダー = renderers.SelectMany(renderer => renderer.sharedMaterials)
                    .Where(material => material != null && material.shader != null)
                    .Select(material => material.shader.name).Distinct().OrderBy(name => name).ToArray();
                report.欠落マテリアル数 = renderers.Sum(renderer =>
                    renderer.sharedMaterials.Count(material => material == null || material.shader == null));
                if (report.欠落マテリアル数 > 0)
                {
                    errors.Add("マテリアルまたはシェーダーに欠落があります。");
                }

                // ----------------------------------------

                var stats = new AvatarPerformanceStats(false);
                AvatarPerformance.CalculatePerformanceStats(instance.name, instance, stats, false);
                report.性能 = CreatePerformanceReport(stats);
                report.検証結果 = errors.Count == 0 ? "静的検証の対象項目に問題なし" : "静的検証で要修正項目あり";
            }
            catch (Exception exception)
            {
                report.検証結果 = "静的検証の実行に失敗";
                errors.Add(exception.GetType().Name + ": " + exception.Message);
                Debug.LogException(exception);
            }
            finally
            {
                if (temporaryScene.IsValid())
                {
                    EditorSceneManager.ClosePreviewScene(temporaryScene);
                }
                report.エラー = errors.ToArray();
                WriteReport(report);
            }

            // ----------------------------------------

            if (errors.Count > 0)
            {
                throw new InvalidOperationException("SDK静的検証に失敗しました。SDK静的検証.jsonを確認してください。");
            }
            Debug.Log("くそぱんだのSDK静的検証が完了しました。SDKでのビルド・VRChat内動作は未検証です。");
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: PC向けSDK性能統計を、日本語JSONに保存できる単純な値へ変換します。
        /// 引数: stats（AvatarPerformanceStats型）SDKが計算した性能統計。
        /// 返り値: PerformanceReport型。未計測の数値には-1を設定します。
        /// </summary>
        private static PerformanceReport CreatePerformanceReport(AvatarPerformanceStats stats)
        {
            return new PerformanceReport
            {
                総合評価 = TranslateRating(stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.Overall)),
                三角形数 = stats.polyCount ?? -1,
                スキンメッシュ数 = stats.skinnedMeshCount ?? -1,
                通常メッシュ数 = stats.meshCount ?? -1,
                マテリアル数 = stats.materialCount ?? -1,
                Animator数 = stats.animatorCount ?? -1,
                ボーン数 = stats.boneCount ?? -1,
                テクスチャ容量MB = stats.textureMegabytes ?? -1f,
                外接領域サイズ = stats.aabb.HasValue ? stats.aabb.Value.size : Vector3.zero,
                ボーン数評価 = TranslateRating(stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.BoneCount)),
                三角形数評価 = TranslateRating(stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.PolyCount)),
                マテリアル数評価 = TranslateRating(stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.MaterialCount))
            };
        }

        /// <summary>
        /// 機能: SDKの性能評価を日本語の表記に変換します。
        /// 引数: rating（PerformanceRating型）SDKが返した評価。
        /// 返り値: string型。日本語の評価名。
        /// </summary>
        private static string TranslateRating(PerformanceRating rating)
        {
            switch (rating)
            {
                case PerformanceRating.Excellent: return "非常に良い";
                case PerformanceRating.Good: return "良い";
                case PerformanceRating.Medium: return "標準";
                case PerformanceRating.Poor: return "低い";
                case PerformanceRating.VeryPoor: return "非常に低い";
                default: return "未評価";
            }
        }

        /// <summary>
        /// 機能: 検証結果をプロジェクト直下のSDK静的検証.jsonへUTF-8で保存します。
        /// 引数: report（StaticCheckReport型）保存対象の検証結果。
        /// 返り値: void。ファイル保存に失敗した場合は例外。
        /// </summary>
        private static void WriteReport(StaticCheckReport report)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string outputPath = Path.Combine(projectRoot, "SDK静的検証.json");
            File.WriteAllText(outputPath, JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
            Debug.Log("SDK静的検証結果: " + report.検証結果 + "\n" + outputPath);
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 保存済みシーンを開き、アバターを選択してSDKの正規メニューを開きます。
        /// 引数: なし。GUI起動時のexecuteMethodから呼び出せます。
        /// 返り値: void。バッチ実行、素材欠落、SDKメニュー欠落時は例外。
        /// </summary>
        public static void OpenAvatarForReview()
        {
            if (Application.isBatchMode)
            {
                throw new InvalidOperationException("画面の確認にはUnityをバッチモード以外で起動してください。");
            }
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                throw new InvalidOperationException("確認用シーンが見つかりません: " + ScenePath);
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.Log("現在のシーンを保護するため、確認画面を開く処理を取り消しました。");
                return;
            }
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameObject avatar = scene.GetRootGameObjects().FirstOrDefault(root =>
                root.GetComponent<VRCAvatarDescriptor>() != null);
            if (avatar == null)
            {
                throw new InvalidOperationException("確認用シーンにアバターが見つかりません。");
            }
            Selection.activeGameObject = avatar;
            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.FrameSelected();
            }

            // ----------------------------------------

            if (!EditorApplication.ExecuteMenuItem("VRChat SDK/Show Control Panel"))
            {
                throw new InvalidOperationException("VRChat SDKのコントロールパネルを開けませんでした。");
            }
            Debug.Log("確認用シーンとVRChat SDKを開きました。VRChatへのサインインは本人の操作で行ってください。");
        }

        // ----------------------------------------

        [Serializable]
        private sealed class StaticCheckReport
        {
            public string 検証結果 = "未実施";
            public string 検証時刻 = "";
            public string Unityバージョン = "";
            public bool バッチ実行;
            public string 対象 = "PC版";
            public string プレハブ = "";
            public bool Descriptorあり;
            public bool PipelineManagerあり;
            public bool 有効なHumanoid;
            public string[] 禁止コンポーネント = Array.Empty<string>();
            public string[] 使用シェーダー = Array.Empty<string>();
            public string[] モバイル用許可一覧外のシェーダー = Array.Empty<string>();
            public string シェーダー検証の扱い = "SDKのFindIllegalShadersはモバイル用の許可一覧を使用します。PC版では一覧外であることを失敗条件に含めません。";
            public int 欠落マテリアル数;
            public PerformanceReport 性能 = new PerformanceReport();
            public string[] エラー = Array.Empty<string>();
            public string 検証範囲 = "公開静的APIによるコンポーネント・シェーダー・PC向け性能統計と基本構造の確認。SDK全検証、ビルド、認証、アップロード、VRChat内動作は未実施。";
        }

        [Serializable]
        private sealed class PerformanceReport
        {
            public string 総合評価 = "未評価";
            public int 三角形数 = -1;
            public int スキンメッシュ数 = -1;
            public int 通常メッシュ数 = -1;
            public int マテリアル数 = -1;
            public int Animator数 = -1;
            public int ボーン数 = -1;
            public float テクスチャ容量MB = -1f;
            public Vector3 外接領域サイズ;
            public string 三角形数評価 = "未評価";
            public string マテリアル数評価 = "未評価";
            public string ボーン数評価 = "未評価";
            public string 評価範囲 = "ビルド前のPC向け推定値。圧縮・展開後のアバター容量は未計測。数値の-1は未計測を示します。";
        }
    }
}

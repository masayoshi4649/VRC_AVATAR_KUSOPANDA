using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRC.Core;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace Kusopanda.Editor
{
    /// <summary>既存アバターの骨格と登録IDを保って、差し替えたFBXの参照を反映します。</summary>
    public static class KusopandaRevision
    {
        private const string ModelPath = "Assets/Kusopanda/Models/Kusopanda.fbx";
        private const string PrefabPath = "Assets/Kusopanda/Kusopanda.prefab";
        private const string ScenePath = "Assets/Kusopanda/Kusopanda.unity";
        private const string PersonalScenePath = "Assets/LocalOnly/Kusopanda-個人用.unity";
        private const string ModelGuid = "59221a892f975b809947f0bd97cb968a";
        private const string PrefabGuid = "953ec8e649bad6c4e964ea94e74bad99";
        private const string SceneGuid = "10f1be91863be674dbc7f6fb75ad946d";

        // ----------------------------------------

        /// <summary>
        /// 機能: 既存Prefabのメッシュ・Avatar・描画範囲を更新し、既存シーンとSDK静的検査を確認します。
        /// 引数: なし。executeMethodでも呼び出せます。
        /// 返り値: void。失敗時はPrefabとシーンの保存前内容を復元して例外を送出します。
        /// </summary>
        [MenuItem("くそぱんだ/既存アバターへ改修を反映して検証")]
        public static void ApplyAndValidate()
        {
            var report = new RevisionReport();
            string activeScenePath = SceneManager.GetActiveScene().path;
            string targetScenePath = activeScenePath == PersonalScenePath ? PersonalScenePath : ScenePath;
            byte[] prefabBackup = null;
            byte[] sceneBackup = null;
            GameObject contents = null;
            bool saveAttempted = false;
            Exception failure = null;
            try
            {
                Require(!EditorApplication.isPlayingOrWillChangePlaymode, "再生を停止してください。");
                for (int index = 0; index < SceneManager.sceneCount; index++)
                    Require(!SceneManager.GetSceneAt(index).isDirty, "未保存のシーンがあります。保存してから実行してください。");
                CheckGuids();
                prefabBackup = File.ReadAllBytes(AbsolutePath(PrefabPath));
                sceneBackup = File.ReadAllBytes(AbsolutePath(targetScenePath));
                EditorSceneManager.OpenScene(targetScenePath, OpenSceneMode.Single);
                string originalBlueprintId = GetExpectedSceneAvatar().GetComponent<PipelineManager>().blueprintId ?? "";

                // ----------------------------------------

                AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                CheckGuids();
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
                SkinnedMeshRenderer sourceRenderer = GetRenderer(source);
                Animator sourceAnimator = source.GetComponent<Animator>();
                Require(sourceAnimator != null && sourceAnimator.avatar != null && sourceAnimator.avatar.isValid && sourceAnimator.avatar.isHuman,
                    "差し替えたFBXが有効なHumanoidではありません。");
                contents = PrefabUtility.LoadPrefabContents(PrefabPath);
                SkinnedMeshRenderer targetRenderer = GetRenderer(contents);
                CompareSkeleton(sourceRenderer, targetRenderer);
                Require(contents.GetComponent<PipelineManager>() != null &&
                    string.IsNullOrEmpty(contents.GetComponent<PipelineManager>().blueprintId), "既存PrefabのBlueprintが空ではありません。");
                Animator targetAnimator = contents.GetComponent<Animator>();
                Require(targetAnimator != null, "既存PrefabのAnimatorがありません。");
                targetRenderer.sharedMesh = sourceRenderer.sharedMesh;
                targetRenderer.localBounds = sourceRenderer.localBounds;
                targetAnimator.avatar = sourceAnimator.avatar;
                ValidateAvatar(contents, source, false);

                // ----------------------------------------

                saveAttempted = true;
                PrefabUtility.SaveAsPrefabAsset(contents, PrefabPath, out bool saved);
                Require(saved, "既存Prefabの保存に失敗しました。");
                PrefabUtility.UnloadPrefabContents(contents);
                contents = null;
                AssetDatabase.SaveAssets();
                EditorSceneManager.OpenScene(targetScenePath, OpenSceneMode.Single);
                GameObject avatar = ValidateCurrentRevision();
                Require((avatar.GetComponent<PipelineManager>().blueprintId ?? "") == originalBlueprintId, "改修前とBlueprint IDが異なります。");
                Require(EditorSceneManager.SaveScene(avatar.scene, targetScenePath), "既存シーンの保存に失敗しました。");
                KusopandaChecks.RunStaticChecks();
                GameObject savedAvatar = ValidateCurrentRevision();
                Require((savedAvatar.GetComponent<PipelineManager>().blueprintId ?? "") == originalBlueprintId, "保存後のBlueprint IDが異なります。");
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sourceRenderer.sharedMesh, out string meshGuid, out long meshId);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(sourceAnimator.avatar, out string avatarGuid, out long avatarId);
                report.FBXのGUID = meshGuid;
                report.メッシュのFileID = meshId;
                report.AvatarのFileID = avatarId;
                report.頂点数 = sourceRenderer.sharedMesh.vertexCount;
                report.三角形数 = (long)sourceRenderer.sharedMesh.GetIndexCount(0) / 3;
                report.ボーン数 = sourceRenderer.bones.Length;
                report.表情 = BlendShapeNames(sourceRenderer.sharedMesh);
                report.結果 = "既存Prefab・シーンへ反映し、参照・ID・SDK静的検査に合格";
                report.成功 = true;
            }
            catch (Exception exception)
            {
                failure = exception;
                report.エラー = exception.Message;
                if (contents != null)
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                    contents = null;
                }
                if (saveAttempted)
                {
                    try
                    {
                        File.WriteAllBytes(AbsolutePath(PrefabPath), prefabBackup);
                        File.WriteAllBytes(AbsolutePath(targetScenePath), sceneBackup);
                        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                        EditorSceneManager.OpenScene(targetScenePath, OpenSceneMode.Single);
                        GetExpectedSceneAvatar();
                        report.保存前内容への復元 = true;
                    }
                    catch (Exception restoreException)
                    {
                        report.復元エラー = restoreException.Message;
                    }
                }
            }
            finally
            {
                if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
                File.WriteAllText(AbsolutePath("改修検証.json"), JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
            }
            if (failure != null) throw new InvalidOperationException("改修の反映に失敗しました。改修検証.jsonを確認してください。", failure);
            Debug.Log("くそぱんだの改修を既存アバターへ反映しました。登録IDは維持しています。");
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 現在の既存シーンとPrefabが、差し替えたFBXを正しく参照しているか読み取り検証します。
        /// 引数: なし。
        /// 返り値: GameObject型。検証済みのシーン内アバター。不整合時は例外。
        /// </summary>
        public static GameObject ValidateCurrentRevision()
        {
            CheckGuids();
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            GameObject avatar = GetExpectedSceneAvatar();
            Require(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(avatar) == PrefabPath, "シーンが既存Prefabを参照していません。");
            ValidateAvatar(prefab, source, false);
            ValidateAvatar(avatar, source, true);
            return avatar;
        }

        /// <summary>
        /// 機能: 対象シーンにある唯一のアバターと登録情報を保持するコンポーネントを確認します。
        /// 引数: なし。
        /// 返り値: GameObject型。対象が一致しない場合は例外。
        /// </summary>
        private static GameObject GetExpectedSceneAvatar()
        {
            Scene scene = SceneManager.GetActiveScene();
            Require(scene.path == ScenePath || scene.path == PersonalScenePath, "くそぱんだの公開用シーンまたは個人用シーンを開いてください。");
            var avatars = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<VRCAvatarDescriptor>(true)).ToArray();
            Require(avatars.Length == 1 && avatars[0].name == "Kusopanda" && avatars[0].gameObject.activeInHierarchy,
                "有効なくそぱんだ1体だけのシーンで実行してください。");
            var pipeline = avatars[0].GetComponent<PipelineManager>();
            Require(pipeline != null, "アバターのルートにPipelineManagerがありません。");
            return avatars[0].gameObject;
        }

        /// <summary>
        /// 機能: 参照、表情、骨配列、描画範囲、Descriptorと登録IDを検証します。
        /// 引数: target、source（GameObject型）既存アバターとFBX、isScene（bool型）既存シーンかどうか。
        /// 返り値: void。不整合時は例外。
        /// </summary>
        private static void ValidateAvatar(GameObject target, GameObject source, bool isScene)
        {
            Require(target != null && source != null, "アバター素材が見つかりません。");
            SkinnedMeshRenderer renderer = GetRenderer(target);
            SkinnedMeshRenderer original = GetRenderer(source);
            Animator animator = target.GetComponent<Animator>();
            Animator sourceAnimator = source.GetComponent<Animator>();
            Require(animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman &&
                sourceAnimator != null && animator.avatar == sourceAnimator.avatar, "HumanoidまたはFBXのAvatar参照が一致しません。");
            Require(renderer.sharedMesh == original.sharedMesh, "既存Rendererが新FBXのメッシュを参照していません。");
            Require(renderer.sharedMaterials.Length == 1 && renderer.sharedMaterials[0] != null &&
                AssetDatabase.GetAssetPath(renderer.sharedMaterials[0]) == "Assets/Kusopanda/Panda.mat", "既存の1マテリアル構成と一致しません。");
            CompareSkeleton(original, renderer);
            Require((renderer.localBounds.center - original.localBounds.center).sqrMagnitude < 0.00000001f &&
                (renderer.localBounds.extents - original.localBounds.extents).sqrMagnitude < 0.00000001f, "描画範囲が新FBXと一致しません。");
            var descriptor = target.GetComponent<VRCAvatarDescriptor>();
            Require(descriptor != null && descriptor.lipSync == VRC_AvatarDescriptor.LipSyncStyle.JawFlapBlendShape &&
                descriptor.VisemeSkinnedMesh == renderer && descriptor.MouthOpenBlendShapeName == "JawOpen", "口パク設定が一致しません。");
            Require(descriptor.enableEyeLook && descriptor.customEyeLookSettings.eyelidType == VRCAvatarDescriptor.EyelidType.Blendshapes &&
                descriptor.customEyeLookSettings.eyelidsSkinnedMesh == renderer &&
                descriptor.customEyeLookSettings.eyelidsBlendshapes.SequenceEqual(new[] { 0, -1, -1 }), "まばたき設定が一致しません。");
            Require(Vector3.Distance(descriptor.ViewPosition, new Vector3(0f, 1.32f, 0.32f)) < 0.0001f, "視点が変更されています。");
            var pipeline = target.GetComponent<PipelineManager>();
            Require(pipeline != null && (isScene || string.IsNullOrEmpty(pipeline.blueprintId)), "プレハブのBlueprint IDが空であることを確認してください。");
        }

        /// <summary>
        /// 機能: 骨21本の順序・名前・姿勢とRendererの座標系が一致することを確認します。
        /// 引数: source、target（SkinnedMeshRenderer型）新FBXと既存Renderer。
        /// 返り値: void。不一致時は例外。
        /// </summary>
        private static void CompareSkeleton(SkinnedMeshRenderer source, SkinnedMeshRenderer target)
        {
            Require(source.bones.Length == 21 && target.bones.Length == 21, "骨の数が21本ではありません。");
            for (int index = 0; index < source.bones.Length; index++)
            {
                Transform left = source.bones[index];
                Transform right = target.bones[index];
                Require(left != null && right != null && left.name == right.name, "骨の順序または名前が一致しません: " + index);
                Require((left.localPosition - right.localPosition).sqrMagnitude < 0.00000001f &&
                    Quaternion.Angle(left.localRotation, right.localRotation) < 0.01f &&
                    (left.localScale - right.localScale).sqrMagnitude < 0.00000001f, "骨の姿勢が変更されています: " + left.name);
            }
            Require(source.rootBone != null && target.rootBone != null && source.rootBone.name == target.rootBone.name, "ルートボーンが一致しません。");
            Require((source.transform.localPosition - target.transform.localPosition).sqrMagnitude < 0.00000001f &&
                Quaternion.Angle(source.transform.localRotation, target.transform.localRotation) < 0.01f &&
                (source.transform.localScale - target.transform.localScale).sqrMagnitude < 0.00000001f, "Rendererの座標系が一致しません。");
        }

        /// <summary>
        /// 機能: 唯一の本体Rendererと3種類の表情順を確認します。
        /// 引数: root（GameObject型）モデルまたはアバター。
        /// 返り値: SkinnedMeshRenderer型。不正な場合は例外。
        /// </summary>
        private static SkinnedMeshRenderer GetRenderer(GameObject root)
        {
            Require(root != null, "モデルがありません。");
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Require(renderers.Length == 1 && renderers[0].name == "PandaBody" && renderers[0].sharedMesh != null, "本体メッシュが1個ではありません。");
            Require(renderers[0].sharedMesh.subMeshCount == 1 &&
                BlendShapeNames(renderers[0].sharedMesh).SequenceEqual(new[] { "Blink", "JawOpen", "Happy" }), "サブメッシュ数または表情順が変更されています。");
            return renderers[0];
        }

        /// <summary>
        /// 機能: 表情名を保存順に取得します。
        /// 引数: mesh（Mesh型）本体メッシュ。
        /// 返り値: string[]型。表情名の配列。
        /// </summary>
        private static string[] BlendShapeNames(Mesh mesh)
        {
            return Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).ToArray();
        }

        /// <summary>
        /// 機能: モデル・Prefab・シーンのGUIDが既存値を保持しているか確認します。
        /// 引数: なし。
        /// 返り値: void。不一致時は例外。
        /// </summary>
        private static void CheckGuids()
        {
            Require(AssetDatabase.AssetPathToGUID(ModelPath) == ModelGuid && AssetDatabase.AssetPathToGUID(PrefabPath) == PrefabGuid &&
                AssetDatabase.AssetPathToGUID(ScenePath) == SceneGuid, "既存アセットのGUIDが変わっています。metaを確認してください。");
        }

        /// <summary>
        /// 機能: プロジェクトからの相対パスを絶対パスに変換します。
        /// 引数: relative（string型）相対パス。
        /// 返り値: string型。絶対パス。
        /// </summary>
        private static string AbsolutePath(string relative)
        {
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, relative);
        }

        /// <summary>
        /// 機能: 検証条件の不成立を例外で通知します。
        /// 引数: condition（bool型）条件、message（string型）理由。
        /// 返り値: void。不成立時は例外。
        /// </summary>
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [Serializable]
        private sealed class RevisionReport
        {
            public bool 成功;
            public string 結果 = "改修の反映は未完了";
            public string 実行時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o");
            public string FBXのGUID = "";
            public long メッシュのFileID;
            public long AvatarのFileID;
            public int 頂点数;
            public long 三角形数;
            public int ボーン数;
            public string[] 表情 = Array.Empty<string>();
            public bool 保存前内容への復元;
            public string エラー = "";
            public string 復元エラー = "";
            public string 復元範囲 = "失敗時はPrefabとシーンの保存前内容を復元。差し替えたFBX自体は変更しません。";
        }
    }
}

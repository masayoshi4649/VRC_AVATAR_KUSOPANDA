using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Kusopanda.Editor
{
    /// <summary>
    /// くそぱんだのモデルから、PC版VRChat用のプレハブとシーンを作成します。
    /// VRChat SDKの型は実行時に検索するため、SDK未導入でもコンパイルできます。
    /// </summary>
    public static class KusopandaSetup
    {
        internal const string ModelPath = "Assets/Kusopanda/Models/Kusopanda.fbx";
        internal const string TexturePath = "Assets/Kusopanda/Textures/PandaPalette.png";
        private const string DescriptorTypeName = "VRC.SDK3.Avatars.Components.VRCAvatarDescriptor";
        private static readonly Vector3 ExpectedViewPosition = new Vector3(0f, 1.32f, 0.32f);

        private static readonly HumanBodyBones[] HumanBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest,
            HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot, HumanBodyBones.RightToes
        };

        // ----------------------------------------

        /// <summary>
        /// 機能: コマンドラインのexecuteMethodから、アバター生成と検証を実行します。
        /// 引数: なし。Unityをbatchmodeで起動してください。
        /// 返り値: void。失敗時は例外を送出し、Unityの終了コードを1にします。
        /// </summary>
        public static void CreateAvatarBatch()
        {
            if (!Application.isBatchMode)
            {
                throw new InvalidOperationException("無人実行にはUnityの-batchmodeオプションが必要です。");
            }
            CreateAvatar();
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 素材を確認し、Humanoidと表情を設定したプレハブとシーンを保存します。
        /// 引数: なし。
        /// 返り値: void。失敗時はエディターに原因を表示します。
        /// </summary>
        [MenuItem("くそぱんだ/アバターを作成")]
        private static void CreateAvatar()
        {
            var report = new AvatarValidationReport
            {
                検証結果 = "実行中",
                検証時刻 = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9)).ToString("o"),
                Unityバージョン = Application.unityVersion,
                バッチ実行 = Application.isBatchMode
            };
            try
            {
                Type descriptorType = FindComponentType(DescriptorTypeName);
                if (descriptorType == null)
                {
                    throw new InvalidOperationException(
                        "VRChat SDK - Avatarsが見つかりません。Creator Companionでアバター用プロジェクトを作成し、この素材を導入してください。");
                }

                var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
                var textureImporter = AssetImporter.GetAtPath(TexturePath) as TextureImporter;
                if (textureImporter != null)
                {
                    textureImporter.textureShape = TextureImporterShape.Texture2D;
                    textureImporter.SaveAndReimport();
                }
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
                Shader shader = Shader.Find("Standard");
                if (importer == null || texture == null || shader == null)
                {
                    throw new InvalidOperationException(
                        "素材の読み込みに失敗しました。モデル=" + (importer != null) +
                        "、パレット画像=" + (texture != null) + "、Standardシェーダー=" + (shader != null));
                }

                ConfigureModelImporter(importer);
                importer.SaveAndReimport();
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
                RecordModelValidation(model, report);
                var modelAnimator = model != null ? model.GetComponent<Animator>() : null;
                if (modelAnimator == null || modelAnimator.avatar == null ||
                    !modelAnimator.avatar.isValid || !modelAnimator.avatar.isHuman)
                {
                    throw new InvalidOperationException(
                        "Humanoidの生成に失敗しました。Kusopanda.fbxのRigを開き、Configureでボーン対応とTポーズを確認してください。");
                }

                var sourceRenderers = model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (sourceRenderers.Length != 1 || sourceRenderers[0].sharedMesh == null)
                {
                    throw new InvalidOperationException("本体のスキンメッシュが1個のモデルを使用してください。");
                }
                FindBlendShape(sourceRenderers[0].sharedMesh, "Blink");
                FindBlendShape(sourceRenderers[0].sharedMesh, "JawOpen");
                FindBlendShape(sourceRenderers[0].sharedMesh, "Happy");

                // ----------------------------------------

                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                {
                    report.検証結果 = "キャンセル";
                    WriteValidationReport(report);
                    return;
                }

                string materialPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Kusopanda/Panda.mat");
                string prefabPath = AssetDatabase.GenerateUniqueAssetPath("Assets/Kusopanda/Kusopanda.prefab");
                string scenePath = AssetDatabase.GenerateUniqueAssetPath("Assets/Kusopanda/Kusopanda.unity");
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                Camera previewCamera = Camera.main;
                if (previewCamera != null)
                {
                    previewCamera.transform.position = new Vector3(0f, 1.1f, 3.5f);
                    previewCamera.transform.LookAt(new Vector3(0f, 1f, 0f));
                }
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instance.name = "Kusopanda";
                instance.transform.position = Vector3.zero;

                var material = new Material(shader)
                {
                    name = "Panda",
                    mainTexture = texture,
                    color = Color.white
                };
                material.SetFloat("_Metallic", 0f);
                material.SetFloat("_Glossiness", 0.12f);
                AssetDatabase.CreateAsset(material, materialPath);

                var renderer = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
                renderer.sharedMaterials = new[] { material };
                renderer.quality = SkinQuality.Bone4;
                renderer.updateWhenOffscreen = false;
                var animator = instance.GetComponent<Animator>();
                animator.applyRootMotion = false;
                animator.runtimeAnimatorController = null;
                ConfigureDescriptor(instance, descriptorType, renderer);
                Type pipelineType = FindComponentType("VRC.Core.PipelineManager");
                if (pipelineType == null)
                {
                    throw new InvalidOperationException("VRChat SDKのPipelineManagerが見つかりません。");
                }
                if (instance.GetComponent(pipelineType) == null)
                {
                    instance.AddComponent(pipelineType);
                }

                // ----------------------------------------

                GameObject prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(
                    instance, prefabPath, InteractionMode.AutomatedAction);
                if (prefab == null || !EditorSceneManager.SaveScene(scene, scenePath))
                {
                    throw new InvalidOperationException("プレハブまたはシーンの保存に失敗しました。書き込み先を確認してください。");
                }

                AssetDatabase.SaveAssets();
                ValidateSavedAvatar(prefabPath, scenePath, materialPath, descriptorType, report);
                WriteValidationReport(report);
                if (!Application.isBatchMode)
                {
                    Selection.activeGameObject = instance;
                    if (SceneView.lastActiveSceneView != null)
                    {
                        SceneView.lastActiveSceneView.FrameSelected();
                    }
                    EditorUtility.DisplayDialog(
                        "くそぱんだ",
                        "アバターを作成しました。\n\nVRChat SDKのBuilderで検証し、まずPC版のBuild & Testを実行してください。\n\n保存先:\n" + prefabPath + "\n" + scenePath,
                        "閉じる");
                }
                Debug.Log("くそぱんだを作成しました。\n" + prefabPath + "\n" + scenePath, instance);
            }
            catch (Exception exception)
            {
                report.検証結果 = "失敗";
                report.エラー = exception.Message;
                try
                {
                    WriteValidationReport(report);
                }
                catch (Exception reportException)
                {
                    Debug.LogError("導入検証.jsonを書き込めませんでした: " + reportException.Message);
                }
                Debug.LogException(exception);
                if (Application.isBatchMode)
                {
                    throw;
                }
                EditorUtility.DisplayDialog("くそぱんだの作成を中断しました", exception.Message, "閉じる");
            }
        }

        // ----------------------------------------

        /// <summary>
        /// 日本語JSONとして保存するUnity内の導入検証結果です。
        /// VRChatへのログインやアップロードは検証項目に含めません。
        /// </summary>
        [Serializable]
        private sealed class AvatarValidationReport
        {
            public string 検証結果 = "未実施";
            public string 検証時刻 = "";
            public string Unityバージョン = "";
            public bool バッチ実行;
            public bool Animatorあり;
            public bool Avatarあり;
            public bool Avatar有効;
            public bool ヒューマノイド;
            public int 人型ボーン対応数;
            public int スキンメッシュ数;
            public string[] ブレンドシェイプ名 = Array.Empty<string>();
            public bool Descriptorあり;
            public Vector3 視点;
            public string プレハブ = "";
            public string シーン = "";
            public string マテリアル = "";
            public string エラー = "";
            public string 検証範囲 = "Unity内の導入と保存を検証。VRChat SDKビルドとVRChat内の実動作は対象外。";
        }

        /// <summary>
        /// 機能: モデルまたはプレハブの人型アバター、メッシュ、表情の状態を記録します。
        /// 引数: avatarObject（GameObject型）対象、report（AvatarValidationReport型）記録先。
        /// 返り値: void。対象が存在しない場合は初期状態のまま記録します。
        /// </summary>
        private static void RecordModelValidation(GameObject avatarObject, AvatarValidationReport report)
        {
            if (avatarObject == null)
            {
                return;
            }
            Animator animator = avatarObject.GetComponent<Animator>();
            report.Animatorあり = animator != null;
            report.Avatarあり = animator != null && animator.avatar != null;
            report.Avatar有効 = report.Avatarあり && animator.avatar.isValid;
            report.ヒューマノイド = report.Avatarあり && animator.avatar.isHuman;
            report.人型ボーン対応数 = 0;
            if (report.Avatar有効 && report.ヒューマノイド)
            {
                foreach (HumanBodyBones bone in HumanBones)
                {
                    if (animator.GetBoneTransform(bone) != null)
                    {
                        report.人型ボーン対応数++;
                    }
                }
            }

            // ----------------------------------------

            var renderers = avatarObject.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            report.スキンメッシュ数 = renderers.Length;
            report.ブレンドシェイプ名 = Array.Empty<string>();
            if (renderers.Length == 1 && renderers[0].sharedMesh != null)
            {
                Mesh mesh = renderers[0].sharedMesh;
                var names = new string[mesh.blendShapeCount];
                for (int index = 0; index < names.Length; index++)
                {
                    names[index] = mesh.GetBlendShapeName(index);
                }
                report.ブレンドシェイプ名 = names;
            }
        }

        /// <summary>
        /// 機能: 保存したプレハブを取得し、人型アバター、表情、Descriptorの視点を検証します。
        /// 引数: prefabPath、scenePath、materialPath（各string型）保存先、descriptorType（Type型）SDKの型、report（AvatarValidationReport型）結果。
        /// 返り値: void。必要な設定と一致しない場合は例外。
        /// </summary>
        private static void ValidateSavedAvatar(string prefabPath, string scenePath, string materialPath,
            Type descriptorType, AvatarValidationReport report)
        {
            report.プレハブ = prefabPath;
            report.シーン = scenePath;
            report.マテリアル = materialPath;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                throw new InvalidOperationException("保存したプレハブを読み込めませんでした。");
            }
            RecordModelValidation(prefab, report);
            Component descriptor = prefab.GetComponent(descriptorType);
            report.Descriptorあり = descriptor != null;
            if (descriptor != null)
            {
                var serialized = new SerializedObject(descriptor);
                report.視点 = RequireProperty(serialized, "ViewPosition").vector3Value;
            }

            // ----------------------------------------

            if (!report.Avatar有効 || !report.ヒューマノイド || report.人型ボーン対応数 != HumanBones.Length)
            {
                throw new InvalidOperationException("保存後のHumanoidまたは21本のボーン対応が不正です。");
            }
            var renderers = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers.Length != 1 || renderers[0].sharedMesh == null)
            {
                throw new InvalidOperationException("保存後の本体スキンメッシュが不正です。");
            }
            FindBlendShape(renderers[0].sharedMesh, "Blink");
            FindBlendShape(renderers[0].sharedMesh, "JawOpen");
            FindBlendShape(renderers[0].sharedMesh, "Happy");
            if (!report.Descriptorあり || Vector3.Distance(report.視点, ExpectedViewPosition) > 0.0001f)
            {
                throw new InvalidOperationException("保存後のDescriptorまたは視点位置が不正です。");
            }
            report.検証結果 = "成功";
        }

        /// <summary>
        /// 機能: プロジェクト直下の導入検証.jsonをUTF-8で保存します。
        /// 引数: report（AvatarValidationReport型）最新の実行結果。
        /// 返り値: void。書き込みに失敗した場合は例外。
        /// </summary>
        private static void WriteValidationReport(AvatarValidationReport report)
        {
            string projectPath = Directory.GetParent(Application.dataPath).FullName;
            string reportPath = Path.Combine(projectPath, "導入検証.json");
            File.WriteAllText(reportPath, JsonUtility.ToJson(report, true) + Environment.NewLine, new UTF8Encoding(false));
            Debug.Log("導入検証結果: " + report.検証結果 + "\n" + reportPath);
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: FBXのHumanoid、ボーン対応、スキンと表情の取り込み条件を設定します。
        /// 引数: importer（ModelImporter型）対象FBXのインポーター。
        /// 返り値: void。
        /// </summary>
        internal static void ConfigureModelImporter(ModelImporter importer)
        {
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.bakeAxisConversion = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = false;
            importer.importBlendShapes = true;
            importer.importBlendShapeNormals = ModelImporterNormals.None;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.importCameras = false;
            importer.importLights = false;
            importer.optimizeGameObjects = false;
            importer.optimizeBones = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.isReadable = true;

            // ----------------------------------------

            HumanDescription description = importer.humanDescription;
            var mapping = new HumanBone[HumanBones.Length];
            for (int index = 0; index < HumanBones.Length; index++)
            {
                HumanBodyBones bone = HumanBones[index];
                mapping[index] = new HumanBone
                {
                    humanName = HumanTrait.BoneName[(int)bone],
                    boneName = bone.ToString(),
                    limit = new HumanLimit { useDefaultValues = true }
                };
            }
            description.human = mapping;
            description.upperArmTwist = 0.5f;
            description.lowerArmTwist = 0.5f;
            description.upperLegTwist = 0.5f;
            description.lowerLegTwist = 0.5f;
            description.armStretch = 0.05f;
            description.legStretch = 0.05f;
            description.feetSpacing = 0f;
            description.hasTranslationDoF = false;
            importer.humanDescription = description;
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 導入済みアセンブリから指定したコンポーネントを検索します。
        /// 引数: typeName（string型）完全修飾型名。
        /// 返り値: Type型。SDK未導入の場合はnull。
        /// </summary>
        private static Type FindComponentType(string typeName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(typeName, false);
                if (type != null && typeof(Component).IsAssignableFrom(type))
                {
                    return type;
                }
            }
            return null;
        }

        /// <summary>
        /// 機能: 名前またはFBXで付与された接頭辞を含む名前から表情の番号を求めます。
        /// 引数: mesh（Mesh型）本体メッシュ、name（string型）表情名。
        /// 返り値: int型。該当するブレンドシェイプ番号。存在しない場合は例外。
        /// </summary>
        private static int FindBlendShape(Mesh mesh, string name)
        {
            for (int index = 0; index < mesh.blendShapeCount; index++)
            {
                string candidate = mesh.GetBlendShapeName(index);
                if (candidate == name || candidate.EndsWith("." + name, StringComparison.Ordinal))
                {
                    return index;
                }
            }
            throw new InvalidOperationException("モデルに必要な表情がありません: " + name);
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: 視点、音声連動の口、自動まばたき、標準アニメーションを設定します。
        /// 引数: instance（GameObject型）アバター、descriptorType（Type型）SDKの型、renderer（SkinnedMeshRenderer型）本体。
        /// 返り値: void。SDKの設定項目が異なる場合は例外。
        /// </summary>
        private static void ConfigureDescriptor(GameObject instance, Type descriptorType, SkinnedMeshRenderer renderer)
        {
            Component descriptor = instance.AddComponent(descriptorType);
            var serialized = new SerializedObject(descriptor);
            RequireProperty(serialized, "ViewPosition").vector3Value = ExpectedViewPosition;
            SetEnum(RequireProperty(serialized, "lipSync"), "JawFlapBlendShape");
            RequireProperty(serialized, "VisemeSkinnedMesh").objectReferenceValue = renderer;
            int mouthIndex = FindBlendShape(renderer.sharedMesh, "JawOpen");
            RequireProperty(serialized, "MouthOpenBlendShapeName").stringValue = renderer.sharedMesh.GetBlendShapeName(mouthIndex);

            // ----------------------------------------

            RequireProperty(serialized, "enableEyeLook").boolValue = true;
            SetEnum(RequireProperty(serialized, "customEyeLookSettings.eyelidType"), "Blendshapes");
            RequireProperty(serialized, "customEyeLookSettings.eyelidsSkinnedMesh").objectReferenceValue = renderer;
            SerializedProperty eyelids = RequireProperty(serialized, "customEyeLookSettings.eyelidsBlendshapes");
            eyelids.arraySize = 3;
            eyelids.GetArrayElementAtIndex(0).intValue = FindBlendShape(renderer.sharedMesh, "Blink");
            eyelids.GetArrayElementAtIndex(1).intValue = -1;
            eyelids.GetArrayElementAtIndex(2).intValue = -1;
            RequireProperty(serialized, "customEyeLookSettings.eyeMovement.confidence").floatValue = 0.5f;
            RequireProperty(serialized, "customEyeLookSettings.eyeMovement.excitement").floatValue = 0.5f;

            // ----------------------------------------

            RequireProperty(serialized, "customizeAnimationLayers").boolValue = false;
            SetDefaultLayers(RequireProperty(serialized, "baseAnimationLayers"),
                new[] { "Base", "Additive", "Gesture", "Action", "FX" });
            SetDefaultLayers(RequireProperty(serialized, "specialAnimationLayers"),
                new[] { "Sitting", "TPose", "IKPose" });
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(descriptor);
        }

        /// <summary>
        /// 機能: SDK標準の歩行、ジェスチャー、着座などのレイヤーを設定します。
        /// 引数: layers（SerializedProperty型）レイヤー配列、names（string[]型）列挙値の名前。
        /// 返り値: void。
        /// </summary>
        private static void SetDefaultLayers(SerializedProperty layers, string[] names)
        {
            layers.arraySize = names.Length;
            for (int index = 0; index < names.Length; index++)
            {
                SerializedProperty layer = layers.GetArrayElementAtIndex(index);
                SetEnum(layer.FindPropertyRelative("type"), names[index]);
                layer.FindPropertyRelative("isDefault").boolValue = true;
                layer.FindPropertyRelative("animatorController").objectReferenceValue = null;
            }
        }

        /// <summary>
        /// 機能: 必須のシリアライズ項目を取得し、SDKとの不整合を明示します。
        /// 引数: serialized（SerializedObject型）対象、path（string型）項目パス。
        /// 返り値: SerializedProperty型。存在しない場合は例外。
        /// </summary>
        private static SerializedProperty RequireProperty(SerializedObject serialized, string path)
        {
            SerializedProperty property = serialized.FindProperty(path);
            if (property == null)
            {
                throw new InvalidOperationException("VRChat SDKの設定項目が見つかりません: " + path);
            }
            return property;
        }

        /// <summary>
        /// 機能: 数値への依存を避け、名前でSDKの列挙値を設定します。
        /// 引数: property（SerializedProperty型）列挙項目、name（string型）設定する列挙名。
        /// 返り値: void。項目または列挙値が存在しない場合は例外。
        /// </summary>
        private static void SetEnum(SerializedProperty property, string name)
        {
            if (property == null)
            {
                throw new InvalidOperationException("VRChat SDKの列挙項目が見つかりません: " + name);
            }
            int index = Array.IndexOf(property.enumNames, name);
            if (index < 0)
            {
                throw new InvalidOperationException("VRChat SDKの列挙値が見つかりません: " + name);
            }
            property.enumValueIndex = index;
        }
    }

    // ----------------------------------------

    /// <summary>
    /// くそぱんだの同梱素材だけに、必要なインポート条件を適用します。
    /// </summary>
    internal sealed class KusopandaAssetPostprocessor : AssetPostprocessor
    {
        /// <summary>
        /// 機能: 指定FBXの初回取り込み時にもHumanoidと表情を有効にします。
        /// 引数: なし。
        /// 返り値: void。
        /// </summary>
        private void OnPreprocessModel()
        {
            if (assetPath == KusopandaSetup.ModelPath)
            {
                KusopandaSetup.ConfigureModelImporter((ModelImporter)assetImporter);
            }
        }

        // ----------------------------------------

        /// <summary>
        /// 機能: パレットの隣接色の混入を防ぎ、色をそのまま取り込みます。
        /// 引数: なし。
        /// 返り値: void。
        /// </summary>
        private void OnPreprocessTexture()
        {
            if (assetPath != KusopandaSetup.TexturePath)
            {
                return;
            }
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.textureShape = TextureImporterShape.Texture2D;
            importer.sRGBTexture = true;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}

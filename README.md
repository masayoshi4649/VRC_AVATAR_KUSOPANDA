# くそぱんだ

頭と両手にチョコ色の巻きウンチを載せた、PC版VRChat用のパンダです。ミトン型の手にはピンクの肉球があり、鼻の下のW字の口が声に合わせて開きます。

![頭と両手に巻きウンチを載せた、白黒のくそぱんだ](previews/07_VRChatサムネイル.png)

## Unityで開く

1. このリポジトリをクローンするか、GitHubの「Code → Download ZIP」から取得して展開します。
2. VRChat Creator Companionの「Projects → Add Existing Project」で、中にある `VRChatProject` フォルダを選びます。
3. 「Manage Project」で不足パッケージを復元し、Unity **2022.3.22f1** で開きます。制作時の依存関係はVRChat SDK Base／Avatars **3.10.5** とVPM Resolver **0.1.29** です。VPMのコマンドを使う場合は、リポジトリ直下で `vpm resolve project VRChatProject` を実行できます。
4. Projectウィンドウで `Assets/Kusopanda/Kusopanda.unity` を開きます。「VRChat SDK → Show Control Panel」のBuilderでWindowsを選び、「Build & Test」からローカルで試せます。

すでにVRChat用のアバタープロジェクトがある場合は、同じSDKを用意し、配布版の `Kusopanda_PC.unitypackage` をインポートして上記のシーンを開けます。[配布ファイル](https://github.com/masayoshi4649/VRC_AVATAR_KUSOPANDA/releases/latest) · [Creator Companionの導入](https://vcc.docs.vrchat.com/guides/getting-started/) · [VPMの復元コマンド](https://vcc.docs.vrchat.com/vpm/cli/)

## モデルを改良する

| 編集したいもの | ファイル |
| --- | --- |
| 形状・骨格・表情 | [Blender 4.5.3の編集データ](deliverables/Kusopanda.blend) |
| 手続き生成する形状・配色 | [モデル生成スクリプト](scripts/create_avatar.py) |
| Unityでの材質・視点・口パク設定 | [プレハブとマテリアル](VRChatProject/Assets/Kusopanda) |
| Unity用モデル・配色画像 | [FBX](VRChatProject/Assets/Kusopanda/Models/Kusopanda.fbx) · [配色画像](VRChatProject/Assets/Kusopanda/Textures/PandaPalette.png) |
| 表情や関節の見え方 | [正面・背面・口の開閉・手首の追従などの画像14枚](previews) |

Blenderの画像エディターで配色を描き替えた場合は「画像 → パック」で画像をモデルに内包します。直接編集したら、`Kusopanda.blend` を保存し、下の2行でFBXとUnity用の配色画像を書き出し、FBXを再取込して検証します。PowerShellでリポジトリ直下から実行してください。`blender` はBlender 4.5.3の実行コマンドです。PATHに登録していない場合は `& 'Blenderの実行ファイルのパス'` に置き換えてください。[Blender 4.5.3 Windows版（公式ZIP）](https://download.blender.org/release/Blender4.5/blender-4.5.3-windows-x64.zip)

```powershell
blender --background --factory-startup --python-exit-code 1 --python scripts/create_avatar.py -- --export-only
blender --background --factory-startup --python-exit-code 1 --python scripts/verify_avatar.py -- --no-render
```

生成スクリプトから作り直す場合は、1行目の `--export-only` を `--no-render` に変更します。こちらは手編集したBlenderファイルも上書きするため、必要な変更を先にコミットしてください。Unityに戻り、「くそぱんだ → 既存アバターへ改修を反映して検証」でプレハブとシーンに反映します。

プレビューも更新する場合は、生成と検証の `--no-render` を外すと、それぞれ画像01〜05と06を撮影します。続けて同じBlenderの `--python` に `scripts/render_thumbnail.py`、`scripts/render_mouth_hands.py` を指定すると、画像07と08〜14を更新できます。配布ファイルは `python scripts/package_avatar.py` で `deliverables/` に出力します。

## 自分のアバターとして使う

公開シーンのBlueprint IDは空です。登録するときはUnityの「File → Save As」で `Assets/LocalOnly/Kusopanda-個人用.unity` としてシーンを保存し、SDKのBuilderを使ってください。このフォルダはGitの管理対象外です。自分が所有する既存のアバターを更新する場合は、個人用シーンのルートにあるPipeline ManagerへそのBlueprint IDを設定し、Builder上の更新先を確認してからアップロードします。[VRChatのアバター作成・アップロード手順](https://creators.vrchat.com/avatars/creating-your-first-avatar/)

## 仕様と確認範囲

高さ約1.94 m、三角形31,472枚、ボーン21本、スキンメッシュ1個、マテリアル1個です。`Blink` はまばたき、`JawOpen` は口パク、`Happy` は笑顔用のシェイプキーです。`Happy` をゲーム内から選ぶ場合は表情メニューへの割り当てが必要です。[モデル情報](deliverables/モデル情報.json) · [BlenderとFBXの検証結果](deliverables/検証結果.json)

公開用のファイルからSDKを復元し、Unityでプレハブとシーンへの改修反映を検証しました。Humanoidは有効で、欠落マテリアル・禁止コンポーネントは各0件、PC向けの推定評価は「非常に良い」です。制作時のWindows向けSDK Build & Testも成功しています。SDKには身長と骨盤から太腿の角度についての注意が表示されます。今回公開した版のゲーム内での歩行・口パク・まばたき・フルトラッキングの実機動作は未確認です。

## ライセンス

このリポジトリで制作したモデル、テクスチャ、プレビュー画像、スクリプト、プレハブ、シーンはMITライセンスで利用できます。改変や再配布の際は著作権表示とライセンス本文を同梱してください。[MITライセンス全文](LICENSE)

Unityプロジェクトの設定はVRChat公式アバターテンプレートを基にしています。VRChat SDKやテンプレートなどの外部提供物には各提供元の利用条件が適用されます。SDKはCreator CompanionまたはVPMで取得します。[公式テンプレート](https://github.com/vrchat-community/template-avatar) · [VRChat SDKの利用条件](https://hello.vrchat.com/legal/sdk)

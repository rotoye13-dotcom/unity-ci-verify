# Unity CI検証（GitHub Actions + GameCI）

Unity 2022.3.22f1 の検証を無料CIで回すためのリポジトリ一式。
手動実行（workflow_dispatch）で EditMode テストを走らせ、
結果JSONとスクリーンショットを artifact に保存する。

## 検証内容

1. **第115弾「髪が服を貫通するのを防ぐ支援チェッカー」**
   ダミーアバター（ロングヘア＋パーカー想定の箱メッシュ＋
   PhysBoneスタブ）でスキャン → コライダー生成・登録 →
   登録読み戻し検証までをバッチ実行する。
2. **パリピ砲 v8**
   ダミーアバター配下に生成し、Stageと要素数を確認する。
   音源は含めないため、生成確認のみ（再生・音ハメは対象外）。

結果は artifact `unity-verify-results` の `result.json` /
`screenshot.png` で確認する。スクリーンショットは
グラフィックス無効環境では失敗する場合があり、その旨が
result.json に記録される。

## 含まれるもの・含まれないもの（public repo前提）

- 含む: 自作コードのみ最小コピー
  （`Assets/HairClothingPenetration/`、`Assets/ParipiCannon/` の
  Editor・Shaders・Textures）。テクスチャは商用利用可の
  フリー素材加工品。
- 含まない: 音源入りパリピ砲の音声、購入アバター、
  個人情報、ライセンスファイル、パスワード。
- `Assets/VerifyStubs/` は本物のVRChat SDKではない。
  型名・候補プロパティ名で検出するロジックをSDKなしで
  検証するためのスタブ。実SDKでの照合は別途必要。

ツール更新時は、このリポジトリ内のコピーを差し替えて
コミットする（workflow側での外部取得はしない）。

## ロト本人の手が要る手順（最小）

### 1. GitHubリポジトリ作成とpush
- GitHubで新規リポジトリを作成する（public / private どちらでも可。
  無料枠は public が無制限、private は月2,000分まで）。
- このフォルダ一式を push する。

### 2. Unityライセンス（.ulf）の取得
GameCI は Personal ライセンスでも動くが、ライセンスファイルが要る。

1. Unity Hub でサインインし、Personal ライセンスを有効化する。
2. ライセンスファイル `.ulf` を探す:
   - macOS: `/Library/Application Support/Unity/Unity_lic.ulf`
     （無ければ `~/Library/Application Support/Unity/`）
   - Windows: `C:\ProgramData\Unity\Unity_lic.ulf`
3. `.ulf` の中身（XMLテキスト全体）をコピーする。
   **この内容は公開しないこと。Secretsにだけ入れる。**

### 3. Secrets登録
リポジトリの Settings → Secrets and variables → Actions →
New repository secret で3つ登録する:

| 名前 | 値 |
|---|---|
| `UNITY_LICENSE` | `.ulf` の中身全体 |
| `UNITY_EMAIL` | Unityアカウントのメールアドレス |
| `UNITY_PASSWORD` | Unityアカウントのパスワード |

### 4. Actions実行
Actions タブ → 「Unity Verify (2022.3.22f1)」→ Run workflow。
完了後、実行ページ下部の artifact `unity-verify-results` を
ダウンロードして `result.json` と `screenshot.png` を確認する。

## 注意

- ライセンス・パスワードは Secrets 以外に書かない。
  リポジトリやログに出さない。
- Unityの利用規約上、CIでの利用はライセンス形態の範囲内で。
  Personal ライセンスの条件は Unity 公式で確認すること。
- パリピ砲の生成は確認ダイアログを伴うため、batchmodeで
  抑止されて Stage が生成されない場合がある。その場合は
  result.json の notes に記録される。

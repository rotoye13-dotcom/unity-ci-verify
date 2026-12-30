// 髪が服を貫通するのを防ぐ支援チェッカー - editor window
// (Japanese UI). 解析は読み取り専用。書き込みはプレビュー
// 一覧＋Sceneマーカー＋確認ダイアログ（バックアップ
// 注意つき）＋Undo対応の明示ボタンだけ。勝手に適用しない。
// 既存設定は変更せず、追加のみ。
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace CloverTools.HairClothingPenetration
{
    public sealed class HairClothingPenetrationWindow : EditorWindow
    {
        const string PrefPrefix =
            "CloverTools.HairClothingPenetration.";
        GameObject _avatar;
        bool _includeInactive = true;
        bool _register = true;
        // Sceneマーカーは既定OFF（邪魔にならないよう）
        bool _showMarkers = false;
        // 強さプリセット既定は「強」、配置は服側＋体側併用
        int _strengthIndex = 2; // 0弱 1標準 2強
        int _placementModeIndex = 2; // 0服側のみ 1体側のみ 2併用
        static readonly string[] StrengthOptions =
            { "弱", "標準", "強（既定）" };
        static readonly string[] PlacementModeOptions =
            { "服側のみ", "体側のみ", "服側＋体側の併用（既定）" };
        StrengthPreset Strength => _strengthIndex == 0
            ? StrengthPreset.Weak
            : _strengthIndex == 1 ? StrengthPreset.Standard
            : StrengthPreset.Strong;
        ColliderPlacementMode PlacementMode =>
            _placementModeIndex == 0
                ? ColliderPlacementMode.ClothingOnly
                : _placementModeIndex == 1
                    ? ColliderPlacementMode.BodyOnly
                    : ColliderPlacementMode.ClothingAndBody;
        PenetrationSnapshot _snap;
        readonly HashSet<int> _selected = new HashSet<int>();
        Vector2 _scroll;
        string _status = "";
        string _manualSteps = "";

        [MenuItem("Tools/髪・服貫通防止支援チェッカー")]
        static void Open()
        {
            var w = GetWindow<HairClothingPenetrationWindow>(
                "髪・服貫通防止");
            w.minSize = new Vector2(480, 600);
            w.Show();
        }

        void OnEnable()
        {
            _includeInactive = EditorPrefs.GetBool(
                PrefPrefix + "includeInactive", true);
            _register = EditorPrefs.GetBool(
                PrefPrefix + "register", true);
            _showMarkers = EditorPrefs.GetBool(
                PrefPrefix + "showMarkers", false);
            _strengthIndex = EditorPrefs.GetInt(
                PrefPrefix + "strengthIndex", 2);
            _placementModeIndex = EditorPrefs.GetInt(
                PrefPrefix + "placementModeIndex", 2);
            SceneView.duringSceneGui += OnSceneGui;
        }

        void OnDisable()
        {
            EditorPrefs.SetBool(PrefPrefix + "includeInactive",
                _includeInactive);
            EditorPrefs.SetBool(PrefPrefix + "register", _register);
            EditorPrefs.SetBool(PrefPrefix + "showMarkers",
                _showMarkers);
            EditorPrefs.SetInt(PrefPrefix + "strengthIndex",
                _strengthIndex);
            EditorPrefs.SetInt(PrefPrefix + "placementModeIndex",
                _placementModeIndex);
            SceneView.duringSceneGui -= OnSceneGui;
        }

        void Diagnose()
        {
            _snap = HairClothingPenetrationCollector.Scan(
                _avatar, _includeInactive, Strength,
                PlacementMode);
            _selected.Clear();
            for (int i = 0;
                 i < _snap.Result.Countermeasures.Count; i++)
            {
                var c = _snap.Result.Countermeasures[i];
                if (c.HasPlacement && c.Priority == 1)
                    _selected.Add(i);
            }
            _status = _snap.Result.VerdictSummary;
            _manualSteps = "";
            SceneView.RepaintAll();
        }

        List<Countermeasure> SelectedPlacements()
        {
            var list = new List<Countermeasure>();
            if (_snap == null) return list;
            for (int i = 0;
                 i < _snap.Result.Countermeasures.Count; i++)
            {
                if (!_selected.Contains(i)) continue;
                var c = _snap.Result.Countermeasures[i];
                if (c.HasPlacement) list.Add(c);
            }
            return list;
        }

        void OnSceneGui(SceneView view)
        {
            if (!_showMarkers || _snap == null) return;
            foreach (var spot in _snap.Result.RiskSpots)
            {
                Handles.color = spot.Level == RiskLevel.High
                    ? new Color(0.85f, 0.25f, 0.2f, 0.35f)
                    : new Color(0.9f, 0.6f, 0.15f, 0.35f);
                Vector3 p = new Vector3((float)spot.Center.X,
                    (float)spot.Center.Y, (float)spot.Center.Z);
                Handles.DrawWireDisc(p, Vector3.up, 0.015f);
            }
            var cms = _snap.Result.Countermeasures;
            for (int i = 0; i < cms.Count; i++)
            {
                var cm = cms[i];
                if (!cm.HasPlacement) continue;
                bool selected = _selected.Contains(i);
                Vector3 p = new Vector3((float)cm.Center.X,
                    (float)cm.Center.Y, (float)cm.Center.Z);
                float radius = (float)cm.RadiusM;
                if (!selected)
                {
                    Handles.color =
                        new Color(0.18f, 0.65f, 0.35f, 0.18f);
                    Handles.DrawWireDisc(p, Vector3.up, radius);
                    continue;
                }
                Handles.color =
                    new Color(0.18f, 0.65f, 0.35f, 0.85f);
                Handles.DrawWireDisc(p, Vector3.up, radius);
                Handles.DrawWireDisc(p, Vector3.forward, radius);
                if (cm.Shape == ColliderShape.Capsule)
                {
                    float half = (float)cm.HeightM / 2f;
                    Handles.DrawWireDisc(p + Vector3.up * half,
                        Vector3.up, radius);
                    Handles.DrawWireDisc(p - Vector3.up * half,
                        Vector3.up, radius);
                }
                var labelStyle = new GUIStyle(EditorStyles.miniLabel);
                labelStyle.fontSize = 9;
                labelStyle.normal.textColor =
                    new Color(0.1f, 0.35f, 0.18f, 0.9f);
                Handles.Label(p + Vector3.up * (radius + 0.02f),
                    cm.RegionLabel, labelStyle);
            }
        }

        void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.LabelField(
                HairClothingPenetrationCore.ToolName + "（" +
                HairClothingPenetrationEdition.EditionName +
                " v" + HairClothingPenetrationEdition.Version +
                "）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "髪メッシュ／髪ボーンと服メッシュを名前・階層" +
                "から推定し、貫通リスク部位（左右・前後・部位・" +
                "食い込み量mm推定）とPhysBone現在値を表示して、" +
                "対策候補を優先順位付きで提示します。解析では" +
                "何も変更しません。コライダー生成はプレビュー" +
                "確認後の明示ボタン＋確認ダイアログ＋Undo対応" +
                "で、既存設定は変更せず追加のみです。",
                MessageType.Info);
            EditorGUILayout.HelpBox(
                HairClothingPenetrationReport.BoundaryNote,
                MessageType.None);

            _avatar = (GameObject)EditorGUILayout.ObjectField(
                "アバタールート", _avatar, typeof(GameObject),
                true);
            _includeInactive = EditorGUILayout.Toggle(
                "非表示オブジェクトも含める", _includeInactive);
            bool showMarkers = EditorGUILayout.Toggle(
                "Sceneに候補マーカーを表示する（既定OFF）",
                _showMarkers);
            if (showMarkers != _showMarkers)
            {
                _showMarkers = showMarkers;
                SceneView.RepaintAll();
            }

            _strengthIndex = EditorGUILayout.Popup(
                "強さプリセット", _strengthIndex,
                StrengthOptions);
            _placementModeIndex = EditorGUILayout.Popup(
                "コライダーの置き方", _placementModeIndex,
                PlacementModeOptions);
            EditorGUILayout.LabelField(
                "服側は服の表面に沿って髪を止め、体側は" +
                "すり抜けた髪の最後の壁になります。既定は" +
                "服側＋体側の併用＋強さ「強」で強く防ぎます。" +
                "髪が浮く・跳ねる場合は標準／弱や服側のみに" +
                "下げてください（診断し直すと候補が変わります）。",
                EditorStyles.wordWrappedLabel);

            EditorGUILayout.Space();
            GUI.enabled = _avatar != null;
            if (GUILayout.Button("診断する（変更なし）",
                    GUILayout.Height(32)))
                Diagnose();
            GUI.enabled = true;
            if (_status.Length > 0)
                EditorGUILayout.HelpBox(_status, MessageType.None);

            if (_snap != null)
            {
                var r = _snap.Result;
                EditorGUILayout.LabelField(
                    "髪メッシュ " + r.HairMeshCount +
                    " / 服メッシュ " + r.ClothMeshCount +
                    " / 分類不明 " + r.UnknownMeshCount +
                    " / 髪ボーン " + r.HairBoneCount +
                    "（末端 " + r.HairBoneTipCount + "）");
                EditorGUILayout.LabelField(
                    "PhysBone " + r.PhysBoneCount +
                    "（髪用と推定 " + r.HairPhysBoneCount +
                    "）/ 既存コライダー " +
                    r.ExistingColliderCount);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField("貫通リスク部位（推定）",
                    EditorStyles.boldLabel);
                if (r.RiskSpots.Count == 0)
                    EditorGUILayout.LabelField(
                        "（なし、または不明。読めない場合は" +
                        "誤警告しません）");
                foreach (var spot in r.RiskSpots)
                    EditorGUILayout.HelpBox(
                        HairClothingPenetrationCore
                            .SummarizeSpot(spot),
                        spot.Level == RiskLevel.High
                            ? MessageType.Warning
                            : MessageType.Info);

                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "PhysBone現在値（読めない項目は不明）",
                    EditorStyles.boldLabel);
                if (r.PhysBones.Count == 0)
                    EditorGUILayout.LabelField(
                        "（見つかりませんでした）");
                foreach (var pb in r.PhysBones)
                    EditorGUILayout.LabelField(
                        HairClothingPenetrationCore
                            .SummarizePhysBone(pb),
                        EditorStyles.wordWrappedLabel);

                foreach (var f in r.Findings)
                {
                    var type = f.Severity == 2
                        ? MessageType.Error
                        : f.Severity == 1 ? MessageType.Warning
                        : MessageType.Info;
                    EditorGUILayout.HelpBox(f.Title + "\n" +
                        f.Detail + "\n直し方: " + f.Fix, type);
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "対策候補（優先順位順）",
                    EditorStyles.boldLabel);
                for (int i = 0; i < r.Countermeasures.Count; i++)
                {
                    var c = r.Countermeasures[i];
                    EditorGUILayout.HelpBox(
                        HairClothingPenetrationCore
                            .SummarizeCountermeasure(c),
                        MessageType.None);
                    if (c.HasPlacement)
                    {
                        bool on = _selected.Contains(i);
                        bool next = EditorGUILayout.Toggle(
                            "生成対象に含める",
                            on);
                        if (next && !on) _selected.Add(i);
                        if (!next && on) _selected.Remove(i);
                    }
                }

                var selected = SelectedPlacements();
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "生成前プレビュー／対象一覧",
                    EditorStyles.boldLabel);
                if (selected.Count == 0)
                    EditorGUILayout.LabelField(
                        "生成対象が選択されていません。");
                foreach (var cm in selected)
                    EditorGUILayout.LabelField(
                        "- " + cm.PlacementSourceLabel + " / " +
                        cm.RegionLabel + " / " +
                        HairClothingPenetrationCore.ShapeLabel(
                            cm.Shape) + " / 半径約" +
                        HairClothingPenetrationCore.Fmt(
                            cm.RadiusM * 1000, "mm") +
                        " / マーカー表示をONにするとSceneで確認できます。",
                        EditorStyles.wordWrappedLabel);
                _register = EditorGUILayout.Toggle(
                    "髪PhysBoneへ追加登録も試みる", _register);
                EditorGUILayout.LabelField(
                    "既存設定は変更しません。追加は新規" +
                    "コライダー用オブジェクトと、登録一覧への" +
                    "追加のみです。PhysBoneが見つからない" +
                    "場合は生成のみ行い、手動登録手順を" +
                    "表示します。",
                    EditorStyles.wordWrappedLabel);

                GUI.enabled = selected.Count > 0;
                if (GUILayout.Button(
                        "プレビュー内容でコライダーを生成する" +
                        "（Undo可）", GUILayout.Height(32)))
                {
                    bool ok = EditorUtility.DisplayDialog(
                        "生成しますか？",
                        "生成対象 " + selected.Count + " 件\n" +
                        (_register
                            ? "髪PhysBoneへの追加登録も試みます。\n"
                            : "登録は行いません（生成のみ）。\n") +
                        "\n既存設定は変更せず、追加のみです。" +
                        "\n\n適用前にプロジェクト／シーンの" +
                        "バックアップを推奨します。" +
                        "Undo（Ctrl+Z）で戻せます。",
                        "生成する", "やめる");
                    if (ok)
                    {
                        // 生成直前に再スキャンして古い
                        // プレビューで生成しない
                        var fresh = HairClothingPenetrationCollector
                            .Scan(_avatar, _includeInactive,
                                Strength, PlacementMode);
                        var freshSelected = new List<Countermeasure>();
                        foreach (var cm in selected)
                            foreach (var fc in
                                fresh.Result.Countermeasures)
                                if (fc.Kind == cm.Kind &&
                                    fc.IsClothingSide ==
                                        cm.IsClothingSide &&
                                    fc.HasPlacement &&
                                    Vec3.Distance(fc.Center,
                                        cm.Center) < 0.01 &&
                                    !freshSelected.Contains(fc))
                                {
                                    freshSelected.Add(fc);
                                    break;
                                }
                        if (freshSelected.Count == 0)
                        {
                            EditorUtility.DisplayDialog(
                                "生成できません",
                                "再診断で候補が見つかりません" +
                                "でした。もう一度診断して" +
                                "ください。", "OK");
                            _snap = fresh;
                        }
                        else if (HairClothingPenetrationCollector
                            .ApplyColliders(fresh, freshSelected,
                                _register, out var outcome,
                                out string error))
                        {
                            _status = "コライダーを " +
                                outcome.CreatedNames.Count +
                                " 件生成しました。" +
                                outcome.VerificationSummary +
                                "。Sceneと実機で確認して" +
                                "ください（Undoで戻せます）。";
                            _manualSteps = outcome.ManualSteps;
                            _snap = fresh;
                            SceneView.RepaintAll();
                        }
                        else
                            EditorUtility.DisplayDialog(
                                "生成できません", error, "OK");
                    }
                }
                GUI.enabled = true;

                if (_manualSteps.Length > 0)
                {
                    EditorGUILayout.HelpBox(_manualSteps,
                        MessageType.Warning);
                    if (GUILayout.Button("手動登録手順をコピー"))
                        EditorGUIUtility.systemCopyBuffer =
                            _manualSteps;
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "髪PhysBoneの半径引き上げ",
                    EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    "半径が小さいとコライダーの隙間を" +
                    "すり抜けます。推奨値（強さ" +
                    HairClothingPenetrationCore.StrengthLabel(
                        Strength) + "で約" +
                    HairClothingPenetrationCore.Fmt(
                        HairClothingPenetrationCore.ParamsFor(
                            Strength).PhysBoneRadiusTargetM *
                            1000, "mm") +
                    "）まで、明示ボタンで引き上げのみ適用" +
                    "できます（下げることはしません、Undo可）。",
                    EditorStyles.wordWrappedLabel);
                if (GUILayout.Button(
                        "髪PhysBoneの半径を推奨値まで引き上げる" +
                        "（Undo可）", GUILayout.Height(32)))
                {
                    bool ok = EditorUtility.DisplayDialog(
                        "半径を引き上げますか？",
                        "髪用と推定したPhysBoneの半径を推奨値" +
                        "まで引き上げます。既に推奨以上のものは" +
                        "変更せず、値を下げることはしません。" +
                        "\n\n適用前にバックアップを推奨します。" +
                        "Undo（Ctrl+Z）で戻せます。",
                        "引き上げる", "やめる");
                    if (ok)
                    {
                        var fresh = HairClothingPenetrationCollector
                            .Scan(_avatar, _includeInactive,
                                Strength, PlacementMode);
                        if (HairClothingPenetrationCollector
                            .RaisePhysBoneRadius(fresh, Strength,
                                out var raiseOutcome,
                                out string raiseError))
                        {
                            _status = raiseOutcome.Summary +
                                "。実機で確認してください。";
                            Diagnose();
                            _status = raiseOutcome.Summary +
                                "。実機で確認してください。";
                        }
                        else
                            EditorUtility.DisplayDialog(
                                "引き上げできません",
                                raiseError, "OK");
                    }
                }


                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "髪PhysBoneのimmobile／maxAngle調整",
                    EditorStyles.boldLabel);
                EditorGUILayout.LabelField(
                    "immobileを推奨値まで引き上げて移動時の" +
                    "遅れを減らし、maxAngleに上限を付けて" +
                    "倒れ込みすぎを防ぎます（強さ" +
                    HairClothingPenetrationCore.StrengthLabel(
                        Strength) + "でimmobile約" +
                    HairClothingPenetrationCore.Fmt(
                        HairClothingPenetrationCore.ParamsFor(
                            Strength).ImmobileTarget) +
                    "／maxAngle上限約" +
                    HairClothingPenetrationCore.Fmt(
                        HairClothingPenetrationCore.ParamsFor(
                            Strength).MaxAngleTargetDeg, "度") +
                    "）。明示ボタン＋確認ダイアログ＋Undoで" +
                    "適用でき、immobileを下げることはしません。",
                    EditorStyles.wordWrappedLabel);
                if (GUILayout.Button(
                        "immobile引き上げ＋maxAngle上限を設定する" +
                        "（Undo可）", GUILayout.Height(32)))
                {
                    bool ok = EditorUtility.DisplayDialog(
                        "PhysBone調整を適用しますか？",
                        "髪用と推定したPhysBoneのimmobileを" +
                        "推奨値まで引き上げ、maxAngleに推奨" +
                        "上限を設定します。既に推奨以内の" +
                        "項目は変更しません。" +
                        "\n\n適用前にバックアップを推奨します。" +
                        "Undo（Ctrl+Z）で戻せます。",
                        "適用する", "やめる");
                    if (ok)
                    {
                        var fresh = HairClothingPenetrationCollector
                            .Scan(_avatar, _includeInactive,
                                Strength, PlacementMode);
                        if (HairClothingPenetrationCollector
                            .ApplyPhysBoneTuning(fresh, Strength,
                                out var tuningOutcome,
                                out string tuningError))
                        {
                            Diagnose();
                            _status = tuningOutcome.Summary +
                                "。実機で確認してください。";
                        }
                        else
                            EditorUtility.DisplayDialog(
                                "適用できません", tuningError, "OK");
                    }
                }

                EditorGUILayout.Space();
                EditorGUILayout.LabelField(
                    "髪ボーン初期角度を背中側へ逃がす",
                    EditorStyles.boldLabel);
                double angleDeg = HairClothingPenetrationCore
                    .ParamsFor(Strength).BoneAngleDeg;
                var angleTargets = HairClothingPenetrationCollector
                    .HairBoneAngleTargets(_snap);
                EditorGUILayout.LabelField(
                    "対象プレビュー: 髪ボーン根元 " +
                    angleTargets.Count + " 件を背中側へ約" +
                    HairClothingPenetrationCore.Fmt(
                        angleDeg, "度") +
                    "逃がします（既存角度からの相対変更、" +
                    "Undoで戻せます）。パーカーのフード等、" +
                    "背中の膨らみに髪が食い込む場合に有効です。",
                    EditorStyles.wordWrappedLabel);
                foreach (string target in angleTargets)
                    EditorGUILayout.LabelField("- " + target,
                        EditorStyles.wordWrappedLabel);
                GUI.enabled = angleTargets.Count > 0;
                if (GUILayout.Button(
                        "髪ボーン初期角度を背中側へ逃がす" +
                        "（Undo可）", GUILayout.Height(32)))
                {
                    bool ok = EditorUtility.DisplayDialog(
                        "髪ボーン角度を調整しますか？",
                        "対象プレビュー:\n" +
                        string.Join("\n", angleTargets) +
                        "\n\n上記の根元ボーンを背中側へ約" +
                        HairClothingPenetrationCore.Fmt(
                            angleDeg, "度") +
                        "逃がします（既存角度からの相対変更）。" +
                        "\n\n適用前にバックアップを推奨します。" +
                        "Undo（Ctrl+Z）で戻せます。",
                        "適用する", "やめる");
                    if (ok)
                    {
                        var fresh = HairClothingPenetrationCollector
                            .Scan(_avatar, _includeInactive,
                                Strength, PlacementMode);
                        if (HairClothingPenetrationCollector
                            .ApplyHairBoneAngle(fresh, angleDeg,
                                out var angleOutcome,
                                out string angleError))
                        {
                            Diagnose();
                            _status = angleOutcome.Summary +
                                "。Sceneと実機で確認してください。";
                        }
                        else
                            EditorUtility.DisplayDialog(
                                "適用できません", angleError, "OK");
                    }
                }
                GUI.enabled = true;

                EditorGUILayout.Space();
                EditorGUILayout.HelpBox(
                    "まだ貫通する場合の次の一手:\n" +
                    "1. 強さプリセットを「強」、置き方を" +
                    "「服側＋体側の併用」にして診断し直し、" +
                    "生成し直す（古い生成物は手動で消して" +
                    "から）\n" +
                    "2. 上のボタンで髪PhysBoneの半径を" +
                    "推奨値まで引き上げる\n" +
                    "3. 登録検証が「未登録」なら手動登録手順" +
                    "で登録する\n" +
                    "4. 上のボタンで髪ボーン初期角度を" +
                    "背中側へ逃がす（Undo可）\n" +
                    "5. 上のボタンでimmobile引き上げ＋" +
                    "maxAngle上限を設定する（Undo可）\n" +
                    "6. stiffnessが高い場合は少し下げる" +
                    "（手動、揺れと相談）",
                    MessageType.Info);

                EditorGUILayout.Space();
                if (GUILayout.Button("結果レポートをコピー"))
                    EditorGUIUtility.systemCopyBuffer =
                        HairClothingPenetrationReport
                            .BuildReport(r);
                GUI.enabled =
                    HairClothingPenetrationEdition.IsSupporter;
                if (GUILayout.Button(
                        "匿名化相談レポート生成（支援版）"))
                    EditorGUIUtility.systemCopyBuffer =
                        HairClothingPenetrationReport
                            .BuildConsultationReport(r);
                if (GUILayout.Button(
                        "対策チェックリスト生成（支援版）"))
                    EditorGUIUtility.systemCopyBuffer =
                        HairClothingPenetrationReport
                            .BuildChecklist(r);
                GUI.enabled = true;
                if (!HairClothingPenetrationEdition.IsSupporter)
                    EditorGUILayout.HelpBox(
                        HairClothingPenetrationEdition
                            .SupporterOnlyNote, MessageType.None);
            }
            EditorGUILayout.HelpBox(
                HairClothingPenetrationReport.LimitNote +
                HairClothingPenetrationReport.TrademarkNote,
                MessageType.None);
            EditorGUILayout.EndScrollView();
        }
    }
}

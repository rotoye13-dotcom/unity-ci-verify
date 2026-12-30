// 髪が服を貫通するのを防ぐ支援チェッカー - reports.
// 本ツールは公式・公認ツールではありません。
using System.Collections.Generic;
using System.Text;

namespace CloverTools.HairClothingPenetration
{
    public static class HairClothingPenetrationReport
    {
        static string Mark(int sev) =>
            sev == 2 ? "[エラー]" : sev == 1 ? "[警告]" : "[情報]";

        public const string BoundaryNote =
            "境界: PhysBoneコライダーの手動設定そのものや" +
            "髪フィット系ツールとは違い、本弾は貫通箇所の" +
            "推定→配置候補→コライダー生成と登録候補の提示" +
            "までを一続きで行います。第16弾はコライダー" +
            "全般、第32弾はPhysBone全般、第107弾は髪・" +
            "小物の位置合わせ（沈み/浮き）が本業で、本弾は" +
            "髪と服の貫通防止に絞ります。メッシュ形状変換・" +
            "ウェイト転送は対象外です。";

        public const string LimitNote =
            "判定は髪・服のBounds（箱）の重なりと髪ボーン" +
            "末端位置からの推定であり、実際のメッシュ表面" +
            "同士の貫通を直接測るものではありません。髪・服" +
            "の分類も名前・階層からの推定で、読めない項目は" +
            "不明と表示して誤警告しません。解析だけでは何も" +
            "変更せず、書き込みはプレビュー確認＋確認" +
            "ダイアログ＋Undo対応の明示ボタンだけです。" +
            "コライダーは服表面に沿う服側群と体側群を" +
            "面として配置し、生成後に登録を読み戻して" +
            "検証表示します（登録は追加登録のみ）。" +
            "髪PhysBoneの半径は明示" +
            "ボタンで引き上げのみ適用でき、下げることは" +
            "しません。適用前にバックアップを推奨します。";

        public const string TrademarkNote =
            "本ツールは公式・公認ツールではありません。製品名に" +
            "VRChatを冠していません。他社製品・ツールの名称は" +
            "対象を説明する目的でのみ使用しています。";

        public static string BuildReport(PenetrationResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine(HairClothingPenetrationCore.ToolName +
                " 結果レポート（" +
                HairClothingPenetrationEdition.EditionName +
                " v" + HairClothingPenetrationEdition.Version +
                "）");
            sb.AppendLine("アバター: " + r.AvatarName);
            sb.AppendLine(r.VerdictSummary);
            sb.AppendLine("強さプリセット: " +
                HairClothingPenetrationCore.StrengthLabel(
                    r.Strength) + " / コライダーの置き方: " +
                HairClothingPenetrationCore.PlacementModeLabel(
                    r.PlacementMode));
            sb.AppendLine("髪メッシュ " + r.HairMeshCount +
                " / 服メッシュ " + r.ClothMeshCount +
                " / 分類不明メッシュ " + r.UnknownMeshCount +
                " / 髪ボーン " + r.HairBoneCount + "（末端 " +
                r.HairBoneTipCount + "）");
            sb.AppendLine("PhysBone " + r.PhysBoneCount +
                "（髪用と推定 " + r.HairPhysBoneCount +
                "）/ 既存コライダー " + r.ExistingColliderCount);
            sb.AppendLine();
            sb.AppendLine("■ 貫通リスク部位（推定）");
            if (r.RiskSpots.Count == 0)
                sb.AppendLine("（なし、または不明）");
            foreach (var s in r.RiskSpots)
                sb.AppendLine("- " +
                    HairClothingPenetrationCore.SummarizeSpot(s));
            sb.AppendLine();
            sb.AppendLine("■ PhysBone現在値（読めない項目は不明）");
            if (r.PhysBones.Count == 0)
                sb.AppendLine("（見つかりませんでした）");
            foreach (var p in r.PhysBones)
                sb.AppendLine("- " + HairClothingPenetrationCore
                    .SummarizePhysBone(p));
            sb.AppendLine();
            sb.AppendLine("■ 対策候補（優先順位順）");
            if (r.Countermeasures.Count == 0)
                sb.AppendLine("（なし）");
            foreach (var c in r.Countermeasures)
                sb.AppendLine("- " + HairClothingPenetrationCore
                    .SummarizeCountermeasure(c));
            sb.AppendLine();
            foreach (var f in r.Findings)
            {
                sb.AppendLine(Mark(f.Severity) + " " + f.Title);
                sb.AppendLine(" " + f.Detail);
                sb.AppendLine(" 直し方: " + f.Fix);
            }
            sb.AppendLine();
            sb.AppendLine("※" + LimitNote + BoundaryNote +
                TrademarkNote);
            return sb.ToString();
        }

        // 手動登録手順（PhysBoneが見つからない／登録できない時）
        public static string BuildManualRegistrationSteps(
            PenetrationResult r, List<string> createdNames)
        {
            var sb = new StringBuilder();
            sb.AppendLine("コライダーの手動登録手順");
            sb.AppendLine("生成したオブジェクト: " +
                (createdNames != null && createdNames.Count > 0
                    ? string.Join(", ", createdNames)
                    : "（なし）"));
            sb.AppendLine("1. 髪のPhysBoneコンポーネントを選択します。");
            sb.AppendLine("2. InspectorのColliders（一覧）の" +
                "「＋」で要素を追加します。");
            sb.AppendLine("3. 生成したコライダー用オブジェクトの" +
                "PhysBone Colliderコンポーネントを割り当てます。" +
                "コンポーネントが付いていない場合は、" +
                "Add ComponentからPhysBone Colliderを追加し、" +
                "形状（球／カプセル）と半径を対策候補の値に" +
                "合わせてください。");
            sb.AppendLine("4. 登録後にもう一度診断し、" +
                "PhysBone現在値の登録コライダー件数が" +
                "増えているか確認します。");
            sb.AppendLine("5. Scene表示と実機で、髪が服に" +
                "触れたときに避けるか確認します。跳ねすぎる" +
                "場合は強さプリセットを下げてください。");
            sb.AppendLine("※既存のコライダー登録は消さず、" +
                "追加だけしてください。");
            if (r != null && r.Countermeasures.Count > 0)
            {
                sb.AppendLine("対策候補（参考）:");
                foreach (var c in r.Countermeasures)
                    if (c.HasPlacement)
                        sb.AppendLine("- " + c.Title + " / 半径約" +
                            HairClothingPenetrationCore.Fmt(
                                c.RadiusM * 1000, "mm"));
            }
            return sb.ToString();
        }

        // Supporter: anonymized JP+EN consultation report.
        public static string BuildConsultationReport(
            PenetrationResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine(HairClothingPenetrationCore.ToolName +
                " v" + HairClothingPenetrationEdition.Version +
                "（名前・パスは伏せています / anonymized）");
            sb.AppendLine("Unity: " + r.UnityVersion);
            sb.AppendLine("髪メッシュ / Hair meshes: " +
                r.HairMeshCount + " / 服メッシュ / Clothing " +
                "meshes: " + r.ClothMeshCount +
                " / 分類不明 / Unknown meshes: " +
                r.UnknownMeshCount);
            sb.AppendLine("髪ボーン / Hair bones: " +
                r.HairBoneCount + "（末端 / tips " +
                r.HairBoneTipCount + "）");
            sb.AppendLine("PhysBone: " + r.PhysBoneCount +
                "（髪用推定 / hair-related " +
                r.HairPhysBoneCount + "）/ 既存コライダー / " +
                "existing colliders: " + r.ExistingColliderCount);
            int unknownRadius = 0, unknownStiff = 0,
                unknownColliders = 0, noColliders = 0;
            foreach (var p in r.PhysBones)
            {
                if (!p.HasRadius) unknownRadius++;
                if (!p.HasStiffness) unknownStiff++;
                if (!p.ColliderCountKnown) unknownColliders++;
                else if (p.ColliderCount == 0) noColliders++;
            }
            sb.AppendLine("PhysBone不明項目 / Unknown values: " +
                "radius " + unknownRadius + ", stiffness " +
                unknownStiff + ", colliders " + unknownColliders +
                " / コライダー未登録 / no colliders: " +
                noColliders);
            sb.AppendLine("貫通リスク部位 / Risk spots: " +
                r.RiskSpots.Count);
            var byRegion = new Dictionary<string, int>();
            double maxDepth = 0;
            foreach (var s in r.RiskSpots)
            {
                int n; byRegion.TryGetValue(s.LocationLabel, out n);
                byRegion[s.LocationLabel] = n + 1;
                if (s.DepthMm > maxDepth) maxDepth = s.DepthMm;
            }
            var regions = new List<string>(byRegion.Keys);
            regions.Sort();
            foreach (string region in regions)
                sb.AppendLine("- " + region + " x" +
                    byRegion[region]);
            if (r.RiskSpots.Count > 0)
                sb.AppendLine("最大食い込み推定 / Max estimated " +
                    "depth: " + HairClothingPenetrationCore.Fmt(
                        maxDepth, "mm"));
            var byCode = new Dictionary<string, int>();
            foreach (var f in r.Findings)
            {
                int n; byCode.TryGetValue(f.Code, out n);
                byCode[f.Code] = n + 1;
            }
            var codes = new List<string>(byCode.Keys);
            codes.Sort();
            foreach (string code in codes)
                sb.AppendLine(code + " x" + byCode[code]);
            sb.AppendLine("対策候補 / Countermeasures: " +
                r.Countermeasures.Count);
            foreach (var c in r.Countermeasures)
                sb.AppendLine("- priority " + c.Priority + " " +
                    c.Kind + (c.HasPlacement
                        ? " " + HairClothingPenetrationCore
                            .ShapeLabel(c.Shape) + " r=" +
                            HairClothingPenetrationCore.Fmt(
                                c.RadiusM * 1000, "mm")
                        : ""));
            sb.AppendLine();
            sb.AppendLine("--- English summary ---");
            sb.AppendLine("Hair-vs-clothing penetration support: " +
                "estimates risk spots from hair/clothing Bounds " +
                "overlap and hair bone tips, reads PhysBone " +
                "values by type-name detection (unknown values " +
                "stay unknown), and proposes prioritized " +
                "countermeasures (collider placement, PhysBone " +
                "radius/stiffness, bone angle, clothing-side " +
                "collider). Applying only adds collider objects " +
                "and appends registrations, with preview, " +
                "confirmation and Undo. Estimates only; please " +
                "verify in the Scene view and in-game.");
            sb.AppendLine("※" + BoundaryNote + TrademarkNote);
            return sb.ToString();
        }

        // Supporter: countermeasure checklist.
        public static string BuildChecklist(PenetrationResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("対策チェックリスト: " +
                HairClothingPenetrationCore.ToolName);
            sb.AppendLine("- [ ] プロジェクト／シーンの" +
                "バックアップを取った");
            sb.AppendLine("- [ ] 診断結果（貫通リスク部位 " +
                r.RiskSpots.Count + " 件・推定）をScene表示で" +
                "確認した");
            foreach (var c in r.Countermeasures)
                sb.AppendLine("- [ ] " + c.Title);
            sb.AppendLine("- [ ] コライダー生成はプレビュー" +
                "確認後の明示ボタンで行った（Undo可）");
            sb.AppendLine("- [ ] 生成後の登録検証が" +
                "「未登録 0 件」だった（未登録なら手動登録）");
            sb.AppendLine("- [ ] 髪PhysBoneの半径が推奨値" +
                "以上か確認した（不足なら引き上げボタン）");
            sb.AppendLine("- [ ] 既存のコライダー登録を" +
                "変更・削除していない（追加のみ、半径は" +
                "引き上げのみ）");
            sb.AppendLine("- [ ] 静止時に髪が服から不自然に" +
                "浮いていないか確認した");
            sb.AppendLine("- [ ] 歩く・振り向く・しゃがむ等で" +
                "髪が服を貫通しないか実機で確認した");
            sb.AppendLine("- [ ] 跳ねすぎる場合は半径を少し" +
                "小さく／stiffnessを見直した");
            sb.AppendLine("※" + LimitNote);
            return sb.ToString();
        }
    }
}

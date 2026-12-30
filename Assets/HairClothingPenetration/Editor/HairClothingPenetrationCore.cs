// 髪が服を貫通するのを防ぐ支援チェッカー - core logic
// (pure, no UnityEngine; stub-testable).
//
// アバター内の髪メッシュ／髪ボーンと服メッシュを名前・
// 階層から推定し、髪のBounds・ボーン末端が服のBoundsに
// 食い込んでいる箇所を「貫通リスク部位」として推定して
// 一覧化する。PhysBone（型名検出）の現在値を読み取り、
// 対策候補を優先順位付きで提示する:
//   ①服表面（胸/肩/背中/脇/スカート）に沿う服側
//     コライダー群＋体側コライダー群の配置候補
//     （面として覆う。服側のみ／体側のみ／併用を選択可、
//     既定は併用で強く防ぐ）
//   ②髪PhysBoneの半径・stiffness・immobile・maxAngle
//     調整候補（半径／immobile引き上げとmaxAngle上限は
//     明示ボタンで適用可）
//   ③髪ボーン初期角度調整（背中側へ逃がす角度を
//     プレビュー→明示ボタン→Undoで適用可）
//   背中・フードまわりは、肩甲骨〜腰まで縦に連なる
//   コライダー列を髪の落下経路の外側へ重点配置する。
//
// 境界（草案・README・UIにも明記）:
// - PhysBoneコライダーの手動設定そのものや髪フィット系
//   ツールとは違い、本弾は貫通箇所の推定→配置候補→
//   コライダー生成と登録候補の提示までを一続きで行う。
// - 第16弾はコライダー全般、第32弾はPhysBone全般、
//   第107弾は髪・小物の位置合わせ（沈み/浮き）が本業で、
//   本弾は髪と服の貫通防止に絞る。
// - メッシュ形状変換・ウェイト転送・髪型そのものの
//   変更は対象外。既存設定は変更せず、書き込みは
//   コライダー用オブジェクトの追加と、明示した場合の
//   PhysBoneコライダー一覧への追加登録のみ。
//
// 精度の限界: 判定はBounds（箱）の重なりとボーン末端
// 位置からの推定であり、実際のメッシュ表面同士の
// 貫通を直接測るものではない。髪・服の分類も名前・
// 階層からの推定で、読めない項目は「不明」と表示して
// 誤警告しない。最終確認はScene表示と実機で行うこと。
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CloverTools.HairClothingPenetration
{
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vec3 Normalized
        {
            get
            {
                double l = Length;
                return l > 1e-9 ? new Vec3(X / l, Y / l, Z / l)
                                : new Vec3(0, 0, 0);
            }
        }
        public static Vec3 operator +(Vec3 a, Vec3 b) =>
            new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) =>
            new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double s) =>
            new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static double Dot(Vec3 a, Vec3 b) =>
            a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static double Distance(Vec3 a, Vec3 b) => (a - b).Length;
    }

    public enum MeshKind { Unknown, Hair, Clothing }
    public enum RiskLevel { Unknown, Low, Medium, High }
    public enum SideLabel { Center, Left, Right }
    public enum FrontBackLabel { Center, Front, Back }
    public enum ColliderShape { Sphere, Capsule }
    // 強さプリセット（既定は強寄り）
    public enum StrengthPreset { Weak, Standard, Strong }
    // コライダーをどこに置くか（既定は服側＋体側の併用）
    public enum ColliderPlacementMode
    { ClothingOnly, BodyOnly, ClothingAndBody }
    public enum CountermeasureKind
    {
        ColliderPlacement, PhysBoneAdjust, BoneAngle,
        ClothingCollider, ManualCheck
    }

    public sealed class MeshInfo
    {
        public string Name = "";
        public string Path = "";
        public MeshKind Kind = MeshKind.Unknown;
        public bool KindGuessed = true;
        public bool HasBounds;
        public Vec3 BoundsMin, BoundsMax;
        public bool IsSkinned;
        public Vec3 Center => (BoundsMin + BoundsMax) * 0.5;
    }

    public sealed class HairBoneInfo
    {
        public string Name = "";
        public string Path = "";
        public Vec3 Position;
        public bool IsTip;
    }

    public sealed class PhysBoneInfo
    {
        public string Name = "";
        public string Path = "";
        public string TypeName = "";
        public string RootPath = "";       // 空 = 不明
        public bool IsHairRelated;
        // 読めない項目は Has* = false（不明扱い・誤警告なし）
        public bool HasRadius; public double RadiusM;
        public bool HasStiffness; public double Stiffness;
        public bool HasPull; public double Pull;
        public bool HasSpring; public double Spring;
        public bool HasGravity; public double Gravity;
        public bool HasImmobile; public double Immobile;
        public bool HasMaxAngle; public double MaxAngle;
        public bool ColliderCountKnown;
        public int ColliderCount;
        public List<string> ColliderPaths = new List<string>();
    }

    public sealed class ExistingColliderInfo
    {
        public string Name = "";
        public string Path = "";
        public string TypeName = "";
        public bool HasRadius; public double RadiusM;
        public string ShapeLabel = "不明";
    }

    public sealed class PenetrationInput
    {
        public string AvatarName = "";
        public Vec3 AvatarRootPos;
        // アバター基準軸（ワールド）。Right方向がアバターの
        // 左側になる向きを想定する（Humanoid標準配置）。
        public Vec3 Right = new Vec3(1, 0, 0);
        public Vec3 Up = new Vec3(0, 1, 0);
        public Vec3 Forward = new Vec3(0, 0, 1);
        public bool HasChestBone; public Vec3 ChestPos;
        public bool HasHeadBone; public Vec3 HeadPos;
        public bool HasHipsBone; public Vec3 HipsPos;
        public List<MeshInfo> Meshes = new List<MeshInfo>();
        public List<HairBoneInfo> HairBones = new List<HairBoneInfo>();
        public List<PhysBoneInfo> PhysBones = new List<PhysBoneInfo>();
        public List<ExistingColliderInfo> ExistingColliders =
            new List<ExistingColliderInfo>();
        public StrengthPreset Strength = StrengthPreset.Strong;
        public ColliderPlacementMode PlacementMode =
            ColliderPlacementMode.ClothingAndBody;
        public string UnityVersion = "";
    }

    public sealed class RiskSpot
    {
        public string HairName = "", HairPath = "";
        public string ClothName = "", ClothPath = "";
        public string Basis = ""; // Bounds重なり / ボーン末端
        public Vec3 Center;
        public double DepthMm;    // 食い込み量の推定
        public RiskLevel Level = RiskLevel.Unknown;
        public SideLabel Side = SideLabel.Center;
        public FrontBackLabel FrontBack = FrontBackLabel.Center;
        public string RegionLabel = "不明";
        public string LocationLabel = "不明";
        // 服表面への配置に使う服Bounds（不明ならHas=false）
        public bool HasClothBounds;
        public Vec3 ClothBoundsMin, ClothBoundsMax;
    }

    public sealed class Countermeasure
    {
        public int Priority; // 1..4（小さいほど先に試す）
        public CountermeasureKind Kind;
        public string Title = "";
        public string Detail = "";
        public string Basis = "";
        // コライダー候補（①④）
        public bool HasPlacement;
        public ColliderShape Shape = ColliderShape.Sphere;
        public Vec3 Center;
        public double RadiusM;
        public double HeightM; // カプセルの目安（球は0）
        public string RegionLabel = "";
        // 服側（服表面に沿う）／体側（体の表面寄り）
        public bool IsClothingSide = true;
        public string PlacementSourceLabel = "服側";
        // 背中・フード重点被覆の縦列コライダーか
        public bool IsBackChain;
        // PhysBone調整候補（②）
        public string TargetPhysBonePath = "";
        public bool HasSuggestedRadius; public double SuggestedRadiusM;
        public bool HasSuggestedStiffness;
        public double SuggestedStiffness;
        public bool HasSuggestedImmobile;
        public double SuggestedImmobile;
        public bool HasSuggestedMaxAngle;
        public double SuggestedMaxAngle;
        // 髪ボーン初期角度候補（③）
        public double BoneAngleDegrees;
        public string BoneAngleDirectionLabel = "";
    }

    public sealed class Finding
    {
        public string Code = "";
        public int Severity; // 0 info, 1 warning, 2 error
        public string Title = "";
        public string Detail = "";
        public string Fix = "";
    }

    public sealed class PenetrationResult
    {
        public string AvatarName = "";
        public int HairMeshCount, ClothMeshCount, UnknownMeshCount;
        public int HairBoneCount, HairBoneTipCount;
        public int PhysBoneCount, HairPhysBoneCount;
        public int ExistingColliderCount;
        public int BackChainCount;
        public List<RiskSpot> RiskSpots = new List<RiskSpot>();
        public List<Countermeasure> Countermeasures =
            new List<Countermeasure>();
        public List<PhysBoneInfo> PhysBones = new List<PhysBoneInfo>();
        public List<ExistingColliderInfo> ExistingColliders =
            new List<ExistingColliderInfo>();
        public List<Finding> Findings = new List<Finding>();
        public List<string> UnknownReasons = new List<string>();
        public string VerdictSummary = "";
        public StrengthPreset Strength = StrengthPreset.Strong;
        public ColliderPlacementMode PlacementMode =
            ColliderPlacementMode.ClothingAndBody;
        public string UnityVersion = "";
        public int ErrorCount, WarningCount, InfoCount;
        public bool CanGenerateColliders =>
            Countermeasures.Exists(c => c.HasPlacement &&
                (c.Kind == CountermeasureKind.ColliderPlacement ||
                 c.Kind == CountermeasureKind.ClothingCollider));
    }

    // 生成後の登録読み戻し検証結果
    public sealed class RegistrationVerification
    {
        public int CreatedCount;
        public int RegisteredCount; // 1つ以上の髪PhysBoneに登録済み
        public List<string> UnregisteredNames =
            new List<string>();
        public bool AllRegistered =>
            CreatedCount > 0 && UnregisteredNames.Count == 0;
        public string Summary = "";
    }

    public static class HairClothingPenetrationCore
    {
        public const string ToolName =
            "髪が服を貫通するのを防ぐ支援チェッカー";
        public const string ShortName = "髪・服貫通防止支援チェッカー";

        static readonly string[] HairKeys =
        {
            "hair", "ponytail", "twintail", "twin_tail", "ahoge",
            "braid", "bang", "front_hair", "back_hair", "side_hair",
            "髪", "前髪", "後髪", "後ろ髪", "横髪", "ツインテール",
            "ポニーテール", "アホ毛", "三つ編み", "おさげ",
            "ロングヘア", "ショートヘア", "ヘア"
        };
        static readonly string[] ClothKeys =
        {
            "clothes", "clothing", "outfit", "dress", "shirt",
            "skirt", "jacket", "coat", "pants", "uniform", "tops",
            "bottoms", "sweater", "hoodie", "blouse", "swimsuit",
            "服", "衣装", "シャツ", "スカート", "ワンピース",
            "ジャケット", "コート", "パンツ", "ズボン", "制服",
            "トップス", "ボトムス", "セーター", "パーカー",
            "ブラウス", "水着", "ドレス", "下着"
        };

        static bool HasAny(string text, string[] keys)
        {
            foreach (string k in keys)
                if (text.Contains(k)) return true;
            return false;
        }

        // 名前（と階層）から髪／服を推定する。両方に当たる
        // 場合は誤判定を避けて不明にする。
        public static MeshKind GuessKind(string name, string path)
        {
            string n = (name ?? "").ToLowerInvariant();
            bool hairName = HasAny(n, HairKeys);
            bool clothName = HasAny(n, ClothKeys);
            if (hairName && !clothName) return MeshKind.Hair;
            if (clothName && !hairName) return MeshKind.Clothing;
            if (hairName && clothName) return MeshKind.Unknown;
            string p = (path ?? "").ToLowerInvariant();
            bool hairPath = HasAny(p, HairKeys);
            bool clothPath = HasAny(p, ClothKeys);
            if (hairPath && !clothPath) return MeshKind.Hair;
            if (clothPath && !hairPath) return MeshKind.Clothing;
            return MeshKind.Unknown;
        }

        public static bool IsHairName(string name, string path) =>
            GuessKind(name, path) == MeshKind.Hair;

        public static string KindLabel(MeshKind k)
        {
            switch (k)
            {
                case MeshKind.Hair: return "髪";
                case MeshKind.Clothing: return "服";
                default: return "不明";
            }
        }

        public static string LevelLabel(RiskLevel l)
        {
            switch (l)
            {
                case RiskLevel.High: return "高";
                case RiskLevel.Medium: return "中";
                case RiskLevel.Low: return "低";
                default: return "不明";
            }
        }

        public static string SideLabelText(SideLabel s)
        {
            switch (s)
            {
                case SideLabel.Left: return "左";
                case SideLabel.Right: return "右";
                default: return "中央";
            }
        }

        public static string FrontBackLabelText(FrontBackLabel f)
        {
            switch (f)
            {
                case FrontBackLabel.Front: return "前";
                case FrontBackLabel.Back: return "後ろ";
                default: return "中央";
            }
        }

        public static string ShapeLabel(ColliderShape s) =>
            s == ColliderShape.Capsule ? "カプセル" : "球";

        public static string StrengthLabel(StrengthPreset s)
        {
            switch (s)
            {
                case StrengthPreset.Weak: return "弱";
                case StrengthPreset.Standard: return "標準";
                default: return "強";
            }
        }

        public static string PlacementModeLabel(
            ColliderPlacementMode m)
        {
            switch (m)
            {
                case ColliderPlacementMode.ClothingOnly:
                    return "服側のみ";
                case ColliderPlacementMode.BodyOnly:
                    return "体側のみ";
                default: return "服側＋体側の併用";
            }
        }

        // 強さプリセットの係数。半径・被覆密度・
        // PhysBone半径推奨値をまとめて切り替える。
        public struct StrengthParams
        {
            public double RadiusBaseM, RadiusMaxM;
            public int Columns, Rows, TotalCap;
            public double PhysBoneRadiusTargetM;
            public int BackChainColumns, BackChainRows;
            public double ImmobileTarget, MaxAngleTargetDeg;
            public double BoneAngleDeg;
        }

        public static StrengthParams ParamsFor(StrengthPreset s)
        {
            switch (s)
            {
                case StrengthPreset.Weak:
                    return new StrengthParams
                    {
                        RadiusBaseM = 0.045, RadiusMaxM = 0.085,
                        Columns = 2, Rows = 1, TotalCap = 12,
                        PhysBoneRadiusTargetM = 0.020,
                        BackChainColumns = 3, BackChainRows = 4,
                        ImmobileTarget = 0.40,
                        MaxAngleTargetDeg = 45,
                        BoneAngleDeg = 6
                    };
                case StrengthPreset.Standard:
                    return new StrengthParams
                    {
                        RadiusBaseM = 0.060, RadiusMaxM = 0.115,
                        Columns = 3, Rows = 2, TotalCap = 24,
                        PhysBoneRadiusTargetM = 0.030,
                        BackChainColumns = 3, BackChainRows = 5,
                        ImmobileTarget = 0.55,
                        MaxAngleTargetDeg = 35,
                        BoneAngleDeg = 8
                    };
                default: // Strong（既定・強寄り）
                    return new StrengthParams
                    {
                        RadiusBaseM = 0.075, RadiusMaxM = 0.150,
                        Columns = 3, Rows = 2, TotalCap = 36,
                        PhysBoneRadiusTargetM = 0.040,
                        BackChainColumns = 3, BackChainRows = 6,
                        ImmobileTarget = 0.70,
                        MaxAngleTargetDeg = 25,
                        BoneAngleDeg = 10
                    };
            }
        }

        // 生成したコライダーが実際に登録されたか読み戻し
        // 結果から判定する（純粋関数・スタブ検証可能）。
        // registeredNames は登録済みと確認できた生成物名。
        public static RegistrationVerification
            VerifyRegistration(List<string> createdNames,
                List<string> registeredNames)
        {
            var v = new RegistrationVerification();
            var created = createdNames ?? new List<string>();
            var registered = new HashSet<string>(
                registeredNames ?? new List<string>());
            v.CreatedCount = created.Count;
            foreach (string name in created)
                if (registered.Contains(name))
                    v.RegisteredCount++;
                else v.UnregisteredNames.Add(name);
            if (v.CreatedCount == 0)
                v.Summary = "登録検証: 生成物がありません";
            else if (v.AllRegistered)
                v.Summary = "登録検証: 登録済み " +
                    v.RegisteredCount + " 件／未登録 0 件";
            else
                v.Summary = "登録検証: 登録済み " +
                    v.RegisteredCount + " 件／未登録 " +
                    v.UnregisteredNames.Count + " 件（" +
                    string.Join(", ", v.UnregisteredNames) + "）";
            return v;
        }

        public static string Fmt(double v, string unit = "")
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "不明";
            return v.ToString("0.0", CultureInfo.InvariantCulture) +
                unit;
        }

        static double Clamp(double v, double lo, double hi) =>
            v < lo ? lo : v > hi ? hi : v;

        static RiskLevel LevelFor(double depthMm)
        {
            if (depthMm >= 30) return RiskLevel.High;
            if (depthMm >= 12) return RiskLevel.Medium;
            return RiskLevel.Low;
        }

        static void Locate(PenetrationInput input, RiskSpot spot)
        {
            Vec3 rel = spot.Center - input.AvatarRootPos;
            double side = Vec3.Dot(rel, input.Right.Normalized);
            double front = Vec3.Dot(rel, input.Forward.Normalized);
            // Right方向（+X側）はHumanoid標準でアバターの左
            spot.Side = side > 0.03 ? SideLabel.Left
                : side < -0.03 ? SideLabel.Right : SideLabel.Center;
            spot.FrontBack = front > 0.03 ? FrontBackLabel.Front
                : front < -0.03 ? FrontBackLabel.Back
                : FrontBackLabel.Center;
            string fb = FrontBackLabelText(spot.FrontBack);
            if (input.HasChestBone)
            {
                double dy = spot.Center.Y - input.ChestPos.Y;
                if (dy > 0.12) spot.RegionLabel = "肩・首まわり";
                else if (dy > -0.08)
                    spot.RegionLabel =
                        spot.FrontBack == FrontBackLabel.Back
                            ? "背中" : "胸";
                else if (dy > -0.38) spot.RegionLabel = "腰まわり";
                else spot.RegionLabel = "脚・スカートまわり";
            }
            else if (input.HasHipsBone)
            {
                double dy = spot.Center.Y - input.HipsPos.Y;
                spot.RegionLabel = dy > 0.25 ? "胸・肩まわり"
                    : dy > -0.10 ? "腰まわり" : "脚・スカートまわり";
            }
            else spot.RegionLabel = "不明";
            spot.LocationLabel = spot.RegionLabel + "・" +
                SideLabelText(spot.Side) + "・" + fb;
        }

        public static PenetrationResult Analyze(PenetrationInput input)
        {
            var r = new PenetrationResult();
            if (input == null)
            {
                r.UnknownReasons.Add("入力がありません");
                r.VerdictSummary = "不明: 入力がありません";
                return r;
            }
            r.AvatarName = input.AvatarName;
            r.Strength = input.Strength;
            r.PlacementMode = input.PlacementMode;
            r.UnityVersion = input.UnityVersion;
            r.PhysBones = input.PhysBones;
            r.ExistingColliders = input.ExistingColliders;
            r.PhysBoneCount = input.PhysBones.Count;
            r.HairPhysBoneCount =
                input.PhysBones.FindAll(p => p.IsHairRelated).Count;
            r.ExistingColliderCount = input.ExistingColliders.Count;
            r.HairBoneCount = input.HairBones.Count;
            r.HairBoneTipCount =
                input.HairBones.FindAll(b => b.IsTip).Count;

            var hairMeshes = new List<MeshInfo>();
            var clothMeshes = new List<MeshInfo>();
            foreach (var m in input.Meshes)
            {
                if (m.Kind == MeshKind.Hair) hairMeshes.Add(m);
                else if (m.Kind == MeshKind.Clothing) clothMeshes.Add(m);
                else r.UnknownMeshCount++;
            }
            r.HairMeshCount = hairMeshes.Count;
            r.ClothMeshCount = clothMeshes.Count;

            void Add(string code, int sev, string title,
                string detail, string fix)
            {
                r.Findings.Add(new Finding
                {
                    Code = code, Severity = sev, Title = title,
                    Detail = detail, Fix = fix
                });
            }

            if (hairMeshes.Count == 0 && input.HairBones.Count == 0)
            {
                r.UnknownReasons.Add(
                    "髪メッシュ／髪ボーンが見つかりません" +
                    "（名前・階層からの推定）");
                Add("no-hair", 0, "髪が見つかりません（不明）",
                    "名前や階層に hair／髪／ponytail／twintail／" +
                    "ahoge 等を含むメッシュ・ボーンがありません" +
                    "でした。分類は推定のため、名前が特殊な髪は" +
                    "見落とすことがあります。",
                    "髪オブジェクトの名前を確認してください。" +
                    "誤警告を避けるため、見つからない場合は" +
                    "貫通判定をしません。");
            }
            if (clothMeshes.Count == 0)
            {
                r.UnknownReasons.Add(
                    "服メッシュが見つかりません" +
                    "（名前・階層からの推定）");
                Add("no-clothing", 0, "服が見つかりません（不明）",
                    "名前や階層に clothes／outfit／服／シャツ／" +
                    "スカート等を含むメッシュがありませんでした。",
                    "服オブジェクトの名前を確認してください。" +
                    "見つからない場合は貫通判定をしません。");
            }

            // ① 髪メッシュBounds × 服メッシュBounds の重なり
            foreach (var h in hairMeshes)
            {
                if (!h.HasBounds) continue;
                foreach (var c in clothMeshes)
                {
                    if (!c.HasBounds) continue;
                    double ox = Math.Min(h.BoundsMax.X, c.BoundsMax.X) -
                        Math.Max(h.BoundsMin.X, c.BoundsMin.X);
                    double oy = Math.Min(h.BoundsMax.Y, c.BoundsMax.Y) -
                        Math.Max(h.BoundsMin.Y, c.BoundsMin.Y);
                    double oz = Math.Min(h.BoundsMax.Z, c.BoundsMax.Z) -
                        Math.Max(h.BoundsMin.Z, c.BoundsMin.Z);
                    if (ox <= 0.002 || oy <= 0.002 || oz <= 0.002)
                        continue;
                    double depthMm = Math.Min(ox, Math.Min(oy, oz)) *
                        1000.0;
                    var center = new Vec3(
                        (Math.Max(h.BoundsMin.X, c.BoundsMin.X) +
                         Math.Min(h.BoundsMax.X, c.BoundsMax.X)) / 2,
                        (Math.Max(h.BoundsMin.Y, c.BoundsMin.Y) +
                         Math.Min(h.BoundsMax.Y, c.BoundsMax.Y)) / 2,
                        (Math.Max(h.BoundsMin.Z, c.BoundsMin.Z) +
                         Math.Min(h.BoundsMax.Z, c.BoundsMax.Z)) / 2);
                    var spot = new RiskSpot
                    {
                        HairName = h.Name, HairPath = h.Path,
                        ClothName = c.Name, ClothPath = c.Path,
                        Basis = "髪と服のBounds（箱）の重なり",
                        Center = center, DepthMm = depthMm,
                        Level = LevelFor(depthMm),
                        HasClothBounds = true,
                        ClothBoundsMin = c.BoundsMin,
                        ClothBoundsMax = c.BoundsMax
                    };
                    Locate(input, spot);
                    r.RiskSpots.Add(spot);
                }
            }

            // ② 髪ボーン末端が服Boundsの中にある箇所
            foreach (var b in input.HairBones)
            {
                if (!b.IsTip) continue;
                foreach (var c in clothMeshes)
                {
                    if (!c.HasBounds) continue;
                    Vec3 p = b.Position;
                    if (p.X < c.BoundsMin.X || p.X > c.BoundsMax.X ||
                        p.Y < c.BoundsMin.Y || p.Y > c.BoundsMax.Y ||
                        p.Z < c.BoundsMin.Z || p.Z > c.BoundsMax.Z)
                        continue;
                    double depth = Math.Min(
                        Math.Min(p.X - c.BoundsMin.X,
                                 c.BoundsMax.X - p.X),
                        Math.Min(
                            Math.Min(p.Y - c.BoundsMin.Y,
                                     c.BoundsMax.Y - p.Y),
                            Math.Min(p.Z - c.BoundsMin.Z,
                                     c.BoundsMax.Z - p.Z)));
                    var spot = new RiskSpot
                    {
                        HairName = b.Name, HairPath = b.Path,
                        ClothName = c.Name, ClothPath = c.Path,
                        Basis = "髪ボーン末端が服のBounds内",
                        Center = p, DepthMm = depth * 1000.0,
                        Level = LevelFor(depth * 1000.0),
                        HasClothBounds = true,
                        ClothBoundsMin = c.BoundsMin,
                        ClothBoundsMax = c.BoundsMax
                    };
                    Locate(input, spot);
                    r.RiskSpots.Add(spot);
                }
            }

            r.RiskSpots.Sort((a, b) =>
                b.DepthMm.CompareTo(a.DepthMm));
            if (r.RiskSpots.Count > 50)
                r.RiskSpots.RemoveRange(50, r.RiskSpots.Count - 50);

            int high = r.RiskSpots.FindAll(
                s => s.Level == RiskLevel.High).Count;
            int medium = r.RiskSpots.FindAll(
                s => s.Level == RiskLevel.Medium).Count;
            if (r.RiskSpots.Count > 0)
                Add("penetration-risk",
                    high > 0 ? 1 : 0,
                    "貫通リスク部位が " + r.RiskSpots.Count +
                        " 件（推定）",
                    "髪と服のBoundsの重なり／髪ボーン末端の" +
                    "位置から推定しています（高 " + high +
                    " 件・中 " + medium + " 件）。実際の表面" +
                    "同士の貫通を直接測ったものではないため、" +
                    "Scene表示でも確認してください。",
                    "下の対策候補を優先順位の順に試して" +
                    "ください。まずは①コライダー配置候補です。");
            else if (hairMeshes.Count > 0 && clothMeshes.Count > 0)
                Add("no-risk-found", 0,
                    "貫通リスク部位は見つかりませんでした（推定）",
                    "現在のポーズでは髪と服のBoundsが重なって" +
                    "いません。動いたとき・揺れたときの貫通は" +
                    "この判定では分かりません。",
                    "実機で動いて確認し、気になる箇所があれば" +
                    "コライダー追加を検討してください。");

            // PhysBone現在値の所見（読めない項目は不明）
            var hairPhys = input.PhysBones.FindAll(
                p => p.IsHairRelated);
            if (input.PhysBones.Count == 0)
                Add("no-physbone", 0,
                    "PhysBoneが見つかりません（不明）",
                    "型名にPhysBoneを含むコンポーネントが" +
                    "ありませんでした。SDK未導入・名前が特殊な" +
                    "場合は検出できません。",
                    "コライダー用オブジェクトの生成だけ行い、" +
                    "登録は手動手順で案内します。");
            else if (hairPhys.Count == 0)
                Add("no-hair-physbone", 0,
                    "髪用のPhysBoneが特定できません（不明）",
                    "PhysBoneは " + input.PhysBones.Count +
                    " 件ありますが、名前・ルートから髪用と" +
                    "特定できませんでした。",
                    "髪PhysBoneの名前・ルートを確認して" +
                    "ください。特定できないものは調整候補に" +
                    "出しません（誤警告防止）。");
            foreach (var p in hairPhys)
            {
                if (p.ColliderCountKnown && p.ColliderCount == 0)
                    Add("physbone-no-collider", 1,
                        "髪PhysBoneにコライダー未登録の疑い: " +
                            p.Name,
                        "コライダー一覧が空でした。服に当たる" +
                        "コライダーが無いと、髪が服を貫通し" +
                        "やすくなります。",
                        "①の配置候補でコライダーを生成し、" +
                        "このPhysBoneへ追加登録してください。");
                if (!p.ColliderCountKnown)
                    Add("physbone-collider-unknown", 0,
                        "コライダー登録状況は不明: " + p.Name,
                        "コライダー一覧の項目を読めませんでした" +
                        "（候補プロパティ名と一致しない可能性）。",
                        "InspectorでColliders欄を直接確認して" +
                        "ください。");
                double radiusTarget = ParamsFor(input.Strength)
                    .PhysBoneRadiusTargetM;
                if (p.HasRadius && p.RadiusM < radiusTarget)
                    Add("physbone-radius-small",
                        p.RadiusM < 0.010 ? 1 : 0,
                        "髪PhysBoneの半径が小さい: " + p.Name,
                        "現在の半径は約" +
                        Fmt(p.RadiusM * 1000, "mm") +
                        "です（推奨約" +
                        Fmt(radiusTarget * 1000, "mm") +
                        "）。細いとコライダーの隙間を" +
                        "すり抜けて服を貫通しやすくなります。",
                        "②の調整候補で、明示ボタンから半径を" +
                        "引き上げてください（下げることは" +
                        "しません）。");
                if (p.HasStiffness && p.Stiffness > 0.7)
                    Add("physbone-stiffness-high", 0,
                        "髪PhysBoneのstiffnessが高い: " + p.Name,
                        "現在のstiffnessは" + Fmt(p.Stiffness) +
                        "です。硬いとコライダーに当たっても" +
                        "避けにくい場合があります。",
                        "②の調整候補（少し下げる）を試して" +
                        "ください。見た目の揺れと相談です。");
            }
            if (input.ExistingColliders.Count > 0)
                Add("existing-colliders", 0,
                    "既存コライダーが " +
                        input.ExistingColliders.Count + " 件あります",
                    "追加生成する前に、既存コライダーの位置・" +
                    "半径で足りないか確認してください（二重に" +
                    "置くと髪が不自然に跳ねることがあります）。",
                    "既存設定は変更しません。追加は不足分だけ" +
                    "にしてください。");

            BuildCountermeasures(input, r, hairPhys, clothMeshes);

            foreach (var f in r.Findings)
            {
                if (f.Severity == 2) r.ErrorCount++;
                else if (f.Severity == 1) r.WarningCount++;
                else r.InfoCount++;
            }
            if (r.UnknownReasons.Count > 0 &&
                r.RiskSpots.Count == 0)
                r.VerdictSummary = "不明: " +
                    string.Join(" / ", r.UnknownReasons) +
                    "（誤警告を避けるため判定していません）";
            else if (r.RiskSpots.Count > 0)
                r.VerdictSummary = "貫通リスク部位 " +
                    r.RiskSpots.Count + " 件（推定・高 " + high +
                    " 件）。対策候補 " + r.Countermeasures.Count +
                    " 件を優先順位付きで提示しています。";
            else
                r.VerdictSummary =
                    "貫通リスク部位は見つかりませんでした" +
                    "（現在のポーズでの推定）。";
            return r;
        }


        // 背中・フードまわりの縦列コライダー（重点被覆）。
        // 服Bounds背面の外側に、肩甲骨〜腰まで列を連ねる。
        // 戻り値は追加件数。背面リスクが無く服Boundsも
        // 取れない場合は追加しない（誤配置防止）。
        static int AddBackChain(PenetrationInput input,
            PenetrationResult r, List<MeshInfo> clothMeshes,
            StrengthParams prm, bool useClothing, bool useBody)
        {
            bool hasBackRisk = r.RiskSpots.Exists(s =>
                s.FrontBack == FrontBackLabel.Back);
            MeshInfo cloth = null;
            double bestVolume = 0;
            foreach (var c in clothMeshes)
            {
                if (!c.HasBounds) continue;
                Vec3 size = c.BoundsMax - c.BoundsMin;
                double volume = Math.Abs(size.X * size.Y * size.Z);
                if (volume > bestVolume)
                { bestVolume = volume; cloth = c; }
            }
            if (cloth == null) return 0;
            if (!hasBackRisk && r.RiskSpots.Count == 0) return 0;
            Vec3 forward = input.Forward.Normalized;
            Vec3 right = input.Right.Normalized;
            Vec3 up = input.Up.Normalized;
            Vec3 outward = forward * -1; // 背面方向
            // 服Boundsの各軸投影範囲
            double minF = double.MaxValue, maxF = double.MinValue;
            double minR = double.MaxValue, maxR = double.MinValue;
            double minU = double.MaxValue, maxU = double.MinValue;
            foreach (double cx in new[]
                { cloth.BoundsMin.X, cloth.BoundsMax.X })
            foreach (double cy in new[]
                { cloth.BoundsMin.Y, cloth.BoundsMax.Y })
            foreach (double cz in new[]
                { cloth.BoundsMin.Z, cloth.BoundsMax.Z })
            {
                var corner = new Vec3(cx, cy, cz);
                minF = Math.Min(minF, Vec3.Dot(corner, forward));
                maxF = Math.Max(maxF, Vec3.Dot(corner, forward));
                minR = Math.Min(minR, Vec3.Dot(corner, right));
                maxR = Math.Max(maxR, Vec3.Dot(corner, right));
                minU = Math.Min(minU, Vec3.Dot(corner, up));
                maxU = Math.Max(maxU, Vec3.Dot(corner, up));
            }
            double clothWidth = Math.Max(0.05, maxR - minR);
            double centerR = (minR + maxR) / 2;
            // 肩甲骨（上端少し下）〜腰（下端少し上）
            double topU = maxU - Math.Min(0.06,
                (maxU - minU) * 0.15);
            double bottomU = minU + Math.Min(0.06,
                (maxU - minU) * 0.15);
            if (input.HasHipsBone)
                bottomU = Math.Max(bottomU,
                    Vec3.Dot(input.HipsPos, up) - 0.05);
            if (topU - bottomU < 0.10)
            { topU = maxU; bottomU = minU; }
            double radius = Clamp(prm.RadiusBaseM * 1.15,
                prm.RadiusBaseM, prm.RadiusMaxM);
            int added = 0;
            // 服側列（背面表面の外側）＋体側列（表面寄り）
            var layers = new List<Tuple<bool, double>>();
            if (useClothing) layers.Add(Tuple.Create(true, 1.0));
            if (useBody) layers.Add(Tuple.Create(false, 0.82));
            foreach (var layer in layers)
            {
                bool clothingSide = layer.Item1;
                double layerRadius = radius * layer.Item2;
                for (int col = 0; col < prm.BackChainColumns; col++)
                {
                    double frac = prm.BackChainColumns == 1 ? 0
                        : (double)col / (prm.BackChainColumns - 1)
                            - 0.5;
                    double rPos = centerR + frac * clothWidth * 0.62;
                    // 列ごとに縦カプセル1本（肩甲骨〜腰）
                    double midU = (topU + bottomU) / 2;
                    double hoodExtra = clothingSide ? 0.05 : 0.0;
                    double capsuleOut = clothingSide
                        ? layerRadius * 0.45 + hoodExtra * 0.5
                        : -layerRadius * 0.35;
                    Vec3 capsulePos = right * rPos + up * midU +
                        forward * (minF - capsuleOut);
                    if (AddBackChainOne(r, capsulePos, layerRadius,
                            ColliderShape.Capsule,
                            Math.Max(0.05, topU - bottomU),
                            clothingSide, "縦カプセル列" +
                            (col + 1) + "/" + prm.BackChainColumns))
                        added++;
                    for (int row = 0; row < prm.BackChainRows; row++)
                    {
                        double t = prm.BackChainRows == 1 ? 0
                            : (double)row / (prm.BackChainRows - 1);
                        double uPos = topU + (bottomU - topU) * t;
                        // 上背部（フード）はさらに外側へ
                        double hood = clothingSide
                            ? hoodExtra * (1.0 - t) : 0;
                        double outDist = clothingSide
                            ? layerRadius * 0.55 + hood
                            : -layerRadius * 0.45;
                        Vec3 pos = right * rPos + up * uPos +
                            forward * (minF - outDist);
                        string where = t < 0.25
                            ? "上背部・フードまわり"
                            : t < 0.65 ? "背中" : "腰まわり・背中";
                        if (AddBackChainOne(r, pos, layerRadius,
                                ColliderShape.Sphere, 0,
                                clothingSide, where + " " +
                                (row + 1) + "/" +
                                prm.BackChainRows + "段・" +
                                (col + 1) + "列"))
                            added++;
                    }
                }
            }
            return added;
        }

        static bool AddBackChainOne(PenetrationResult r, Vec3 pos,
            double radius, ColliderShape shape, double height,
            bool clothingSide, string where)
        {
            foreach (var existing in r.Countermeasures)
                if (existing.HasPlacement &&
                    existing.Shape == shape &&
                    Vec3.Distance(existing.Center, pos) < 0.02)
                    return false;
            string source = clothingSide ? "服側" : "体側";
            r.Countermeasures.Add(new Countermeasure
            {
                Priority = 1,
                Kind = clothingSide
                    ? CountermeasureKind.ClothingCollider
                    : CountermeasureKind.ColliderPlacement,
                HasPlacement = true,
                Shape = shape,
                Center = pos, RadiusM = radius, HeightM = height,
                RegionLabel = "背中・フードまわり",
                IsClothingSide = clothingSide,
                PlacementSourceLabel = "背中・フード（" + source + "）",
                IsBackChain = true,
                Title = "①背中・フード重点コライダー候補: " +
                    where + "に" + ShapeLabel(shape),
                Detail = "肩甲骨〜腰まで縦に連なる列を、髪の" +
                    "落下経路の外側（背面方向）へ配置します。" +
                    "上背部はフードの膨らみを想定してさらに" +
                    "外側です。半径約" + Fmt(radius * 1000, "mm") +
                    (shape == ColliderShape.Capsule
                        ? "、高さ約" + Fmt(height * 1000, "mm")
                        : "") +
                    "。生成＋髪PhysBoneへの追加登録候補を" +
                    "プレビューで確認してから適用できます。",
                Basis = "背中側の貫通リスク／服Bounds背面からの" +
                    "重点被覆（v1.0.4）"
            });
            return true;
        }

        static void BuildCountermeasures(PenetrationInput input,
            PenetrationResult r, List<PhysBoneInfo> hairPhys,
            List<MeshInfo> clothMeshes)
        {
            // ① コライダー配置候補: 服表面に沿う服側群＋
            // 体側群を面として覆う（部位・左右・前後で集約し、
            // 各集約を格子状に展開して隙間をなくす）
            var prm = ParamsFor(input.Strength);
            bool useClothing = input.PlacementMode !=
                ColliderPlacementMode.BodyOnly;
            bool useBody = input.PlacementMode !=
                ColliderPlacementMode.ClothingOnly;
            var groups = new Dictionary<string, List<RiskSpot>>();
            var order = new List<string>();
            foreach (var s in r.RiskSpots)
            {
                string key = s.RegionLabel + "|" + s.Side + "|" +
                    s.FrontBack;
                if (!groups.ContainsKey(key))
                {
                    groups[key] = new List<RiskSpot>();
                    order.Add(key);
                }
                groups[key].Add(s);
            }
            int placed = 0;
            foreach (string key in order)
            {
                if (placed >= prm.TotalCap) break;
                var spots = groups[key];
                Vec3 sum = new Vec3(0, 0, 0);
                double maxDepth = 0;
                bool hasCloth = false;
                Vec3 clothMin = new Vec3(0, 0, 0);
                Vec3 clothMax = new Vec3(0, 0, 0);
                foreach (var s in spots)
                {
                    sum += s.Center;
                    maxDepth = Math.Max(maxDepth, s.DepthMm);
                    if (!s.HasClothBounds) continue;
                    if (!hasCloth)
                    {
                        clothMin = s.ClothBoundsMin;
                        clothMax = s.ClothBoundsMax;
                        hasCloth = true;
                    }
                    else
                    {
                        clothMin = new Vec3(
                            Math.Min(clothMin.X, s.ClothBoundsMin.X),
                            Math.Min(clothMin.Y, s.ClothBoundsMin.Y),
                            Math.Min(clothMin.Z, s.ClothBoundsMin.Z));
                        clothMax = new Vec3(
                            Math.Max(clothMax.X, s.ClothBoundsMax.X),
                            Math.Max(clothMax.Y, s.ClothBoundsMax.Y),
                            Math.Max(clothMax.Z, s.ClothBoundsMax.Z));
                    }
                }
                Vec3 center = sum * (1.0 / spots.Count);
                double radius = Clamp(
                    prm.RadiusBaseM + maxDepth / 1000.0 * 0.6,
                    prm.RadiusBaseM, prm.RadiusMaxM);
                // 外向き（服の外側）と面内の接線方向
                Vec3 outward = spots[0].FrontBack ==
                        FrontBackLabel.Back
                    ? input.Forward.Normalized * -1
                    : spots[0].FrontBack == FrontBackLabel.Front
                        ? input.Forward.Normalized
                        : spots[0].Side == SideLabel.Right
                            ? input.Right.Normalized * -1
                            : input.Right.Normalized;
                Vec3 tangent = spots[0].FrontBack ==
                        FrontBackLabel.Center
                    ? input.Forward.Normalized
                    : input.Right.Normalized;
                Vec3 up = input.Up.Normalized;
                // 服Bounds表面までの距離（外向き方向）
                double toSurface = radius * 0.5;
                if (hasCloth)
                {
                    double maxDot = double.MinValue;
                    foreach (double cx in new[]
                        { clothMin.X, clothMax.X })
                    foreach (double cy in new[]
                        { clothMin.Y, clothMax.Y })
                    foreach (double cz in new[]
                        { clothMin.Z, clothMax.Z })
                        maxDot = Math.Max(maxDot, Vec3.Dot(
                            new Vec3(cx, cy, cz), outward));
                    toSurface = Math.Max(0,
                        maxDot - Vec3.Dot(center, outward));
                }
                string basis = "貫通リスク " + spots.Count +
                    " 件（最大食い込み推定 " +
                    Fmt(maxDepth, "mm") + "）の集約、強さ" +
                    StrengthLabel(input.Strength) + "・" +
                    PlacementModeLabel(input.PlacementMode);
                // 服側: 服表面＋余裕の位置に格子配置。
                // 体側: 表面より内側（体の表面寄り）に
                // 一回り小さい球を格子配置。併用時は両方置き、
                // 位置が重なる候補は後段で除去する。
                var layers = new List<Tuple<bool, double, double>>();
                if (useClothing)
                    layers.Add(Tuple.Create(true, radius,
                        toSurface + radius * 0.55));
                if (useBody)
                    layers.Add(Tuple.Create(false, radius * 0.85,
                        Math.Max(0, toSurface - radius * 0.45)));
                foreach (var layer in layers)
                {
                    bool clothingSide = layer.Item1;
                    double layerRadius = layer.Item2;
                    Vec3 layerCenter =
                        center + outward * layer.Item3;
                    for (int row = 0; row < prm.Rows; row++)
                    for (int col = 0; col < prm.Columns; col++)
                    {
                        if (placed >= prm.TotalCap) break;
                        double tx = (col - (prm.Columns - 1) / 2.0) *
                            layerRadius * 1.15;
                        double ty = (row - (prm.Rows - 1) / 2.0) *
                            layerRadius * 1.10;
                        Vec3 pos = layerCenter + tangent * tx +
                            up * ty;
                        // 近すぎる重複候補は置かない
                        // （二重登録・過密防止）
                        bool dup = false;
                        foreach (var existing in r.Countermeasures)
                            if (existing.HasPlacement &&
                                Vec3.Distance(existing.Center, pos) <
                                    0.02)
                            { dup = true; break; }
                        if (dup) continue;
                        string source = clothingSide
                            ? "服側" : "体側";
                        r.Countermeasures.Add(new Countermeasure
                        {
                            Priority = 1,
                            Kind = clothingSide
                                ? CountermeasureKind.ClothingCollider
                                : CountermeasureKind
                                    .ColliderPlacement,
                            HasPlacement = true,
                            Shape = ColliderShape.Sphere,
                            Center = pos, RadiusM = layerRadius,
                            HeightM = 0,
                            RegionLabel = spots[0].LocationLabel,
                            IsClothingSide = clothingSide,
                            PlacementSourceLabel = source,
                            Title = "①" + source +
                                "コライダー候補: " +
                                spots[0].LocationLabel + "に球" +
                                (prm.Columns * prm.Rows > 1
                                    ? "（面被覆 " + (col + 1) +
                                      "/" + prm.Columns + "列・" +
                                      (row + 1) + "/" + prm.Rows +
                                      "段）" : ""),
                            Detail = source + "の位置（ワールド" +
                                "推定）x=" + Fmt(pos.X) + " y=" +
                                Fmt(pos.Y) + " z=" + Fmt(pos.Z) +
                                "、半径約" +
                                Fmt(layerRadius * 1000, "mm") +
                                "。" + (clothingSide
                                    ? "服の表面に沿って置き、髪が" +
                                      "服に触れる前に止めます。"
                                    : "体の表面寄りに置き、服側を" +
                                      "すり抜けた髪の最後の壁に" +
                                      "なります。") +
                                "生成＋髪PhysBoneへの追加登録" +
                                "候補をプレビューで確認して" +
                                "から適用できます。",
                            Basis = basis
                        });
                        placed++;
                    }
                }
            }
            // 背中・フード重点被覆: 背面リスクがある場合（または
            // 服Boundsが取れる場合）は、肩甲骨〜腰まで縦に連なる
            // コライダー列を髪の落下経路の外側（背面方向）へ置く。
            // 上背部はフードの膨らみを想定してさらに外側へ。
            r.BackChainCount = AddBackChain(input, r, clothMeshes,
                prm, useClothing, useBody);
            placed += r.BackChainCount;
            if (placed > 0)
                r.Countermeasures.Add(new Countermeasure
                {
                    Priority = 4,
                    Kind = CountermeasureKind.ManualCheck,
                    Title = "④併用の注意（服側＋体側）",
                    Detail = "服側コライダーは服の表面で髪を" +
                        "止め、体側コライダーはすり抜けた髪の" +
                        "最後の壁になります。併用で強く防げ" +
                        "ますが、半径が大きいと髪が不自然に" +
                        "浮く・跳ねる場合があります。その場合は" +
                        "強さプリセットを標準／弱に下げるか、" +
                        "服側のみに切り替えてください。同じ" +
                        "コライダーの二重登録は生成時に" +
                        "自動で避けます。",
                    Basis = "配置方式: " +
                        PlacementModeLabel(input.PlacementMode)
                });


            // ② PhysBone調整候補
            foreach (var p in hairPhys)
            {
                var cm = new Countermeasure
                {
                    Priority = 2,
                    Kind = CountermeasureKind.PhysBoneAdjust,
                    TargetPhysBonePath = p.Path,
                    Title = "②髪PhysBone調整候補: " + p.Name,
                    Basis = "現在値の読み取り（読めない項目は不明）"
                };
                var parts = new List<string>();
                if (p.HasRadius)
                {
                    double target = ParamsFor(input.Strength)
                        .PhysBoneRadiusTargetM;
                    // 引き上げのみ（既存値を下げない）
                    double suggested = Math.Max(p.RadiusM, target);
                    cm.HasSuggestedRadius = suggested > p.RadiusM;
                    cm.SuggestedRadiusM = suggested;
                    parts.Add("半径 現在約" +
                        Fmt(p.RadiusM * 1000, "mm") +
                        (cm.HasSuggestedRadius
                            ? " → 推奨約" +
                              Fmt(suggested * 1000, "mm") +
                              "（明示ボタンで引き上げ適用可）"
                            : "（推奨以上です）"));
                }
                else parts.Add("半径は不明（Inspectorで確認）");
                if (p.HasStiffness)
                {
                    double suggested = p.Stiffness > 0.5
                        ? Clamp(p.Stiffness - 0.15, 0.1, 1.0)
                        : p.Stiffness;
                    cm.HasSuggestedStiffness = true;
                    cm.SuggestedStiffness = suggested;
                    parts.Add("stiffness 現在" + Fmt(p.Stiffness) +
                        " → 候補" + Fmt(suggested));
                }
                else parts.Add("stiffnessは不明（Inspectorで確認）");
                var prm2 = ParamsFor(input.Strength);
                if (p.HasImmobile)
                {
                    double suggested = Math.Max(p.Immobile,
                        prm2.ImmobileTarget);
                    cm.HasSuggestedImmobile =
                        suggested > p.Immobile;
                    cm.SuggestedImmobile = suggested;
                    parts.Add("immobile 現在" + Fmt(p.Immobile) +
                        (cm.HasSuggestedImmobile
                            ? " → 推奨" + Fmt(suggested) +
                              "（移動時の遅れを減らし、服へ" +
                              "なびきにくくします）"
                            : "（推奨以上です）"));
                }
                else parts.Add("immobileは不明（Inspectorで確認）");
                if (p.HasMaxAngle)
                {
                    bool unlimited = p.MaxAngle <= 0;
                    double suggested = unlimited ||
                        p.MaxAngle > prm2.MaxAngleTargetDeg
                        ? prm2.MaxAngleTargetDeg : p.MaxAngle;
                    cm.HasSuggestedMaxAngle =
                        unlimited || suggested < p.MaxAngle;
                    cm.SuggestedMaxAngle = suggested;
                    parts.Add("maxAngle 現在" +
                        (unlimited ? "無制限（0）"
                            : Fmt(p.MaxAngle, "度")) +
                        (cm.HasSuggestedMaxAngle
                            ? " → 推奨上限" +
                              Fmt(suggested, "度") +
                              "（倒れ込みすぎを防ぎます）"
                            : "（推奨以内です）"));
                }
                else parts.Add("maxAngleは不明（Inspectorで確認）");
                if (p.ColliderCountKnown)
                    parts.Add("登録コライダー " + p.ColliderCount +
                        " 件");
                else parts.Add("登録コライダー数は不明");
                cm.Detail = string.Join("、", parts) +
                    "。半径・immobileの引き上げとmaxAngleの" +
                    "上限設定は明示ボタン＋確認ダイアログ＋" +
                    "Undoで適用できます（半径・immobileは" +
                    "下げることはしません）。stiffnessは" +
                    "Inspectorで手動調整してください" +
                    "（揺れの見た目と相談）。";
                r.Countermeasures.Add(cm);
            }
            if (hairPhys.Count == 0 && r.RiskSpots.Count > 0)
                r.Countermeasures.Add(new Countermeasure
                {
                    Priority = 2,
                    Kind = CountermeasureKind.ManualCheck,
                    Title = "②髪PhysBoneの確認（手動）",
                    Detail = "髪用のPhysBoneを特定できません" +
                        "でした。髪にPhysBoneが付いているか、" +
                        "コライダー一覧（Colliders）に服側の" +
                        "コライダーが登録されているかを" +
                        "Inspectorで確認してください。",
                    Basis = "PhysBone検出結果"
                });

            // ③ 髪ボーン初期角度調整
            var angleRegions = new HashSet<string>();
            foreach (var s in r.RiskSpots)
            {
                if (s.Level == RiskLevel.Low) continue;
                if (!angleRegions.Add(s.LocationLabel)) continue;
                double deg = s.Level == RiskLevel.High ? 10 : 6;
                string dir = s.FrontBack == FrontBackLabel.Front
                    ? "前方向へ少し開く"
                    : s.FrontBack == FrontBackLabel.Back
                        ? "後ろ方向へ少し開く"
                        : s.Side == SideLabel.Left
                            ? "左方向へ少し開く"
                            : s.Side == SideLabel.Right
                                ? "右方向へ少し開く"
                                : "外側へ少し開く";
                r.Countermeasures.Add(new Countermeasure
                {
                    Priority = 3,
                    Kind = CountermeasureKind.BoneAngle,
                    RegionLabel = s.LocationLabel,
                    BoneAngleDegrees = deg,
                    BoneAngleDirectionLabel = dir,
                    Title = "③髪ボーン初期角度調整: " +
                        s.LocationLabel,
                    Detail = "該当する髪ボーンの初期角度を" + dir +
                        "よう約" + Fmt(deg, "度") +
                        "調整すると、静止時から服に触れにくく" +
                        "なります。ウィンドウの「髪ボーン初期" +
                        "角度を背中側へ逃がす」ボタンで、対象" +
                        "ボーン一覧のプレビュー→確認→Undo可能に" +
                        "適用できます（既存角度からの相対変更で、" +
                        "Undoで戻せます）。PhysBoneの静止姿勢が" +
                        "変わるため、揺れ方も確認してください。",
                    Basis = "貫通リスク（" +
                        LevelLabel(s.Level) + "・食い込み推定 " +
                        Fmt(s.DepthMm, "mm") + "）"
                });
                if (angleRegions.Count >= 4) break;
            }

            r.Countermeasures.Sort((a, b) =>
                a.Priority != b.Priority
                    ? a.Priority.CompareTo(b.Priority)
                    : string.Compare(a.Title, b.Title,
                        StringComparison.Ordinal));
        }

        public static string SummarizeSpot(RiskSpot s) =>
            s.LocationLabel + " / リスク" + LevelLabel(s.Level) +
            " / 食い込み推定 " + Fmt(s.DepthMm, "mm") + " / " +
            s.HairName + " → " + s.ClothName + "（" + s.Basis + "）";

        public static string SummarizePhysBone(PhysBoneInfo p)
        {
            string radius = p.HasRadius
                ? "半径約" + Fmt(p.RadiusM * 1000, "mm") : "半径不明";
            string stiff = p.HasStiffness
                ? "stiffness " + Fmt(p.Stiffness)
                : "stiffness不明";
            string immobile = p.HasImmobile
                ? "immobile " + Fmt(p.Immobile) : "immobile不明";
            string maxAngle = p.HasMaxAngle
                ? "maxAngle " + (p.MaxAngle <= 0 ? "無制限（0）"
                    : Fmt(p.MaxAngle, "度"))
                : "maxAngle不明";
            string colliders = p.ColliderCountKnown
                ? "登録コライダー " + p.ColliderCount + " 件"
                : "登録コライダー数不明";
            string root = p.RootPath.Length > 0
                ? "ルート " + p.RootPath : "ルート不明";
            return p.Name + "（" + p.TypeName + "）: " + radius +
                "、" + stiff + "、" + immobile + "、" + maxAngle +
                "、" + colliders + "、" + root +
                (p.IsHairRelated ? "、髪用と推定" : "");
        }

        public static string SummarizeCountermeasure(
            Countermeasure c) =>
            c.Title + " — " + c.Detail + "（根拠: " + c.Basis + "）";
    }
}

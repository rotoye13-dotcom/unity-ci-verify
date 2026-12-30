// 髪が服を貫通するのを防ぐ支援チェッカー - edition switch.
// 無料版（¥0）: 貫通リスク推定・PhysBone現在値表示・
//   対策候補（優先順位付き）・コライダー生成と登録候補の
//   プレビュー／明示適用（Undo対応）は全部入り。
// 支援版（¥500）: 無料版と同一 + 匿名化相談レポート
//   （日英）と対策チェックリスト生成の2点のみ追加。
//   支援版ZIPでは先頭に
//   #define HAIR_CLOTHING_PENETRATION_SUPPORTER が入ります。
// 本ツールは公式・公認ツールではありません。製品名に
// VRChatを冠していません。他社製品・ツールの名称は、
// 対象を説明する目的でのみ使用する場合があります。
namespace CloverTools.HairClothingPenetration
{
    public static class HairClothingPenetrationEdition
    {
#if HAIR_CLOTHING_PENETRATION_SUPPORTER
        public const bool IsSupporter = true;
        public const string EditionName = "支援版";
#else
        public const bool IsSupporter = false;
        public const string EditionName = "無料版";
#endif
        public const string Version = "1.0.4";
        public const string SupporterOnlyNote =
            "この機能は支援版（¥500）の小さな追加機能です。\n" +
            "貫通リスク推定・対策候補・コライダー生成と" +
            "登録候補の適用は無料版で全部使えます。" +
            "支援版では、匿名化相談レポート（日本語＋" +
            "英語）と対策チェックリストの生成が追加" +
            "されます。応援の気持ちで選んでいただけたら" +
            "嬉しいです。";
    }
}

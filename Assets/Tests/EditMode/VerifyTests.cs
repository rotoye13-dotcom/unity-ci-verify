using NUnit.Framework;
using UnityEngine;

public class VerifyTests
{
    [Test]
    public void HairPenetrationAndParipiVerify()
    {
        var r = VerifyRunner.RunAll();
        Debug.Log("[VerifyTests] hairScanOk=" + r.hairScanOk
            + " applyOk=" + r.applyOk
            + " created=" + r.createdColliderCount
            + " registered=" + r.registeredCount
            + " paripiStage=" + r.paripiStageFound);
        Assert.IsTrue(r.hairScanOk, "第115弾スキャン失敗");
        Assert.Greater(r.placementCandidateCount, 0,
            "コライダー配置候補が0件");
        Assert.IsTrue(r.applyOk, "生成・登録失敗: " + r.applyError);
        Assert.Greater(r.createdColliderCount, 0,
            "コライダーが生成されていない");
        // パリピ砲はbatchmodeダイアログ抑止の可能性があるため
        // ここでは失敗にせず、result.jsonで確認する。
    }
}

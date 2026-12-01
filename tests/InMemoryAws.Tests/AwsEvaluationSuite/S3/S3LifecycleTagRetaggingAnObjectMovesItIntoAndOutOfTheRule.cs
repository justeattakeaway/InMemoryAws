// Translated from behavioral/s3/check_s3_lifecycle_tag_retagging_an_object_moves_it_into_and_out_of_the_rule.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-retagging-an-object-moves-it-into-and-out-of-the-rule</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagRetaggingAnObjectMovesItIntoAndOutOfTheRule
{
    /// <summary>
    /// The tag rule follows an object's current tags: tagging after upload stamps it, and untagging
    /// removes the stamp, while a control object tagged at upload stays stamped.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-retagging-an-object-moves-it-into-and-out-of-the-rule")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        await PutRules(s3, bucket, Expiring("expire-tagged", TagFilter(ShouldDelete()), 1));
        await AwaitRules(s3, bucket, ["expire-tagged"], "the tag rule is readable");
        await PutObject(s3, bucket, "control", "shouldDelete=true");
        await PutObject(s3, bucket, "moved");
        await AwaitRuleId(s3, bucket, "control", "expire-tagged");

        var before = await Expiration(s3, bucket, "moved");
        Ensure(before is null, $"the untagged upload must carry no expiration yet; got {Py.Repr(before)}");

        await s3.PutObjectTaggingAsync(new PutObjectTaggingRequest { BucketName = bucket, Key = "moved", Tagging = new Tagging { TagSet = [ShouldDelete()] } });
        var gained = await AwaitRuleId(s3, bucket, "moved", "expire-tagged");
        Ensure(RuleOf(gained) == "expire-tagged", $"unexpected header {Py.Repr(gained)}");

        await s3.DeleteObjectTaggingAsync(new DeleteObjectTaggingRequest { BucketName = bucket, Key = "moved" });
        var lost = await Poll(() => Expiration(s3, bucket, "moved"), h => h is null, "the untagged object loses its expiration");
        Ensure(lost is null, $"after DeleteObjectTagging the object must carry no expiration; got {Py.Repr(lost)}");
        var still = await Expiration(s3, bucket, "control");
        Ensure(
            still is not null && RuleOf(still) == "expire-tagged",
            $"the control object's stamp must be unaffected by retagging another object; got {Py.Repr(still)}");
    }
}

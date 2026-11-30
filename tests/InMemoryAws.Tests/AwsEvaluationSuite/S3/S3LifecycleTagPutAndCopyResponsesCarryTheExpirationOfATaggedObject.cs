// Translated from behavioral/s3/check_s3_lifecycle_tag_put_and_copy_responses_carry_the_expiration_of_a_tagged_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-put-and-copy-responses-carry-the-expiration-of-a-tagged-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagPutAndCopyResponsesCarryTheExpirationOfATaggedObject
{
    /// <summary>
    /// PutObject and CopyObject of a tagged object answer with the tag rule's x-amz-expiration. An
    /// untagged PutObject answers with none; a default copy keeps the source tags.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-put-and-copy-responses-carry-the-expiration-of-a-tagged-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        await PutRules(s3, bucket, Expiring("expire-tagged", TagFilter(ShouldDelete()), 1));
        await AwaitRules(s3, bucket, ["expire-tagged"], "the tag rule is readable");
        await PutObject(s3, bucket, "barrier", "shouldDelete=true");
        await AwaitRuleId(s3, bucket, "barrier", "expire-tagged");

        var (_, putHeaders) = await S3Fidelity.WithHeaders(s3, () => PutObject(s3, bucket, "tagged", "shouldDelete=true"));
        var putTagged = putHeaders.GetValueOrDefault("x-amz-expiration");
        Ensure(
            putTagged is not null && RuleOf(putTagged) == "expire-tagged",
            $"PutObject of a tagged object must answer with the rule's expiration; got {Py.Repr(putTagged)}");
        var (_, plainHeaders) = await S3Fidelity.WithHeaders(s3, () => PutObject(s3, bucket, "plain"));
        var putPlain = plainHeaders.GetValueOrDefault("x-amz-expiration");
        Ensure(putPlain is null, $"PutObject of an untagged object must carry no expiration; got {Py.Repr(putPlain)}");

        var (_, copyHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "tagged",
            DestinationBucket = bucket,
            DestinationKey = "copy",
        }));
        var copied = copyHeaders.GetValueOrDefault("x-amz-expiration");
        var copyTags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = "copy" })).Tagging.Select(S3Fidelity.Boto).ToList();
        Ensure(
            Py.Equal(copyTags, new List<Dictionary<string, object?>> { S3Fidelity.Boto(ShouldDelete()) }),
            $"a default copy must carry the source tags; it carries {Py.Repr(copyTags)}");
        Ensure(
            copied is not null && RuleOf(copied) == "expire-tagged",
            $"CopyObject of a tagged source must answer with the rule's expiration; got {Py.Repr(copied)}");
        Ensure(
            putTagged.Split(", rule-id=")[1] == copied.Split(", rule-id=")[1],
            $"the put and copy stamps must name the same rule: {Py.Repr(putTagged)} vs {Py.Repr(copied)}");
    }
}

// Translated from behavioral/s3/check_s3_lifecycle_tag_empty_tag_value_round_trips_and_matches_only_an_empty_object_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-empty-tag-value-round-trips-and-matches-only-an-empty-object-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagEmptyTagValueRoundTripsAndMatchesOnlyAnEmptyObjectTag
{
    /// <summary>
    /// A tag filter whose Value is "" is stored as "", and it stamps an object tagged <c>k=</c> but not
    /// <c>k=v</c>: an empty string is a legal tag value, not a dropped field or a wildcard on the key.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-empty-tag-value-round-trips-and-matches-only-an-empty-object-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        var rule = Expiring("empty-value", TagFilter(S3Fidelity.LifecycleTag("k", "")), 1);
        await PutRules(s3, bucket, rule);
        var stored = await AwaitRules(s3, bucket, ["empty-value"], "the empty-value rule is readable");
        Ensure(Py.Equal(stored, Want(rule)), $"Value '' must be stored as '', not dropped; read {Py.Repr(stored)}");

        await PutObject(s3, bucket, "empty", "k=");
        await PutObject(s3, bucket, "valued", "k=v");
        var tags = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = "empty" })).Tagging.Select(S3Fidelity.Boto).ToList();
        Ensure(Py.Equal(tags, new List<Dictionary<string, object?>> { S3Fidelity.Boto(S3Fidelity.LifecycleTag("k", "")) }), $"the object must carry k='' ; it carries {Py.Repr(tags)}");

        var header = await AwaitRuleId(s3, bucket, "empty", "empty-value");
        Ensure(RuleOf(header) == "empty-value", $"unexpected header {Py.Repr(header)}");
        var valued = await Expiration(s3, bucket, "valued");
        Ensure(
            valued is null,
            "an empty-value filter is an exact match on '', not a wildcard on the key: the object tagged "
            + $"k=v must carry no expiration, got {Py.Repr(valued)}");
    }
}

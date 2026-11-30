// Translated from behavioral/s3/check_s3_lifecycle_tag_expiration_header_stamps_only_objects_carrying_the_tag.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-expiration-header-stamps-only-objects-carrying-the-tag</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagExpirationHeaderStampsOnlyObjectsCarryingTheTag
{
    /// <summary>
    /// A lifecycle rule filtered by tag must stamp x-amz-expiration on exactly the objects whose tag
    /// set contains the filter tag — not those keyed the same with another value, and not the
    /// untagged — while HeadObject and GetObject agree on every object's header.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-expiration-header-stamps-only-objects-carrying-the-tag")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);
        await PutRules(s3, bucket, Expiring("expire-tagged", TagFilter(ShouldDelete()), 1));
        await AwaitRules(s3, bucket, ["expire-tagged"], "the tag rule is readable");

        (string Key, string? Tagging)[] objects =
        [
            ("tagged", "shouldDelete=true"),
            ("other-value", "shouldDelete=false"),
            ("untagged", null),
            ("extra-tag", "shouldDelete=true&team=orders"),
        ];
        foreach (var (key, tagging) in objects)
        {
            await PutObject(s3, bucket, key, tagging, "payload");
        }

        await AwaitRuleId(s3, bucket, "tagged", "expire-tagged"); // the barrier
        var stamped = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, _) in objects)
        {
            stamped[key] = await Expiration(s3, bucket, key);
        }

        var viaGet = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, _) in objects)
        {
            var (response, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectAsync(bucket, key));
            response.Dispose();
            viaGet[key] = headers.GetValueOrDefault("x-amz-expiration");
        }

        var ruleOf = stamped.ToDictionary(kv => kv.Key, kv => kv.Value is string v ? (object?)RuleOf(v) : null, StringComparer.Ordinal);
        var want = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["tagged"] = "expire-tagged",
            ["other-value"] = null,
            ["untagged"] = null,
            ["extra-tag"] = "expire-tagged",
        };
        Ensure(
            Py.Equal(ruleOf, want),
            "exactly the objects whose tag set CONTAINS shouldDelete=true must be stamped by the rule; "
            + $"HeadObject reported {Py.Repr(stamped)}");
        Ensure(
            Py.Equal(viaGet, stamped),
            $"GetObject and HeadObject must report the same expiration per object; GetObject {Py.Repr(viaGet)} "
            + $"vs HeadObject {Py.Repr(stamped)}");
    }
}

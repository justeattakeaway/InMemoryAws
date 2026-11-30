// Translated from behavioral/s3/check_lifecycle_tag_filter_without_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-tag-filter-without-value-rejected</summary>
/// <remarks>
/// The check switches botocore's parameter validation off to send a Tag with no Value; the .NET SDK
/// doesn't validate required members, so it sends the Tag without a Value as it is.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTagFilterWithoutValueRejected
{
    // The object view of a lifecycle change can lag its configuration read by minutes.
    private const double PropagationBudgetS = 600.0;
    private const string TagKey = "retire";

    /// <summary>
    /// A lifecycle Tag filter that names a Key with no Value element is refused MalformedXML, and the
    /// rule already applying to the bucket's objects is left in place; a Value of "" is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-tag-filter-without-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lc-novalue-");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "valueless", ContentBody = "payload", TagSet = [new Tag { Key = TagKey, Value = string.Empty }] });

        // The legal neighbour: the same tag with an explicit empty Value.
        await S3Fidelity.PutLifecycle(s3, bucket, Document("empty-value", new Tag { Key = TagKey, Value = string.Empty }));
        var deadline = Math.Max(60.0, Math.Min(PropagationBudgetS, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        var stored = await WaitFor(clock, deadline, () => S3Fidelity.LifecycleRulesOrCode(s3, bucket), r => r is List<Dictionary<string, object?>>, "the empty-Value rule readable through GetBucketLifecycleConfiguration");
        var summary = ((List<Dictionary<string, object?>>)stored!).Select(r => (object?)new List<object?> { r["ID"], r.GetValueOrDefault("Filter") }).ToList();
        var wantFilter = new Dictionary<string, object?> { ["Tag"] = new Dictionary<string, object?> { ["Key"] = TagKey, ["Value"] = string.Empty } };
        Ensure(Py.Equal(summary, new List<object?> { new List<object?> { "empty-value", wantFilter } }), $"the empty-Value rule must read back as sent; read {Py.Repr(stored)}");
        await WaitFor(clock, deadline, () => Stamp(s3, bucket, "valueless"), rid => rid == "empty-value", $"HeadObject of the object tagged {TagKey}= naming rule 'empty-value'");

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Document("key-only", new Tag { Key = TagKey })),
            "the call was expected to be refused but returned");
        Ensure(got == S3Fidelity.SchemaRefusal, $"a Tag with no Value must be refused ('MalformedXML', {Py.Repr(S3Fidelity.SchemaRefusalMessage)}); got {S3Fidelity.Repr(got)}");

        var after = await S3Fidelity.LifecycleRulesOrCode(s3, bucket);
        Ensure(Py.Equal(after, stored), $"the refused document replaced the stored rules: {Py.Repr(stored)} -> {Py.Repr(after)}");
        var reads = new List<string?>();
        for (var i = 0; i < 3; i++)
        {
            reads.Add(await Stamp(s3, bucket, "valueless"));
        }

        Ensure(reads.All(r => r == "empty-value"), $"the object must still be stamped by the stored rule after the refusal; read {Py.Repr(reads)}");
    }

    private static LifecycleRule Document(string ruleId, Tag tag) => new()
    {
        Id = ruleId,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Tag = tag },
        Expiration = new LifecycleRuleExpiration { Days = 3 },
    };

    /// <summary><c>_wait_for</c>: reads until <paramref name="done"/> holds; raises naming the last read once the deadline passes.</summary>
    private static async Task<T> WaitFor<T>(FidelityStopwatch clock, double deadline, Func<Task<T>> probe, Func<T, bool> done, string what)
    {
        while (true)
        {
            var value = await probe();
            if (done(value))
            {
                return value;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what}: still not observed; last read {Py.Repr(value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_stamp</c>: the rule id x-amz-expiration names for the key, or null when no rule applies to it.</summary>
    private static async Task<string?> Stamp(AmazonS3Client s3, string bucket, string key) =>
        S3Fidelity.ExpirationStamp(await S3Fidelity.HeadExpiration(s3, bucket, key), "x-amz-expiration is not expiry-date/rule-id shaped; it")?.Rule;
}

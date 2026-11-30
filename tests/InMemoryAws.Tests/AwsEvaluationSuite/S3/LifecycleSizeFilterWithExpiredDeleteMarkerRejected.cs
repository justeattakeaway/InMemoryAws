// Translated from behavioral/s3/check_lifecycle_size_filter_with_expired_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-size-filter-with-expired-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleSizeFilterWithExpiredDeleteMarkerRejected
{
    private const string Check = "lifecycle-size-filter-with-expired-delete-marker-rejected";

    /// <summary>
    /// A lifecycle rule pairing an object-size filter with expired-delete-marker cleanup is refused and
    /// the stored configuration is kept; the same action under a prefix is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-size-filter-with-expired-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lc-sizemarker-");

        await S3Fidelity.PutLifecycle(s3, bucket, SizedExpiry());
        await RuleIdsSettle(ctx, s3, bucket, ["expire-large"]);

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, SizedExpiry(), Marker("markers-large", new LifecycleFilter { ObjectSizeGreaterThan = 2048 })),
            "expected a refusal, the call succeeded");
        Ensure(
            (code, message) == ("InvalidRequest", "ExpiredObjectDeleteMarker cannot be specified with Object Size."),
            $"size filter with ExpiredObjectDeleteMarker answered {S3Fidelity.Repr((code, message))}");
        var stored = await RuleIdsSettle(ctx, s3, bucket, ["expire-large"]);
        Ensure(
            Py.Equal(stored["expire-large"]["Expiration"], new Dictionary<string, object?> { ["Days"] = 30 }),
            $"refused put left the kept rule's Expiration as {Py.Repr(stored["expire-large"]["Expiration"])}");

        await S3Fidelity.PutLifecycle(s3, bucket, SizedExpiry(), Marker("markers-under-prefix", new LifecycleFilter { Prefix = "archive/" }));
        var rules = await RuleIdsSettle(ctx, s3, bucket, ["expire-large", "markers-under-prefix"]);
        var marker = rules["markers-under-prefix"];
        Ensure(
            Py.Equal(marker["Expiration"], new Dictionary<string, object?> { ["ExpiredObjectDeleteMarker"] = true }),
            $"accepted marker rule stored Expiration {Py.Repr(marker["Expiration"])}");
        Ensure(Py.Equal(marker["Filter"], new Dictionary<string, object?> { ["Prefix"] = "archive/" }), $"accepted marker rule Filter {Py.Repr(marker["Filter"])}");
    }

    private static LifecycleRule SizedExpiry() => new()
    {
        Id = "expire-large",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { ObjectSizeGreaterThan = 2048 },
        Expiration = new LifecycleRuleExpiration { Days = 30 },
    };

    private static LifecycleRule Marker(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true },
    };

    /// <summary><c>_rule_ids_settle</c>: polls until the stored rule ids equal <paramref name="want"/> and returns that read's rules by id.</summary>
    private static async Task<Dictionary<string, Dictionary<string, object?>>> RuleIdsSettle(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] want)
    {
        var deadline = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
            if (rules is null && code != "NoSuchLifecycleConfiguration")
            {
                throw Fail($"GetBucketLifecycleConfiguration raised {code}");
            }

            rules ??= [];
            List<string?> got = [.. rules.Select(r => (string?)r["ID"])];
            if (got.SequenceEqual(want))
            {
                return rules.ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"stored lifecycle rules {Py.Repr(got)} never became {Py.Repr(want)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}

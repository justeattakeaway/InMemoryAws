// Translated from behavioral/s3/check_lifecycle_expiration_days_with_expired_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-days-with-expired-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationDaysWithExpiredDeleteMarkerRejected
{
    private const string Check = "lifecycle-expiration-days-with-expired-delete-marker-rejected";

    /// <summary>
    /// A lifecycle Expiration naming both Days and ExpiredObjectDeleteMarker is refused and leaves
    /// the stored configuration as it was, while each element alone is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-days-with-expired-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcdm-");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("markers", new LifecycleRuleExpiration { ExpiredObjectDeleteMarker = true }));

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, Rule("both", new LifecycleRuleExpiration { Days = 30, ExpiredObjectDeleteMarker = true })),
            "the call was expected to be refused but succeeded");
        Ensure(got == S3Fidelity.SchemaRefusal, $"Days with ExpiredObjectDeleteMarker gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(S3Fidelity.SchemaRefusal)}");

        var kept = Summary(await S3Fidelity.StoredLifecycleRules(s3, bucket));
        var wantKept = new List<object?> { ("markers", new Dictionary<string, object?> { ["ExpiredObjectDeleteMarker"] = true }) };
        Ensure(Py.Equal(kept, wantKept), $"after the refusal the stored rules are {Py.Repr(kept)}, expected the delete-marker rule alone");

        await S3Fidelity.PutLifecycle(s3, bucket, Rule("days", new LifecycleRuleExpiration { Days = 30 }));
        var replaced = Summary(await S3Fidelity.StoredLifecycleRules(s3, bucket));
        var wantReplaced = new List<object?> { ("days", new Dictionary<string, object?> { ["Days"] = 30 }) };
        Ensure(Py.Equal(replaced, wantReplaced), $"a Days-only expiration stored {Py.Repr(replaced)}, expected the days rule alone");
    }

    private static LifecycleRule Rule(string id, LifecycleRuleExpiration expiration) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = "logs/" },
        Expiration = expiration,
    };

    private static List<object?> Summary(List<Dictionary<string, object?>> rules) =>
        [.. rules.Select(r => (object?)(r["ID"], r["Expiration"]))];
}

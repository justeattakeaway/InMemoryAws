// Translated from behavioral/s3/check_lifecycle_expiration_date_not_iso8601_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-date-not-iso8601-rejected</summary>
/// <remarks>
/// The check rewrites the serialized Date in a botocore hook; the port sends the document botocore
/// serializes, with the Date so rewritten, through <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationDateNotIso8601Rejected
{
    private const string Check = "lifecycle-expiration-date-not-iso8601-rejected";
    private static readonly Regex DateElement = new("<Date>[^<]*</Date>", RegexOptions.CultureInvariant);

    /// <summary>
    /// An Expiration Date that is not ISO 8601 is refused and stores nothing, while the same rule
    /// with the date written in ISO 8601 at midnight UTC is stored with that date.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-date-not-iso8601-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcdate-");

        var when = new DateTime(2031, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var rule = new LifecycleRule
        {
            Id = "expire-on-date",
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "dated/" },
            Expiration = new LifecycleRuleExpiration { Date = when },
        };

        // botocore's serialization of the configuration, its Date rewritten by the hook.
        var serialized = $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule><Expiration><Date>2031-03-01T00:00:00Z</Date></Expiration>"
            + "<ID>expire-on-date</ID><Filter><Prefix>dated/</Prefix></Filter><Status>Enabled</Status></Rule></LifecycleConfiguration>";
        var matches = DateElement.Matches(serialized).Count;
        if (matches != 1)
        {
            throw Fail($"expected one Date element in the request body, found {matches}");
        }

        var refused = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycleDocument(ctx, bucket, DateElement.Replace(serialized, "<Date>03/01/2031</Date>")),
            "the call was expected to be refused but returned");
        Ensure(refused == S3Fidelity.SchemaRefusal, $"a non-ISO 8601 Date answered {S3Fidelity.Repr(refused)}");
        var absent = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(absent == S3Fidelity.NoLifecycle, $"after the refused configuration the bucket read back {S3Fidelity.Repr(absent)}");

        await S3Fidelity.PutLifecycle(s3, bucket, rule);
        var rules = await StoredRules(ctx, s3, bucket);
        Ensure(rules.Select(r => r.GetValueOrDefault("ID")).SequenceEqual(["expire-on-date"]), $"stored rules {Py.Repr(rules)}");
        var wantExpiration = new Dictionary<string, object?> { ["Date"] = when };
        Ensure(Py.Equal(rules[0].GetValueOrDefault("Expiration"), wantExpiration), $"the ISO 8601 rule stored Expiration {Py.Repr(rules[0].GetValueOrDefault("Expiration"))}, expected {Py.Repr(when)}");
        var wantFilter = new Dictionary<string, object?> { ["Prefix"] = "dated/" };
        Ensure(Py.Equal(rules[0].GetValueOrDefault("Filter"), wantFilter), $"stored filter {Py.Repr(rules[0].GetValueOrDefault("Filter"))}");
    }

    /// <summary><c>_stored_rules</c>: the bucket's stored rules, read until one appears or the time is up.</summary>
    private static async Task<List<Dictionary<string, object?>>> StoredRules(FidelityContext ctx, IAmazonS3 s3, string bucket)
    {
        var budget = Math.Max(5.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30.0));
        var seen = await S3Fidelity.PollLifecycleRules(s3, bucket, r => r is List<Dictionary<string, object?>>, budget);
        return seen as List<Dictionary<string, object?>> ?? throw Fail("the accepted lifecycle configuration never became readable");
    }
}

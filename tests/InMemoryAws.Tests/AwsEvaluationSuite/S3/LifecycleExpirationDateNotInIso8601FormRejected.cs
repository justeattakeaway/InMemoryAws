// Translated from behavioral/s3/check_lifecycle_expiration_date_not_in_iso_8601_form_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-expiration-date-not-in-iso-8601-form-rejected</summary>
/// <remarks>
/// The check rewrites the serialized Date in a botocore hook; the port sends the document botocore
/// serializes, with the Date so rewritten, through <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleExpirationDateNotInIso8601FormRejected
{
    private const string Check = "lifecycle-expiration-date-not-in-iso-8601-form-rejected";

    // The SDK writes a timestamp as ISO 8601; the request body is rewritten to carry these instead.
    private const string IsoText = "<Date>2031-03-01T00:00:00Z</Date>";
    private const string UsText = "<Date>03/01/2031</Date>";
    private static readonly DateTime Expires = new(2031, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// A lifecycle Expiration Date must be ISO 8601: the same date written month/day/year is refused
    /// MalformedXML and leaves the stored rules unchanged, while its ISO 8601 form is stored and read
    /// back as that midnight UTC.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-expiration-date-not-in-iso-8601-form-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-led-");

        await PutWithDateText(ctx, bucket, "iso-date", "first/", IsoText);
        var stored = await Stored(s3, bucket);
        Ensure(Same(stored, "iso-date", "first/"), $"the ISO 8601 rule read back as {Repr(stored)}, expected one rule expiring 2031-03-01T00:00:00+00:00");

        var got = await S3Fidelity.ErrorPair(() => PutWithDateText(ctx, bucket, "us-date", "second/", UsText), "the lifecycle configuration was accepted");
        Ensure(got == S3Fidelity.SchemaRefusal, $"a month/day/year Date gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(S3Fidelity.SchemaRefusal)}");

        var after = await Stored(s3, bucket);
        Ensure(Same(after, "iso-date", "first/"), $"after the refused PUT the rules read {Repr(after)}, expected the ISO 8601 rule alone");
    }

    /// <summary>
    /// <c>_put_with_date_text</c>: botocore's serialization of the one-rule configuration, with its
    /// Date element replaced by <paramref name="dateText"/>.
    /// </summary>
    private static Task<int> PutWithDateText(FidelityContext ctx, string bucket, string ruleId, string prefix, string dateText)
    {
        var body = $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule><Expiration>{IsoText}</Expiration><ID>{ruleId}</ID>"
            + $"<Filter><Prefix>{prefix}</Prefix></Filter><Status>Enabled</Status></Rule></LifecycleConfiguration>";
        Ensure(body.Contains(IsoText, StringComparison.Ordinal), $"the serialized lifecycle body carries no {Py.Repr(IsoText)}: {Py.Repr(body)}");
        return S3Fidelity.PutLifecycleDocument(ctx, bucket, body.Replace(IsoText, dateText, StringComparison.Ordinal));
    }

    private static async Task<List<(string Id, string? Prefix, DateTime? Date)>> Stored(IAmazonS3 s3, string bucket)
    {
        var rules = await S3Fidelity.StoredLifecycleRules(s3, bucket);
        return [.. rules.Select(r => (
            (string)r["ID"]!,
            (string?)((Dictionary<string, object?>)r["Filter"]!).GetValueOrDefault("Prefix"),
            (DateTime?)((Dictionary<string, object?>)r["Expiration"]!).GetValueOrDefault("Date")))];
    }

    private static bool Same(List<(string Id, string? Prefix, DateTime? Date)> rules, string id, string prefix) =>
        rules.Count == 1 && rules[0].Id == id && rules[0].Prefix == prefix && rules[0].Date == Expires;

    private static string Repr(List<(string Id, string? Prefix, DateTime? Date)> rules) =>
        "[" + string.Join(", ", rules.Select(r => $"({Py.Repr(r.Id)}, {Py.Repr(r.Prefix)}, {r.Date:O})")) + "]";
}

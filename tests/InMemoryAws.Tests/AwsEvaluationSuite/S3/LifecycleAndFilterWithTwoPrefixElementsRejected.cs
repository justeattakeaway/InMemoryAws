// Translated from behavioral/s3/check_lifecycle_and_filter_with_two_prefix_elements_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-and-filter-with-two-prefix-elements-rejected</summary>
/// <remarks>
/// The check swaps the request body for a hand-written document in a botocore hook; the port sends
/// the same document with <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleAndFilterWithTwoPrefixElementsRejected
{
    private const string Check = "lifecycle-and-filter-with-two-prefix-elements-rejected";

    /// <summary>
    /// A lifecycle Filter And takes one Prefix and any number of Tags: a second Prefix is refused as
    /// an invalid request and leaves the stored rule as it was.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-and-filter-with-two-prefix-elements-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcand-");

        // Positive control: one Prefix beside two Tags, sent through the same raw path.
        var ok = await S3Fidelity.PutLifecycleDocument(ctx, bucket, Document("reports/"));
        Ensure(ok == 200, $"control put answered {ok}");
        var stored = await StoredRule(ctx, s3, bucket, "reports/");
        var andOp = (Dictionary<string, object?>)((Dictionary<string, object?>)stored["Filter"]!)["And"]!;
        var tagsBack = ((List<object?>?)andOp.GetValueOrDefault("Tags") ?? [])
            .Cast<Dictionary<string, object?>>()
            .Select(t => ((string)t["Key"]!, (string)t["Value"]!))
            .Order()
            .ToList();
        Ensure(tagsBack.SequenceEqual([("stage", "final"), ("team", "finance")]), $"control rule's And tags read back {Py.Repr(tagsBack)}");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycleDocument(ctx, bucket, Document("reports/", "invoices/")), "expected a refusal, but the call succeeded");
        Ensure(got == ("InvalidRequest", "An And operator may only contain one 'Prefix'."), $"an And filter with two Prefix elements gave {S3Fidelity.Repr(got)}");

        var after = await StoredRule(ctx, s3, bucket, "reports/");
        Ensure(Py.Equal(after, stored), $"the refused put changed the stored rule: {Py.Repr(stored)} -> {Py.Repr(after)}");

        // The identical request with the second Prefix removed is accepted again.
        var again = await S3Fidelity.PutLifecycleDocument(ctx, bucket, Document("invoices/"));
        Ensure(again == 200, $"restored put answered {again}");
        var final = await StoredRule(ctx, s3, bucket, "invoices/");
        Ensure(Py.Equal(final["ID"], "archive-reports"), $"after the one-Prefix put the stored rule is {Py.Repr(final)}");

        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
    }

    /// <summary>A one-rule configuration whose Filter And holds <paramref name="prefixes"/> and two tags.</summary>
    private static string Document(params string[] prefixes) =>
        $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\"><Rule><ID>archive-reports</ID>"
        + "<Filter><And>" + string.Concat(prefixes.Select(p => $"<Prefix>{p}</Prefix>"))
        + "<Tag><Key>team</Key><Value>finance</Value></Tag>"
        + "<Tag><Key>stage</Key><Value>final</Value></Tag>"
        + "</And></Filter><Status>Enabled</Status>"
        + "<Expiration><Days>30</Days></Expiration></Rule></LifecycleConfiguration>";

    /// <summary><c>_rule</c>: the one stored rule, read until its And Prefix is <paramref name="prefix"/>.</summary>
    private static async Task<Dictionary<string, object?>> StoredRule(FidelityContext ctx, IAmazonS3 s3, string bucket, string prefix)
    {
        var budget = Math.Min(120.0, Math.Max(ctx.TimeLeftSeconds - 60.0, 15.0));
        var seen = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Matches(r, prefix), budget);
        Ensure(Matches(seen, prefix), $"expected one rule whose And Prefix is {Py.Repr(prefix)}, read {Py.Repr(seen)}");
        return ((List<Dictionary<string, object?>>)seen!)[0];

        static bool Matches(object? read, string prefix) =>
            read is List<Dictionary<string, object?>> { Count: 1 } rules
            && rules[0].GetValueOrDefault("Filter") is Dictionary<string, object?> filter
            && filter.GetValueOrDefault("And") is Dictionary<string, object?> and
            && Equals(and.GetValueOrDefault("Prefix"), prefix);
    }
}

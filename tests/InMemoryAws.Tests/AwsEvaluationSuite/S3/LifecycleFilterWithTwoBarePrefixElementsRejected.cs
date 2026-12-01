// Translated from behavioral/s3/check_lifecycle_filter_with_two_bare_prefix_elements_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-filter-with-two-bare-prefix-elements-rejected</summary>
/// <remarks>
/// The check swaps the request body for a hand-written document in a botocore hook; the port sends
/// the same document with <see cref="S3Fidelity.PutLifecycleDocument"/>.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleFilterWithTwoBarePrefixElementsRejected
{
    private const string Check = "lifecycle-filter-with-two-bare-prefix-elements-rejected";

    /// <summary>
    /// A lifecycle rule Filter holds at most one Prefix: a Filter with two Prefix elements is refused
    /// and the stored rule is unchanged, while the same rule with one Prefix is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-filter-with-two-bare-prefix-elements-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcbare-");

        var first = await S3Fidelity.PutLifecycleDocument(ctx, bucket, ConfigXml("scratch/"));
        Ensure(first == 200, $"one-Prefix put answered {first}");
        var before = await StoredPrefix(ctx, s3, bucket, "scratch/");
        Ensure(Py.Equal(before["Expiration"], new Dictionary<string, object?> { ["Days"] = 7 }), $"stored rule's expiration is {Py.Repr(before)}");

        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.PutLifecycleDocument(ctx, bucket, ConfigXml("scratch/", "temp/")), "the call was expected to be refused but returned");
        Ensure(refused == S3Fidelity.SchemaRefusal, $"a Filter with two Prefix elements gave {S3Fidelity.Repr(refused)}");
        var unchanged = await StoredPrefix(ctx, s3, bucket, "scratch/");
        Ensure(Py.Equal(unchanged, before), $"the refused put altered the rule: {Py.Repr(before)} -> {Py.Repr(unchanged)}");

        var second = await S3Fidelity.PutLifecycleDocument(ctx, bucket, ConfigXml("temp/"));
        Ensure(second == 200, $"restored put answered {second}");
        var after = await StoredPrefix(ctx, s3, bucket, "temp/");
        Ensure(Py.Equal(after["ID"], "expire-scratch"), $"after the one-Prefix put the rule reads {Py.Repr(after)}");

        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
    }

    /// <summary>One rule expiring objects after 7 days, its Filter listing <paramref name="prefixes"/>.</summary>
    private static string ConfigXml(params string[] prefixes) =>
        $"<LifecycleConfiguration xmlns=\"{S3Fidelity.S3Namespace}\">"
        + "<Rule><ID>expire-scratch</ID><Filter>" + string.Concat(prefixes.Select(p => $"<Prefix>{p}</Prefix>")) + "</Filter><Status>Enabled</Status>"
        + "<Expiration><Days>7</Days></Expiration></Rule></LifecycleConfiguration>";

    /// <summary><c>_stored_prefix</c>: reads the configuration until its single rule filters on <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> StoredPrefix(FidelityContext ctx, IAmazonS3 s3, string bucket, string want)
    {
        var budget = Math.Min(120.0, Math.Max(ctx.TimeLeftSeconds - 60.0, 15.0));
        var seen = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Matches(r, want), budget);
        Ensure(Matches(seen, want), $"no single rule filtering on {Py.Repr(want)} appeared; read {Py.Repr(seen)}");
        return ((List<Dictionary<string, object?>>)seen!)[0];

        static bool Matches(object? read, string want) =>
            read is List<Dictionary<string, object?>> { Count: 1 } rules
            && rules[0].GetValueOrDefault("Filter") is Dictionary<string, object?> filter
            && Equals(filter.GetValueOrDefault("Prefix"), want);
    }
}

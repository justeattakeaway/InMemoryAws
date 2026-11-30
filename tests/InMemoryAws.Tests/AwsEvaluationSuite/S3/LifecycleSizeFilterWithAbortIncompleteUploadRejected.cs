// Translated from behavioral/s3/check_lifecycle_size_filter_with_abort_incomplete_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-size-filter-with-abort-incomplete-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleSizeFilterWithAbortIncompleteUploadRejected
{
    private const string Check = "lifecycle-size-filter-with-abort-incomplete-upload-rejected";

    /// <summary>
    /// An object-size filter on an AbortIncompleteMultipartUpload rule is refused and the stored
    /// rules are kept; the same abort action under a key prefix is accepted and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-size-filter-with-abort-incomplete-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lc-sizeabort-");

        await S3Fidelity.PutLifecycle(s3, bucket, SmallExpiry());
        await StoredRules(ctx, s3, bucket, ["expire-small"]);

        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, SmallExpiry(), Abort("abort-small", new LifecycleFilter { ObjectSizeLessThan = 1048576 })),
            "the call was accepted where a refusal was expected");
        Ensure(
            got == ("InvalidRequest", "AbortIncompleteMultipartUpload cannot be specified with Object Size."),
            $"size filter on an abort-incomplete-upload rule answered {S3Fidelity.Repr(got)}");
        var kept = await StoredRules(ctx, s3, bucket, ["expire-small"]);
        var smallFilter = new Dictionary<string, object?> { ["ObjectSizeLessThan"] = 1048576 };
        Ensure(Py.Equal(kept["expire-small"]["Filter"], smallFilter), $"kept rule's filter is {Py.Repr(kept["expire-small"]["Filter"])}");

        await S3Fidelity.PutLifecycle(s3, bucket, SmallExpiry(), Abort("abort-under-prefix", new LifecycleFilter { Prefix = "uploads/" }));
        var stored = await StoredRules(ctx, s3, bucket, ["expire-small", "abort-under-prefix"]);
        var abort = stored["abort-under-prefix"];
        var wantAbort = new Dictionary<string, object?> { ["DaysAfterInitiation"] = 3 };
        Ensure(Py.Equal(abort.GetValueOrDefault("AbortIncompleteMultipartUpload"), wantAbort), $"accepted abort rule stored {Py.Repr(abort.GetValueOrDefault("AbortIncompleteMultipartUpload"))}");
        var wantFilter = new Dictionary<string, object?> { ["Prefix"] = "uploads/" };
        Ensure(Py.Equal(abort["Filter"], wantFilter), $"accepted abort rule Filter {Py.Repr(abort["Filter"])}");
    }

    private static LifecycleRule SmallExpiry() => new()
    {
        Id = "expire-small",
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { ObjectSizeLessThan = 1048576 },
        Expiration = new LifecycleRuleExpiration { Days = 45 },
    };

    private static LifecycleRule Abort(string id, LifecycleFilter filter) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = filter,
        AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 3 },
    };

    /// <summary><c>_stored_rules</c>: reads the lifecycle rules until their ids are <paramref name="ids"/>.</summary>
    private static async Task<Dictionary<string, Dictionary<string, object?>>> StoredRules(FidelityContext ctx, IAmazonS3 s3, string bucket, string[] ids)
    {
        var budget = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 30));
        var read = await S3Fidelity.PollLifecycleRules(s3, bucket, r => Ids(r).SequenceEqual(ids), budget, intervalS: 1.0);
        Ensure(Ids(read).SequenceEqual(ids), $"lifecycle rule ids {Py.Repr(Ids(read))}, wanted {Py.Repr(ids)}");
        return ((List<Dictionary<string, object?>>)read!).ToDictionary(r => (string)r["ID"]!, StringComparer.Ordinal);

        static List<string> Ids(object? read) => read is List<Dictionary<string, object?>> rules ? [.. rules.Select(r => (string)r["ID"]!)] : [];
    }
}

// Translated from behavioral/s3/check_lifecycle_transition_out_of_deep_archive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.lifecycle-transition-out-of-deep-archive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class LifecycleTransitionOutOfDeepArchiveRejected
{
    private const string Check = "lifecycle-transition-out-of-deep-archive-rejected";

    /// <summary>
    /// Lifecycle transitions only run down the storage-class waterfall: GLACIER then DEEP_ARCHIVE is
    /// accepted, while DEEP_ARCHIVE then GLACIER is refused with InvalidArgument and stores nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.lifecycle-transition-out-of-deep-archive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-lcda-");

        var accepted = S3Fidelity.TransitionRule("glacier-then-deep", "cold/", [(90, "GLACIER"), (365, "DEEP_ARCHIVE")]);
        await S3Fidelity.PutLifecycle(s3, bucket, accepted);
        var want = Shape([S3Fidelity.Boto(accepted)]);
        var got = await ReadUntil(ctx, s3, bucket, want);
        Ensure(Py.Equal(got, want), $"the GLACIER -> DEEP_ARCHIVE rule read back as {Py.Repr(got)}, expected {Py.Repr(want)}");

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutLifecycle(s3, bucket, S3Fidelity.TransitionRule("deep-then-glacier", "cold/", [(90, "DEEP_ARCHIVE"), (365, "GLACIER")])),
            "expected the configuration to be refused, but S3 accepted it");
        var expected =
            "'Days' in the 'Transition' action for StorageClass 'DEEP_ARCHIVE' for filter '(prefix=cold/)'"
            + " must be greater than 'Days' in the 'Transition' action for StorageClass 'GLACIER'"
            + " for filter '(prefix=cold/)'";
        Ensure((code, message) == ("InvalidArgument", expected), $"DEEP_ARCHIVE@90 -> GLACIER@365 answered {S3Fidelity.Repr((code, message))}");

        var after = Shape(await S3Fidelity.StoredLifecycleRules(s3, bucket));
        Ensure(Py.Equal(after, want), $"the refused configuration changed the stored rules to {Py.Repr(after)}");
    }

    /// <summary><c>_shape(rules)</c>: sorted (ID, transitions sorted by Days as (days, class) pairs).</summary>
    private static List<object?> Shape(IEnumerable<Dictionary<string, object?>> rules) =>
    [
        .. rules
            .Select(r => (Id: (string)r["ID"]!, Transitions: ((List<Dictionary<string, object?>>)r["Transitions"]!).OrderBy(t => (int)t["Days"]!).Select(t => ((int)t["Days"]!, (string)t["StorageClass"]!)).ToList()))
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => (object?)(r.Id, r.Transitions)),
    ];

    /// <summary><c>_read_until</c>: polls GetBucketLifecycleConfiguration until it returns <paramref name="want"/>, within the check's time.</summary>
    private static async Task<List<object?>?> ReadUntil(FidelityContext ctx, IAmazonS3 s3, string bucket, List<object?> want)
    {
        var until = Math.Max(20.0, ctx.TimeLeftSeconds - 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (rules, code) = await S3Fidelity.LifecycleRules(s3, bucket);
            if (rules is null && code != "NoSuchLifecycleConfiguration")
            {
                throw Fail($"GetBucketLifecycleConfiguration raised {code}");
            }

            var seen = rules is null ? null : Shape(rules);
            if (Py.Equal(seen, want) || clock.Elapsed.TotalSeconds >= until)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

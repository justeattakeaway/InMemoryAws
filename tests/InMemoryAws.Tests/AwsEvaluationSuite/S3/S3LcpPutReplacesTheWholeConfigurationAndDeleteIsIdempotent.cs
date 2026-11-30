// Translated from behavioral/s3/check_s3_lcp_put_replaces_the_whole_configuration_and_delete_is_idempotent.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lcp-put-replaces-the-whole-configuration-and-delete-is-idempotent</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LcpPutReplacesTheWholeConfigurationAndDeleteIsIdempotent
{
    private const string NoLifecycleMessage = "The lifecycle configuration does not exist";

    /// <summary>
    /// A second PUT replaces the configuration rather than merging it, and DELETE is idempotent. A
    /// bucket "has a lifecycle policy" exactly while GET answers; PUT and DELETE are its only
    /// transitions, and a PUT after DELETE must restore that state from scratch, not from a ghost.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lcp-put-replaces-the-whole-configuration-and-delete-is-idempotent")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3LcpFidelity.MakeBucket(ctx);
        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("a1", "a/", 10), S3LcpFidelity.Expiring("a2", "b/", 20));
        await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["a1", "a2"]), $"the first configuration on {bucket}");

        await S3Fidelity.PutLifecycle(s3, bucket, S3LcpFidelity.Expiring("b1", "c/", 30));
        var read = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.IsConfig(r) && S3LcpFidelity.RuleIds(r).Contains("b1"), $"the replacing configuration on {bucket}");
        Ensure(
            S3LcpFidelity.RuleIds(read).SequenceEqual(["b1"]),
            $"after the second PUT the bucket holds rules {Py.Repr(S3LcpFidelity.RuleIds(read))}; PUT replaces, it does not merge");

        var resp = await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
        Ensure((int)resp.HttpStatusCode == 204, $"DeleteBucketLifecycle answered HTTP {(int)resp.HttpStatusCode}, expected 204");
        var gone = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => Equals(r, "NoSuchLifecycleConfiguration"), $"the deleted configuration on {bucket}");
        Ensure(Equals(gone, "NoSuchLifecycleConfiguration"), $"GET after DELETE answered {Py.Repr(gone)}");
        var (_, message) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(
            message == NoLifecycleMessage,
            "GET after DELETE must refuse NoSuchLifecycleConfiguration with message "
            + $"{Py.Repr(NoLifecycleMessage)}; got {Py.Repr(message)}");

        var again = await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });
        Ensure(
            (int)again.HttpStatusCode == 204,
            $"a second DeleteBucketLifecycle answered HTTP {(int)again.HttpStatusCode}; deleting an absent configuration is a no-op success");

        var restoredRule = S3LcpFidelity.Expiring("c1", "d/", 5);
        await S3Fidelity.PutLifecycle(s3, bucket, restoredRule);
        var restored = await S3LcpFidelity.SettledLifecycle(s3, bucket, r => S3LcpFidelity.RuleIds(r).SequenceEqual(["c1"]), $"the restored configuration on {bucket}");
        Ensure(
            Py.Equal(S3LcpFidelity.Rules(restored), S3Fidelity.BotoRules(restoredRule)),
            "a PUT after DELETE must restore cleanly with no ghost rule from the deleted configuration; "
            + $"read {Py.Repr(S3LcpFidelity.Rules(restored))}");
    }
}

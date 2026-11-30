// Translated from behavioral/s3/check_s3_lifecycle_tag_get_rejected_once_the_configuration_is_deleted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-get-rejected-once-the-configuration-is-deleted</summary>
/// <remarks>
/// The .NET SDK answers NoSuchLifecycleConfiguration as an empty configuration, so the refusal's code
/// and message are read off the wire.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagGetRejectedOnceTheConfigurationIsDeleted
{
    /// <summary>
    /// DeleteBucketLifecycle is refused by a later control-plane GET and also stops the data plane: an
    /// object HeadObject already stamped with the rule's Expiration header loses it once the deletion
    /// catches up — the same removal, proved by two independent reads.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-get-rejected-once-the-configuration-is-deleted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        var (code, message) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        Ensure(
            code == "NoSuchLifecycleConfiguration",
            $"a never-configured bucket must refuse the read NoSuchLifecycleConfiguration; got {Py.Repr(code)}");
        Ensure(
            message == "The lifecycle configuration does not exist",
            $"NoSuchLifecycleConfiguration must carry the exact message; got {Py.Repr(message)}");
        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket }); // a no-op success with nothing configured

        await PutRules(s3, bucket, Expiring("expire-tagged", TagFilter(ShouldDelete()), 1));
        await AwaitRules(s3, bucket, ["expire-tagged"], "the tag rule is readable");

        const string key = "tagged-object";
        await PutObject(s3, bucket, key, "shouldDelete=true", "payload");
        await AwaitRuleId(s3, bucket, key, "expire-tagged"); // the data-plane barrier before the delete

        await s3.DeleteLifecycleConfigurationAsync(new DeleteLifecycleConfigurationRequest { BucketName = bucket });

        var gone = await Poll(() => ReadWithMessage(ctx, s3, bucket), b => b.ContainsKey("_error"), "the deleted configuration stops being readable");
        var want = new Dictionary<string, object?>
        {
            ["_error"] = "NoSuchLifecycleConfiguration",
            ["_message"] = "The lifecycle configuration does not exist",
        };
        Ensure(
            Py.Equal(gone, want),
            "after DeleteBucketLifecycle the read must be refused NoSuchLifecycleConfiguration with its "
            + $"exact message, not answered with an empty rule list; got {Py.Repr(gone)}");

        var unstamped = await Poll(
            () => Expiration(s3, bucket, key),
            h => h is null,
            "HeadObject stops stamping the object once the configuration backing it is deleted");
        Ensure(
            unstamped is null,
            "after DeleteBucketLifecycle the object must stop carrying an Expiration header; HeadObject "
            + $"still reports {Py.Repr(unstamped)}");
    }

    /// <summary>
    /// <c>_read(s3, bucket)</c>: the body, or <c>{"_error": code, "_message": message}</c> on a refusal.
    /// </summary>
    private static async Task<Dictionary<string, object?>> ReadWithMessage(FidelityContext ctx, Amazon.S3.IAmazonS3 s3, string bucket)
    {
        var body = await Read(s3, bucket);
        if (!body.ContainsKey("_error"))
        {
            return body;
        }

        var (code, message) = await S3Fidelity.LifecycleRefusal(ctx, bucket);
        return new Dictionary<string, object?> { ["_error"] = code, ["_message"] = message };
    }
}

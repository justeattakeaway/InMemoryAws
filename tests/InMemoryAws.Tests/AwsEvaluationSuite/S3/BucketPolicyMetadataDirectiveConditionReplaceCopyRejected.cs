// Translated from behavioral/s3/check_bucket_policy_metadata_directive_condition_replace_copy_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-policy-metadata-directive-condition-replace-copy-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyMetadataDirectiveConditionReplaceCopyRejected
{
    private const string Check = "bucket-policy-metadata-directive-condition-replace-copy-rejected";

    /// <summary>
    /// A Deny on s3:PutObject keyed on s3:x-amz-metadata-directive refuses a copy that replaces
    /// metadata and writes no destination, while a copy that keeps the source metadata is stored.
    /// Reference: https://docs.aws.amazon.com/service-authorization/latest/reference/list_s3.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-policy-metadata-directive-condition-replace-copy-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdir-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3BucketCompare.Put(s3, bucket, "origin.txt", "source-bytes"u8.ToArray(), r =>
        {
            r.ContentType = "text/plain";
            r.Metadata["stage"] = "draft";
        });

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = S3PolicyConditionProbes.DenyPolicy(
                ctx,
                "CopiesKeepSourceMetadata",
                "s3:PutObject",
                $"{bucket}/*",
                new JsonObject { ["StringEquals"] = new JsonObject { ["s3:x-amz-metadata-directive"] = "REPLACE" } }),
        });
        ctx.OnCleanup(() => s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket }));

        Task<CopyObjectResponse> ReplaceCopy(string key)
        {
            var copy = new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "origin.txt",
                DestinationBucket = bucket,
                DestinationKey = key,
                MetadataDirective = S3MetadataDirective.REPLACE,
                ContentType = "text/plain",
            };
            copy.Metadata["stage"] = "final";
            return s3.CopyObjectAsync(copy);
        }

        // each probe that lands before the Deny is enforced writes its own key, never one asserted below
        var attempt = 0;
        await S3PolicyConditionProbes.Until(
            ctx,
            () => S3PolicyConditionProbes.Outcome(() => ReplaceCopy($"probe-{++attempt}.txt")),
            r => r.Code != "OK",
            "the metadata-directive Deny takes effect",
            streak: 3);

        var want = ("AccessDenied", S3PolicyConditionProbes.DenialMessage(ctx, "s3:PutObject", $"{bucket}/final.txt"));
        var got = await S3Fidelity.ErrorPair(() => ReplaceCopy("final.txt"), "expected a refusal, the call returned a response");
        Ensure(got == want, $"a REPLACE copy under the Deny: expected {S3Fidelity.Repr(want)}, got {S3Fidelity.Repr(got)}");
        var gone = await S3Fidelity.HeadError(s3, bucket, "final.txt", "the refused copy must write no destination, got ('OK', ...)");
        Ensure(gone == ("404", "Not Found"), $"the refused copy must write no destination, got {S3Fidelity.Repr(gone)}");

        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "origin.txt",
            DestinationBucket = bucket,
            DestinationKey = "kept.txt",
            MetadataDirective = S3MetadataDirective.COPY,
        });
        using var kept = await s3.GetObjectAsync(bucket, "kept.txt");
        var keptBody = await S3Fidelity.ReadBody(kept);
        var keptMetadata = S3Fidelity.UserMetadata(kept.Metadata);
        Ensure(
            keptBody.AsSpan().SequenceEqual("source-bytes"u8) && Py.Equal(keptMetadata, new Dictionary<string, string> { ["stage"] = "draft" }),
            "a COPY directive copy is outside the condition and must carry the source bytes and " +
            $"metadata, read ({Py.Repr(keptBody)}, {Py.Repr(keptMetadata)})");

        await s3.DeleteBucketPolicyAsync(new DeleteBucketPolicyRequest { BucketName = bucket });
        await S3PolicyConditionProbes.Until(
            ctx, () => S3PolicyConditionProbes.Outcome(() => ReplaceCopy("final.txt")), r => r.Code == "OK", "the REPLACE copy after the policy is removed");
        var final = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(bucket, "final.txt")).Metadata);
        Ensure(
            Py.Equal(final, new Dictionary<string, string> { ["stage"] = "final" }),
            $"with the policy removed the REPLACE copy must carry the new metadata, read {Py.Repr(final)}");
    }
}

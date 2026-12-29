// Translated from behavioral/s3/check_metadata_directive_condition_denies_replace_copies_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-directive-condition-denies-replace-copies-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MetadataDirectiveConditionDeniesReplaceCopiesRejected
{
    private const string Check = "metadata-directive-condition-denies-replace-copies-rejected";
    private const string Accepted = "expected a refusal, the request was accepted";

    /// <summary>
    /// <c>_wait_for_deny</c>: sends <paramref name="send"/> against fresh throwaway keys until it is refused
    /// AccessDenied twice running, so the new bucket policy governs the graded copies.
    /// </summary>
    private static async Task WaitForDeny(FidelityContext ctx, Func<int, Task> send, double capSeconds = 30.0)
    {
        var limit = Math.Max(5.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - 10.0));
        var clock = FidelityTime.StartNew();
        for (var (consecutive, i) = (0, 1); consecutive < 2; i++)
        {
            var error = await FidelityContext.CaptureError(() => send(i));
            consecutive = error?.Code == "AccessDenied" ? consecutive + 1 : 0;
            if (consecutive < 2)
            {
                Ensure(clock.Elapsed.TotalSeconds <= limit, $"policy not enforced within {limit:F0}s, last: {error?.ToString() ?? "accepted"}");
                await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    private static bool IsDraft(Dictionary<string, string> metadata) => metadata.Count == 1 && metadata.GetValueOrDefault("stage") == "draft";

    /// <summary>
    /// A bucket policy denying s3:PutObject when s3:x-amz-metadata-directive is REPLACE refuses a
    /// copy and an in-place copy that replace metadata; a COPY-directive copy keeps the source's.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-directive-condition-denies-replace-copies-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var caller = ctx.CallerArn;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-mdir-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = JsonSerializer.Serialize(new
            {
                Version = "2012-10-17",
                Statement = new[]
                {
                    new
                    {
                        Sid = "KeepMetadataOnCopy",
                        Effect = "Deny",
                        Principal = new { AWS = ctx.Account },
                        Action = "s3:PutObject",
                        Resource = $"arn:aws:s3:::{bucket}/*",
                        Condition = new { StringEquals = new Dictionary<string, string> { ["s3:x-amz-metadata-directive"] = "REPLACE" } },
                    },
                },
            }),
        });

        Task<CopyObjectResponse> Copy(string key, S3MetadataDirective directive, string? stage = null, string? contentType = null)
        {
            var request = new CopyObjectRequest
            {
                SourceBucket = bucket,
                SourceKey = "source.txt",
                DestinationBucket = bucket,
                DestinationKey = key,
                MetadataDirective = directive,
            };
            if (stage is not null)
            {
                request.Metadata["stage"] = stage;
            }

            if (contentType is not null)
            {
                request.ContentType = contentType;
            }

            return s3.CopyObjectAsync(request);
        }

        await S3BucketCompare.Put(s3, bucket, "source.txt", "original"u8.ToArray(), r =>
        {
            r.ContentType = "text/plain";
            r.Metadata["stage"] = "draft";
        });
        await WaitForDeny(ctx, i => Copy($"warmup/{i}", S3MetadataDirective.REPLACE));

        (string? Code, string? Message) Denied(string key) => (
            "AccessDenied",
            $"User: {caller} is not authorized to perform: s3:PutObject on resource: " +
            $"\"arn:aws:s3:::{bucket}/{key}\" with an explicit deny in a resource-based policy");

        var got = await S3Fidelity.ClientError(() => Copy("copy.txt", S3MetadataDirective.REPLACE, "final", "application/json"), Accepted);
        Ensure(got == Denied("copy.txt"), $"a REPLACE copy was answered {S3Fidelity.Repr(got)}");
        var absent = await S3Fidelity.HeadError(s3, bucket, "copy.txt", Accepted);
        Ensure(absent.Code == "404", $"the refused copy created its destination: {Py.Repr(absent)}");

        got = await S3Fidelity.ClientError(() => Copy("source.txt", S3MetadataDirective.REPLACE, "final"), Accepted);
        Ensure(got == Denied("source.txt"), $"an in-place REPLACE copy was answered {S3Fidelity.Repr(got)}");
        var kept = S3Fidelity.UserMetadata((await s3.GetObjectMetadataAsync(bucket, "source.txt")).Metadata);
        Ensure(IsDraft(kept), $"the refused in-place copy changed the source metadata to {Py.Repr(kept)}");

        await Copy("copy.txt", S3MetadataDirective.COPY);
        var copied = await s3.GetObjectMetadataAsync(bucket, "copy.txt");
        var seen = (Metadata: S3Fidelity.UserMetadata(copied.Metadata), ContentType: copied.Headers.ContentType);
        Ensure(
            IsDraft(seen.Metadata) && seen.ContentType == "text/plain",
            $"the COPY-directive copy carries {Py.Repr(seen)}, expected the source's metadata and type");
        var body = await S3Fidelity.GetBytes(s3, bucket, "copy.txt");
        Ensure(body.AsSpan().SequenceEqual("original"u8), $"the allowed copy reads back as {Py.Repr(body)}");
    }
}

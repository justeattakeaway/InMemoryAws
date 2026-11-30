// Translated from behavioral/s3/check_copy_object_unknown_tagging_directive_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-unknown-tagging-directive-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectUnknownTaggingDirectiveRejected
{
    /// <summary>
    /// CopyObject refuses a TaggingDirective other than COPY or REPLACE and writes no destination;
    /// COPY carries the source tag set over and REPLACE swaps in the request's tags.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-unknown-tagging-directive-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cptag-");
        var payload = "tagged source payload"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "origin.bin",
            InputStream = new MemoryStream(payload),
            TagSet = [new Tag { Key = "stage", Value = "raw" }, new Tag { Key = "owner", Value = "ingest" }],
        });

        // The .NET SDK sends a CopyObject that carries tags with the REPLACE directive whatever the
        // request names, so the MERGE copy goes over raw HTTP, with the headers boto3 sends.
        var (status, code, message) = await S3Fidelity.SendRaw(
            ctx,
            HttpMethod.Put,
            $"{bucket}/merged.bin",
            ("x-amz-copy-source", $"{bucket}/origin.bin"),
            ("x-amz-tagging-directive", "MERGE"),
            ("x-amz-tagging", "stage=clean"));
        Ensure(status >= 300, "CopyObject with TaggingDirective 'MERGE' succeeded");
        var got = (code, message);
        Ensure(got == ("InvalidArgument", "Unknown tagging directive."), $"expected InvalidArgument 'Unknown tagging directive.', got {S3Fidelity.Repr(got)}");
        var headError = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, "merged.bin"));
        var leftover = headError is null ? null : S3Fidelity.HeadError(headError).Code;
        Ensure(leftover == "404", $"the refused copy left a destination object; HeadObject gave {Py.Repr(leftover)}");

        await s3.CopyObjectAsync(Copy(bucket, "copied.bin", TaggingDirective.COPY, null));
        var copied = await TagSet(s3, bucket, "copied.bin");
        Ensure(Py.Equal(copied, new Dictionary<string, object?> { ["stage"] = "raw", ["owner"] = "ingest" }), $"COPY produced tags {Py.Repr(copied)}");
        await s3.CopyObjectAsync(Copy(bucket, "replaced.bin", TaggingDirective.REPLACE, [new Tag { Key = "stage", Value = "clean" }]));
        var replaced = await TagSet(s3, bucket, "replaced.bin");
        Ensure(Py.Equal(replaced, new Dictionary<string, object?> { ["stage"] = "clean" }), $"REPLACE produced tags {Py.Repr(replaced)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, "replaced.bin");
        Ensure(body.SequenceEqual(payload), $"the copied bytes differ from the source: {Py.Repr(body)}");
        var still = await TagSet(s3, bucket, "origin.bin");
        Ensure(Py.Equal(still, new Dictionary<string, object?> { ["stage"] = "raw", ["owner"] = "ingest" }), $"the source tags changed to {Py.Repr(still)}");
    }

    private static CopyObjectRequest Copy(string bucket, string key, TaggingDirective directive, List<Tag>? tags) => new()
    {
        SourceBucket = bucket,
        SourceKey = "origin.bin",
        DestinationBucket = bucket,
        DestinationKey = key,
        TaggingDirective = directive,
        TagSet = tags,
    };

    /// <summary><c>_tag_set(s3, bucket, key)</c>.</summary>
    private static async Task<Dictionary<string, object?>> TagSet(IAmazonS3 s3, string bucket, string key) =>
        ((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [])
            .ToDictionary(t => t.Key, t => (object?)t.Value, StringComparer.Ordinal);
}

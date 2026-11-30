// Translated from behavioral/s3/check_copy_object_copy_source_without_key_segment_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-copy-source-without-key-segment-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectCopySourceWithoutKeySegmentRejected
{
    private const string Check = "copy-object-copy-source-without-key-segment-rejected";
    private static readonly byte[] Payload = "copy source payload: 0123456789abcdef\n"u8.ToArray();

    /// <summary>
    /// A copy source naming only a bucket, with or without a trailing slash, is refused and
    /// writes no destination object, while bucket/key copies the exact source bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-copy-source-without-key-segment-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-behav-s3-cpsrc-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "origin/data.bin", InputStream = new MemoryStream(Payload) });

        // The .NET SDK builds CopySource from a bucket and a key, so it can't send a source with no
        // key segment: the CopyObject goes over raw HTTP, with the header boto3 sends.
        var bare = await CopyRaw(ctx, bucket, "dest/bare.bin", bucket);
        Ensure(bare == ("InvalidArgument", "Invalid copy source object key"), $"a copy source with no slash answered {S3Fidelity.Repr(bare)}");
        var trailing = await CopyRaw(ctx, bucket, "dest/trailing.bin", $"{bucket}/");
        Ensure(trailing == ("InvalidArgument", "Invalid copy source object key"), $"a copy source ending in a slash with no key answered {S3Fidelity.Repr(trailing)}");

        var listed = await Keys(s3, bucket);
        Ensure(listed.SequenceEqual(["origin/data.bin"]), $"after two refused copies the bucket lists {Py.Repr(listed)}, expected only the source");
        var missing = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, "dest/bare.bin"), "the call was expected to be refused but returned a response");
        Ensure(missing == ("NoSuchKey", "The specified key does not exist."), $"reading the refused destination answered {S3Fidelity.Repr(missing)}");

        // Legal neighbour: bucket/key matches the pattern and copies the bytes.
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "origin/data.bin", DestinationBucket = bucket, DestinationKey = "dest/ok.bin" });
        var body = await S3Fidelity.GetBytes(s3, bucket, "dest/ok.bin");
        Ensure(body.SequenceEqual(Payload), $"the copied object holds {Py.Repr(body)}, expected {Py.Repr(Payload)}");
        listed = await Keys(s3, bucket);
        Ensure(listed.SequenceEqual(["dest/ok.bin", "origin/data.bin"]), $"after the accepted copy the bucket lists {Py.Repr(listed)}");
    }

    /// <summary><c>s3.copy_object(Bucket=bucket, Key=key, CopySource=source)</c>, sent raw; the (code, message) it is refused with.</summary>
    private static async Task<(string? Code, string? Message)> CopyRaw(FidelityContext ctx, string bucket, string key, string source)
    {
        var (status, code, message) = await S3Fidelity.SendRaw(ctx, HttpMethod.Put, $"{bucket}/{key}", ("x-amz-copy-source", source));
        Ensure(status >= 300, $"the call was expected to be refused but returned HTTP {status}");
        return (code, message);
    }

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
}

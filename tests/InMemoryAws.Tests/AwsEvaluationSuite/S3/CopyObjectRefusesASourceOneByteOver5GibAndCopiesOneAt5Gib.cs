// Translated from behavioral/s3/check_copy_object_refuses_a_source_one_byte_over_5_gib_and_copies_one_at_5_gib.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-refuses-a-source-one-byte-over-5-gib-and-copies-one-at-5-gib</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectRefusesASourceOneByteOver5GibAndCopiesOneAt5Gib
{
    private const string Check = "copy-object-refuses-a-source-one-byte-over-5-gib-and-copies-one-at-5-gib";
    private const long Mib = 1024 * 1024;

    /// <summary>5 GiB, the largest source one CopyObject request copies.</summary>
    private const long CopyLimit = 5 * 1024 * Mib;

    private const int SeedBytes = (int)(5 * Mib);

    /// <summary>Bytes read back from each sampled range of the copy.</summary>
    private const int Probe = 64;

    /// <summary>
    /// CopyObject copies a source of exactly 5 GiB in one request, byte for byte, and refuses one
    /// a byte larger, writing nothing at the destination.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CopyObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-refuses-a-source-one-byte-over-5-gib-and-copies-one-at-5-gib")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.S3ObjectSize, "an object's bytes are one array, so the 5 GiB sources can't be assembled")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-cpylim-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "seed", InputStream = new MemoryStream(Enumerable.Repeat((byte)0x5a, SeedBytes).ToArray()) });

        var src = "seed";
        for (var step = 1; step <= 4; step++) // 5 MiB -> 20 -> 80 -> 320 -> 1280 MiB
        {
            var dst = $"grow-{step}";
            await Assemble(ctx, s3, bucket, src, dst);
            src = dst;
        }

        await Assemble(ctx, s3, bucket, src, "at-limit");
        await Assemble(ctx, s3, bucket, src, "over-limit", "!"u8.ToArray());
        var atLimit = (await s3.GetObjectMetadataAsync(bucket, "at-limit")).ContentLength;
        var overLimit = (await s3.GetObjectMetadataAsync(bucket, "over-limit")).ContentLength;
        Ensure(atLimit == CopyLimit && overLimit == CopyLimit + 1,
            $"assembled sources have sizes {{'at-limit': {atLimit}, 'over-limit': {overLimit}}}, expected {CopyLimit} and {CopyLimit + 1}");

        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "at-limit", DestinationBucket = bucket, DestinationKey = "copy-of-at-limit" });
        var copied = await s3.GetObjectMetadataAsync(bucket, "copy-of-at-limit");
        Ensure(copied.ContentLength == CopyLimit, $"the 5 GiB copy has ContentLength {copied.ContentLength}, expected {CopyLimit}");
        foreach (var (label, range) in new (string, ByteRange)[]
        {
            ($"bytes=0-{Probe - 1}", new ByteRange(0, Probe - 1)),
            ($"bytes={CopyLimit / 2}-{(CopyLimit / 2) + Probe - 1}", new ByteRange(CopyLimit / 2, (CopyLimit / 2) + Probe - 1)),
            ($"bytes=-{Probe}", new ByteRange($"bytes=-{Probe}")),
        })
        {
            using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = "copy-of-at-limit", ByteRange = range });
            var read = await S3Fidelity.ReadBody(response);
            Ensure(read.Length == Probe && read.All(b => b == 0x5a),
                $"range {label} of the 5 GiB copy read {read.Length} bytes, {read.Count(b => b == 0x5a)} of them the source's 0x5a");
        }

        var got = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "over-limit", DestinationBucket = bucket, DestinationKey = "copy-of-over-limit" }),
            "expected a refusal, but the call succeeded");
        Ensure(got == ("InvalidRequest", $"The specified copy source is larger than the maximum allowable size for a copy source: {CopyLimit}"),
            $"copying a {CopyLimit + 1}-byte source answered {S3Fidelity.Repr(got)}");
        var headError = await FidelityContext.CaptureError(() => s3.GetObjectMetadataAsync(bucket, "copy-of-over-limit"));
        var absent = headError is null ? "200" : S3Fidelity.HeadError(headError).Code;
        Ensure(absent == "404", $"HeadObject on the refused copy's key answered {Py.Repr(absent)}, expected 404");
        var source = (await s3.GetObjectMetadataAsync(bucket, "over-limit")).ContentLength;
        Ensure(source == CopyLimit + 1, $"the refused copy's source now has {source} bytes");
    }

    /// <summary><c>_assemble(s3, bucket, src, dst, tail)</c>: writes <paramref name="dst"/> as four server-side copies of <paramref name="src"/>, plus <paramref name="tail"/> as a last part.</summary>
    private static async Task Assemble(FidelityContext ctx, IAmazonS3 s3, string bucket, string src, string dst, byte[]? tail = null)
    {
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = dst })).UploadId;
        PartETag[] parts;
        using (ctx.Concurrently())
        {
            parts = await Task.WhenAll(Enumerable.Range(1, 4).Select(async n =>
            {
                var r = await s3.CopyPartAsync(new CopyPartRequest
                {
                    SourceBucket = bucket,
                    SourceKey = src,
                    DestinationBucket = bucket,
                    DestinationKey = dst,
                    UploadId = uploadId,
                    PartNumber = n,
                });
                return new PartETag { PartNumber = n, ETag = r.ETag };
            }));
        }

        var all = parts.ToList();
        if (tail is not null)
        {
            var r = await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = dst, UploadId = uploadId, PartNumber = 5, InputStream = new MemoryStream(tail) });
            all.Add(new PartETag { PartNumber = 5, ETag = r.ETag });
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = dst, UploadId = uploadId, PartETags = all });
    }
}

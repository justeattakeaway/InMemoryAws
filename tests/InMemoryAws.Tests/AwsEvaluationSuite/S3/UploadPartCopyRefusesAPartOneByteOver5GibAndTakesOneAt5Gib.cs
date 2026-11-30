// Translated from behavioral/s3/check_upload_part_copy_refuses_a_part_one_byte_over_5_gib_and_takes_one_at_5_gib.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-refuses-a-part-one-byte-over-5-gib-and-takes-one-at-5-gib</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyRefusesAPartOneByteOver5GibAndTakesOneAt5Gib
{
    private const string Check = "upload-part-copy-refuses-a-part-one-byte-over-5-gib-and-takes-one-at-5-gib";
    private const long Mib = 1024 * 1024;
    private const long PartLimit = 5 * 1024 * Mib; // 5 GiB, the largest part a multipart upload accepts
    private const int BaseBytes = (int)(5 * Mib);

    /// <summary>
    /// UploadPartCopy takes a copied part of exactly 5 GiB and refuses one a byte larger, by range
    /// or whole source, recording no such part: a part is at most 5 GiB however it is supplied.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/qfacts.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-refuses-a-part-one-byte-over-5-gib-and-takes-one-at-5-gib")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.S3ObjectSize, "an object's bytes are one array, so the 5 GiB + 1 byte source can't be assembled")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-partlim-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "base", InputStream = new MemoryStream(S3Fidelity.Repeat('\x3c', BaseBytes)) });
        var prev = "base";
        for (var level = 1; level < 5; level++) // 5 MiB -> 20 -> 80 -> 320 -> 1280 MiB
        {
            await Quadruple(ctx, s3, bucket, prev, $"level-{level}");
            prev = $"level-{level}";
        }

        await Quadruple(ctx, s3, bucket, prev, "big", "#"u8.ToArray());
        var big = (await s3.GetObjectMetadataAsync(bucket, "big")).ContentLength;
        Ensure(big == PartLimit + 1, $"the assembled source holds {Py.Repr(big)} bytes, not {PartLimit + 1}");

        const string target = "target";
        var uid = (await s3.InitiateMultipartUploadAsync(bucket, target)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, target, uid));

        await S3Fidelity.CopyPart(s3, bucket, target, uid, 1, "big", r =>
        {
            r.FirstByte = 0;
            r.LastByte = PartLimit - 1;
        });

        var expected = (
            "InvalidRequest",
            $"The specified copy source is larger than the maximum allowable size for a copy source: {PartLimit}");
        var ranged = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CopyPart(s3, bucket, target, uid, 2, "big", r =>
            {
                r.FirstByte = 0;
                r.LastByte = PartLimit;
            }),
            "the call was expected to be refused");
        Ensure(ranged == expected, $"a {PartLimit + 1}-byte ranged part copy answered {Py.Repr(ranged)}");
        var whole = await S3Fidelity.ErrorPair(() => S3Fidelity.CopyPart(s3, bucket, target, uid, 3, "big"), "the call was expected to be refused");
        Ensure(whole == expected, $"copying the whole {PartLimit + 1}-byte source answered {Py.Repr(whole)}");

        var listed = (await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = target, UploadId = uid })).Parts ?? [];
        var parts = listed.ToDictionary(p => p.PartNumber ?? 0, p => p.Size ?? 0);
        Ensure(
            parts.Count == 1 && parts.GetValueOrDefault(1) == PartLimit,
            $"ListParts shows {Py.Repr(parts)}; expected only part 1 of {PartLimit} bytes");
    }

    /// <summary><c>_quadruple</c>: completes <paramref name="dst"/> from four whole-object copies of <paramref name="src"/> and an optional small last part.</summary>
    private static async Task Quadruple(FidelityContext ctx, IAmazonS3 s3, string bucket, string src, string dst, byte[]? last = null)
    {
        var uid = (await s3.InitiateMultipartUploadAsync(bucket, dst)).UploadId;
        PartETag[] copied;
        using (ctx.Concurrently())
        {
            copied = await Task.WhenAll(Enumerable.Range(1, 4).Select(async n =>
                S3Fidelity.Part(n, (await S3Fidelity.CopyPart(s3, bucket, dst, uid, n, src)).ETag)));
        }

        var parts = copied.ToList();
        if (last is not null)
        {
            var output = await s3.UploadPartAsync(new UploadPartRequest { BucketName = bucket, Key = dst, UploadId = uid, PartNumber = 5, InputStream = new MemoryStream(last) });
            parts.Add(S3Fidelity.Part(5, output.ETag));
        }

        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = dst, UploadId = uid, PartETags = parts });
    }
}

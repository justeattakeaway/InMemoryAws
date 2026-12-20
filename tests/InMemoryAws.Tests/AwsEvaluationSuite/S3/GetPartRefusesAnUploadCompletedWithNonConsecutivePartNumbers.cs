// Translated from behavioral/s3/check_get_part_refuses_an_upload_completed_with_non_consecutive_part_numbers.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-part-refuses-an-upload-completed-with-non-consecutive-part-numbers</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetPartRefusesAnUploadCompletedWithNonConsecutivePartNumbers
{
    private static readonly byte[] Lead = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("leading part, padded to the multipart minimum ", 114000))); // just over 5 MiB
    private static readonly byte[] GappedTail = "closing bytes stored under part number three"u8.ToArray();
    private static readonly byte[] DenseTail = "closing bytes stored under part number two"u8.ToArray();

    private static readonly (string?, string?, int) GappedRefusal = (
        "UnsupportedOperation",
        "GetPart is not supported for this object because its multipart upload was completed with "
        + "non-consecutive part numbers. Use GetObject instead.",
        405);

    /// <summary>Upload <paramref name="parts"/> as (number, bytes) under one upload, complete it, return its upload id.</summary>
    private static async Task<string> Assemble(IAmazonS3 s3, string bucket, string key, (int Number, byte[] Data)[] parts)
    {
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        var listed = new List<PartETag>();
        foreach (var (number, data) in parts)
        {
            listed.Add(new PartETag(number, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, data)));
        }

        await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. listed]);
        return uploadId;
    }

    /// <summary>
    /// GetPart refuses every part of an upload completed with part numbers 1 and 3, while the object
    /// still reads whole and by its renumbered parts, and an upload completed as 1 and 2 serves its parts.
    /// </summary>
    [Test]
    [DisplayName("s3.get-part-refuses-an-upload-completed-with-non-consecutive-part-numbers")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-gpgap-");
        var gapped = await Assemble(s3, bucket, "gapped.bin", [(1, Lead), (3, GappedTail)]);
        var dense = await Assemble(s3, bucket, "dense.bin", [(1, Lead), (2, DenseTail)]);
        var (_, served) = await S3Fidelity.GetPart(s3, bucket, "dense.bin", dense, 2);
        Ensure(served.SequenceEqual(DenseTail), $"part 2 of the consecutive upload read back {Py.Repr(served[..Math.Min(60, served.Length)])}");
        foreach (var number in new[] { 1, 3 })
        {
            var got = await S3Fidelity.RefusalWithStatus(
                () => S3Fidelity.GetPart(s3, bucket, "gapped.bin", gapped, number),
                "GetPart served a part it should refuse");
            Ensure(got == GappedRefusal, $"GetPart of part {number} of the gapped upload answered {S3Fidelity.Repr(got)}");
        }

        var whole = await S3Fidelity.GetBytes(s3, bucket, "gapped.bin");
        var want = Convert.ToHexStringLower(SHA256.HashData([.. Lead, .. GappedTail]));
        Ensure(
            Convert.ToHexStringLower(SHA256.HashData(whole)) == want,
            $"the gapped object read back {whole.Length} bytes that differ from the two parts uploaded");
        using var second = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = "gapped.bin", PartNumber = 2 });
        var tail = await S3Fidelity.ReadBody(second);
        Ensure(
            tail.SequenceEqual(GappedTail) && second.PartsCount == 2,
            $"GetObject part 2 of the gapped object gave {Py.Repr(tail[..Math.Min(60, tail.Length)])} with PartsCount "
            + $"{Py.Repr(second.PartsCount)}, expected the part uploaded as 3 and a count of 2");
    }
}

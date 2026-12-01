// Translated from behavioral/s3/check_put_object_with_a_wrong_md5_checksum_rejected_and_the_stored_object_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-with-a-wrong-md5-checksum-rejected-and-the-stored-object-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectWithAWrongMd5ChecksumRejectedAndTheStoredObjectKept
{
    private static readonly byte[] First = "inventory snapshot A\nbolts=120\nnuts=340\nwashers=95\n"u8.ToArray();
    private static readonly byte[] Second = "inventory snapshot B\nbolts=118\nnuts=352\nwashers=101\n"u8.ToArray();

    /// <summary>
    /// A PutObject whose x-amz-checksum-md5 does not digest its body is refused with BadDigest, and
    /// the object already at that key keeps its bytes and checksum; the matching digest is accepted.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-with-a-wrong-md5-checksum-rejected-and-the-stored-object-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-md5bad-");
        const string key = "stock/current.txt";
        var firstMd5 = Md5B64(First);
        var secondMd5 = Md5B64(Second);

        Task<PutObjectResponse> Put(byte[] body, string md5) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(body),
            ChecksumMD5 = md5,
        });

        await Put(First, firstMd5);

        // The digest of the stored bytes, sent with different bytes: one thing broken.
        var error = await S3Fidelity.ExpectError(() => Put(Second, firstMd5), "the write was expected to be refused but succeeded");
        var got = (error.Code, error.Message, (int)error.StatusCode);
        (string?, string?, int) want = ("BadDigest", "The MD5 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"PutObject with a mismatched MD5 checksum answered {Py.Repr(got)}, expected {Py.Repr(want)}");

        var (keptBody, keptMd5) = await Read(s3, bucket, key);
        Ensure(
            keptBody.AsSpan().SequenceEqual(First) && keptMd5 == firstMd5,
            $"after the refused write the key holds {Py.Repr(keptBody)} with ChecksumMD5 {Py.Repr(keptMd5)}, expected the first snapshot and {Py.Repr(firstMd5)}");

        await Put(Second, secondMd5);
        var (nowBody, nowMd5) = await Read(s3, bucket, key);
        Ensure(
            nowBody.AsSpan().SequenceEqual(Second) && nowMd5 == secondMd5,
            $"the write with the matching digest left {Py.Repr(nowBody)} with ChecksumMD5 {Py.Repr(nowMd5)}, expected the second snapshot and {Py.Repr(secondMd5)}");
    }

    private static string Md5B64(byte[] data) => Convert.ToBase64String(S3Fidelity.Md5(data));

    /// <summary><c>s3.get_object(Bucket=bucket, Key=key, ChecksumMode="ENABLED")</c>: its body and ChecksumMD5.</summary>
    private static async Task<(byte[] Body, string? ChecksumMd5)> Read(IAmazonS3 s3, string bucket, string key)
    {
        using var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        return (await S3Fidelity.ReadBody(got), got.ChecksumMD5);
    }
}

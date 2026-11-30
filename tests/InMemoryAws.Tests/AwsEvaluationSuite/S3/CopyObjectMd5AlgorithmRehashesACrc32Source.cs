// Translated from behavioral/s3/check_copy_object_md5_algorithm_rehashes_a_crc32_source.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-md5-algorithm-rehashes-a-crc32-source</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectMd5AlgorithmRehashesACrc32Source
{
    private static readonly byte[] Report = Encoding.UTF8.GetBytes(string.Concat(
        Enumerable.Range(0, 220).Select(n => $"row {n:000},station-{n % 9},reading={n * 13 % 97}\n")));

    /// <summary>
    /// CopyObject with x-amz-checksum-algorithm MD5 stores the copy with an MD5 checksum S3 computes
    /// over the copied bytes in place of the source's CRC32, and the source keeps only its CRC32.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-md5-algorithm-rehashes-a-crc32-source")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-md5copy-");
        const string source = "raw/readings.csv";
        const string target = "curated/readings.csv";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = source, InputStream = new MemoryStream(Report), ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });

        var srcHead = await Head(s3, bucket, source);
        var crc32 = S3Fidelity.Crc32B64(Report);
        Ensure((srcHead.ChecksumCRC32, srcHead.ChecksumMD5) == (crc32, null),
            $"the source reports ChecksumCRC32 {Py.Repr(srcHead.ChecksumCRC32)} and ChecksumMD5 {Py.Repr(srcHead.ChecksumMD5)}; expected the CRC32 {Py.Repr(crc32)} of the written bytes and no MD5");

        var copied = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = source,
            DestinationBucket = bucket,
            DestinationKey = target,
            ChecksumAlgorithm = ChecksumAlgorithm.MD5,
        });
        var want = Convert.ToBase64String(S3Fidelity.Md5(Report));
        Ensure(copied.ChecksumMD5 == want, $"CopyObjectResult carries ChecksumMD5 {Py.Repr(copied.ChecksumMD5)}, expected {Py.Repr(want)}");
        var dstHead = await Head(s3, bucket, target);
        Ensure((dstHead.ChecksumMD5, dstHead.ChecksumCRC32, dstHead.ChecksumType?.Value) == (want, null, "FULL_OBJECT"),
            $"the copy reports ChecksumMD5 {Py.Repr(dstHead.ChecksumMD5)}, ChecksumCRC32 {Py.Repr(dstHead.ChecksumCRC32)}, type {Py.Repr(dstHead.ChecksumType?.Value)}; "
            + $"expected {Py.Repr(want)}, no CRC32 and 'FULL_OBJECT'");
        var body = await S3Fidelity.GetBytes(s3, bucket, target);
        Ensure(body.SequenceEqual(Report), $"the copy holds {body.Length} bytes that differ from the {Report.Length}-byte source");
        var after = await Head(s3, bucket, source);
        Ensure((after.ChecksumCRC32, after.ChecksumMD5) == (crc32, null),
            $"after the copy the source reports ChecksumCRC32 {Py.Repr(after.ChecksumCRC32)} and ChecksumMD5 {Py.Repr(after.ChecksumMD5)}; it must be unchanged");
    }

    private static Task<GetObjectMetadataResponse> Head(IAmazonS3 s3, string bucket, string key) =>
        s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
}

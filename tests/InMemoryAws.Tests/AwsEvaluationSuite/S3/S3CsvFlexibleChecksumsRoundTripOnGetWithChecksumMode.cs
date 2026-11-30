// Translated from behavioral/s3/check_s3_csv_flexible_checksums_round_trip_on_get_with_checksum_mode.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-flexible-checksums-round-trip-on-get-with-checksum-mode</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvFlexibleChecksumsRoundTripOnGetWithChecksumMode
{
    private const string Check = "s3-csv-flexible-checksums-round-trip-on-get-with-checksum-mode";

    /// <summary>
    /// CRC32 and SHA256 checksums supplied on PUT come back as FULL_OBJECT on GET with ChecksumMode
    /// and on GetObjectAttributes, which omits ObjectParts for a single-part object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-flexible-checksums-round-trip-on-get-with-checksum-mode")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ck-", tags: S3CsvEstate.CheckTag(Check));
        var csv = S3CsvEstate.Csv;
        var want = new (ChecksumAlgorithm Alg, string Field, string Value)[]
        {
            (ChecksumAlgorithm.CRC32, "ChecksumCRC32", S3Fidelity.Crc32B64(csv)),
            (ChecksumAlgorithm.SHA256, "ChecksumSHA256", Convert.ToBase64String(SHA256.HashData(csv))),
        };
        foreach (var (alg, field, value) in want)
        {
            var key = $"{alg.Value.ToLowerInvariant()}.csv";
            await S3CsvEstate.Seed(s3, bucket, key: key, configure: r => r.ChecksumAlgorithm = alg);
            using var resp = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
            Ensure((await S3Fidelity.ReadBody(resp)).AsSpan().SequenceEqual(csv), $"{key} must read back the seed");
            var got = (S3Fidelity.ChecksumMembers(resp).GetValueOrDefault(field), resp.ChecksumType?.Value);
            Ensure(
                got == (value, "FULL_OBJECT"),
                $"GET with ChecksumMode must return {field}={value} FULL_OBJECT; got {Py.Repr(got.Item1)}, {Py.Repr(got.Item2)}");
            var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
            {
                BucketName = bucket,
                Key = key,
                ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectSize, ObjectAttributes.ObjectParts],
            });
            var attrsValue = field == "ChecksumCRC32" ? attrs.Checksum?.ChecksumCRC32 : attrs.Checksum?.ChecksumSHA256;
            Ensure(
                attrsValue == value && attrs.ObjectSize == csv.Length,
                $"GetObjectAttributes must report {field} and the size; got {Py.Repr(attrsValue)}, {Py.Repr(attrs.ObjectSize)}");
            Ensure(attrs.ObjectParts is null, $"a single-part object must not report ObjectParts; got {Py.Repr(attrs.ObjectParts?.TotalPartsCount)}");
        }
    }
}

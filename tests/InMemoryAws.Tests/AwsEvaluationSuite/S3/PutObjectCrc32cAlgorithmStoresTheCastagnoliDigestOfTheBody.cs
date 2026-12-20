// Translated from behavioral/s3/check_put_object_crc32c_algorithm_stores_the_castagnoli_digest_of_the_body.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-crc32c-algorithm-stores-the-castagnoli-digest-of-the-body</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectCrc32cAlgorithmStoresTheCastagnoliDigestOfTheBody
{
    private const string Check = "put-object-crc32c-algorithm-stores-the-castagnoli-digest-of-the-body";

    /// <summary>
    /// PutObject with ChecksumAlgorithm CRC32C stores the CRC-32C of the body as a full-object
    /// checksum, served by HeadObject, GetObject and GetObjectAttributes, and only when asked for.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-crc32c-algorithm-stores-the-castagnoli-digest-of-the-body")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-putc32c-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "telemetry/turbine-9/2026-week-49.csv";
        var body = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(0, 300).Select(i => $"{i:D4},rpm={1400 + (7 * i)},temp={60 + (i % 9)}\n")));
        var expected = S3Fidelity.Crc32CB64(body);
        var crc32 = S3Fidelity.Crc32B64(body);
        Ensure(expected != crc32, $"the body's CRC-32C equals its CRC-32 {Py.Repr(crc32)}; choose other bytes");

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), ChecksumAlgorithm = ChecksumAlgorithm.CRC32C });
        Ensure(put.ChecksumCRC32C == expected, $"PutObject answered ChecksumCRC32C={Py.Repr(put.ChecksumCRC32C)}, the body's CRC-32C is {Py.Repr(expected)}");
        Ensure(put.ChecksumType?.Value == "FULL_OBJECT", $"PutObject answered ChecksumType={Py.Repr(put.ChecksumType?.Value)}, expected 'FULL_OBJECT'");

        // botocore's Checksum* members are the x-amz-checksum-* headers, read off the wire here.
        var (_, plainHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, key));
        var unasked = ChecksumHeaders(plainHeaders);
        Ensure(unasked.Count == 0, $"HeadObject without ChecksumMode returned {Py.Repr(unasked)}");
        var (head, headHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }));
        var seen = (head.ChecksumCRC32C, head.ChecksumType?.Value, head.ContentLength);
        Ensure(
            seen == (expected, "FULL_OBJECT", body.Length),
            $"HeadObject with ChecksumMode answered {Py.Repr(seen)}, want {Py.Repr((expected, "FULL_OBJECT", body.Length))}");
        var others = ChecksumHeaders(headHeaders).Where(h => h is not ("x-amz-checksum-crc32c" or "x-amz-checksum-type")).ToList();
        Ensure(others.Count == 0, $"HeadObject reported checksums of other algorithms: {Py.Repr(others)}");

        // unasking: response_checksum_validation="when_required", so GetObject goes without x-amz-checksum-mode.
        var unasking = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is GetObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-mode", null);
            }
        });
        var (bare, bareHeaders) = await S3Fidelity.WithHeaders(unasking, () => unasking.GetObjectAsync(bucket, key));
        using (bare)
        {
            var bareBody = await S3Fidelity.ReadBody(bare);
            Ensure(bareBody.AsSpan().SequenceEqual(body), $"GetObject returned {bareBody.Length} bytes that differ from the {body.Length} written");
        }

        var bareSums = ChecksumHeaders(bareHeaders);
        Ensure(bareSums.Count == 0, $"GetObject without ChecksumMode returned {Py.Repr(bareSums)}, want []");

        var sized = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest { BucketName = bucket, Key = key, ObjectAttributes = [ObjectAttributes.ObjectSize] });
        Ensure(sized.ObjectSize == body.Length, $"GetObjectAttributes answered ObjectSize={Py.Repr(sized.ObjectSize)}, want {body.Length}");
        Ensure(sized.Checksum is null, $"GetObjectAttributes for ObjectSize alone returned a Checksum, want []");

        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var data = await S3Fidelity.ReadBody(got);
            Ensure(data.AsSpan().SequenceEqual(body), $"GetObject returned {data.Length} bytes that differ from the {body.Length} written");
            Ensure(got.ChecksumCRC32C == expected, $"GetObject answered ChecksumCRC32C={Py.Repr(got.ChecksumCRC32C)}, want {Py.Repr(expected)}");
        }

        var attrs = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = key,
            ObjectAttributes = [ObjectAttributes.Checksum, ObjectAttributes.ObjectSize],
        });
        var summary = (attrs.Checksum?.ChecksumCRC32C, attrs.Checksum?.ChecksumType?.Value, attrs.ObjectSize);
        Ensure(
            summary == (expected, "FULL_OBJECT", body.Length),
            $"GetObjectAttributes answered {Py.Repr(summary)}, want {Py.Repr((expected, "FULL_OBJECT", body.Length))}");
    }

    /// <summary>The <c>x-amz-checksum-*</c> response headers, sorted (botocore's <c>Checksum*</c> members).</summary>
    private static List<string> ChecksumHeaders(Dictionary<string, string> headers) =>
        [.. headers.Keys.Where(k => k.StartsWith("x-amz-checksum-", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
}

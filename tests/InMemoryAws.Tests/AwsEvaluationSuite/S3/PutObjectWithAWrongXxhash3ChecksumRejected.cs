// Translated from behavioral/s3/check_put_object_with_a_wrong_xxhash3_checksum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.IO.Hashing;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-with-a-wrong-xxhash3-checksum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectWithAWrongXxhash3ChecksumRejected
{
    private const string Check = "put-object-with-a-wrong-xxhash3-checksum-rejected";

    private static readonly byte[] Body = Encoding.ASCII.GetBytes(
        "sensor=7;readings=" + string.Join(",", Enumerable.Range(0, 300).Select(n => (n * n).ToString(System.Globalization.CultureInfo.InvariantCulture))));

    private static readonly byte[] Other = [.. Body[..^1], (byte)'9'];

    /// <summary>
    /// PutObject carrying an XXHASH3 value that is not the digest of its body is refused BadDigest
    /// and stores nothing; the same body with its true XXHASH3 is stored and reported with it.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-with-a-wrong-xxhash3-checksum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-xxh3-");

        var right = Xxh3(Body);
        var wrong = Xxh3(Other);
        Ensure(right != wrong, "the two bodies must have distinct XXHASH3 digests");

        Task<PutObjectResponse> Put(string key, string checksum) => s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = key,
            InputStream = new MemoryStream(Body),
            ChecksumXXHASH3 = checksum,
        });

        const string controlKey = "control/readings.txt";
        var control = await Put(controlKey, right);
        Ensure(control.ChecksumXXHASH3 == right, $"the control PutObject echoed {Py.Repr(control.ChecksumXXHASH3)}, expected {Py.Repr(right)}");

        const string key = "refused/readings.txt";
        var got = await S3Fidelity.ErrorPair(() => Put(key, wrong), "the call was expected to be refused but succeeded");
        (string?, string?) want = ("BadDigest", "The XXHASH3 you specified did not match the calculated checksum.");
        Ensure(got == want, $"a mismatched XXHASH3 was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var absent = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(bucket, key), "the call was expected to be refused but succeeded");
        Ensure(absent == ("404", "Not Found"), $"HeadObject after the refused put answered {S3Fidelity.Repr(absent)}");

        var stored = await Put(key, right);
        Ensure(stored.ChecksumXXHASH3 == right, $"the corrected PutObject echoed {Py.Repr(stored.ChecksumXXHASH3)}, expected {Py.Repr(right)}");
        using var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        var data = await S3Fidelity.ReadBody(read);
        Ensure(data.AsSpan().SequenceEqual(Body), $"GetObject returned {data.Length} bytes that differ from the body sent");
        Ensure(read.ChecksumXXHASH3 == right, $"GetObject returned ChecksumXXHASH3 {Py.Repr(read.ChecksumXXHASH3)}, expected {Py.Repr(right)}");
    }

    /// <summary><c>base64(XXHash.compute_xxhash3_64(data))</c>: the big-endian XXH3-64 digest.</summary>
    private static string Xxh3(byte[] data) => Convert.ToBase64String(XxHash3.Hash(data));
}

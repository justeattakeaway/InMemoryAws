// Translated from behavioral/s3/check_rename_object_key_over_1024_utf8_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.rename-object-key-over-1024-utf8-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RenameObjectKeyOver1024Utf8BytesRejected
{
    private const string Prefix = "nested/";

    /// <summary>"é" is two bytes in UTF-8: the limit counts bytes of the whole key, prefix included.</summary>
    private static readonly string AtLimit = Prefix + new string('é', 508) + "x";

    private static readonly string OverLimit = Prefix + new string('é', 509);

    /// <summary>
    /// RenameObject in a directory bucket accepts a new key of exactly 1,024 UTF-8 bytes, prefix
    /// included, and refuses one of 1,025 bytes, leaving the source object where it was.
    /// </summary>
    [Test]
    [DisplayName("s3.rename-object-key-over-1024-utf8-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-rnk-");

        var body = "rename-length-bound"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "first.txt", InputStream = new MemoryStream(body) });
        await s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = AtLimit, RenameSource = "first.txt" });
        var landed = await S3Fidelity.GetBytes(s3, bucket, AtLimit);
        Ensure(landed.SequenceEqual(body), $"the 1,024-byte key holds {Py.Repr(landed)}, expected {Py.Repr(body)}");
        var keys = await Keys(s3, bucket);
        Ensure(
            keys.SetEquals([AtLimit]),
            $"after the rename the bucket lists {keys.Count} key(s) of byte lengths {Py.Repr(ByteLengths(keys))}; expected only the 1,024-byte key");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "second.txt", InputStream = new MemoryStream(body) });
        var got = await S3Fidelity.ErrorPair(
            () => s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = OverLimit, RenameSource = "second.txt" }),
            "the call was expected to be refused but succeeded");
        Ensure(got == ("KeyTooLongError", "Your key is too long"), $"RenameObject to a 1,025-byte key answered {S3Fidelity.Repr(got)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, "second.txt");
        Ensure(kept.SequenceEqual(body), $"the source of the refused rename now holds {Py.Repr(kept)}, expected {Py.Repr(body)}");
        keys = await Keys(s3, bucket);
        Ensure(
            keys.SetEquals([AtLimit, "second.txt"]),
            $"after the refused rename the bucket lists key byte lengths {Py.Repr(ByteLengths(keys))}; expected 1,024 and the 10-byte source");
    }

    private static async Task<HashSet<string>> Keys(IAmazonS3 s3, string bucket) =>
        new(await S3CoreFidelity.ListAllKeys(s3, bucket), StringComparer.Ordinal);

    private static List<int> ByteLengths(IEnumerable<string> keys) => [.. keys.Select(Encoding.UTF8.GetByteCount).Order()];
}

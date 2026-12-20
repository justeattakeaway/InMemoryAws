// Translated from behavioral/s3/check_copy_object_to_a_destination_key_over_1024_bytes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-to-a-destination-key-over-1024-bytes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectToADestinationKeyOver1024BytesRejected
{
    private const int MaxKey = 1024;

    /// <summary>
    /// CopyObject writes a copy under a destination key of exactly 1024 bytes, but a 1025-byte
    /// destination key is KeyTooLongError and nothing new appears beside the untouched source.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-to-a-destination-key-over-1024-bytes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cpkey-");

        const string source = "src/report.csv";
        var content = "id,total\n1,40\n2,58\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = source, InputStream = new MemoryStream(content) });

        var destOk = "d/" + new string('x', MaxKey - 2);
        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = source, DestinationBucket = bucket, DestinationKey = destOk });
        var copied = await S3Fidelity.GetBytes(s3, bucket, destOk);
        Ensure(copied.SequenceEqual(content), $"the 1024-byte destination holds {Py.Repr(copied)}, not the source bytes");

        var destLong = "d/" + new string('x', MaxKey - 1);
        var got = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = source, DestinationBucket = bucket, DestinationKey = destLong }),
            "the copy should have been refused but returned a response");
        Ensure(
            got == ("KeyTooLongError", "Your key is too long"),
            $"a 1025-byte destination key drew {S3Fidelity.Repr(got)}, expected KeyTooLongError 'Your key is too long'");

        var present = await S3Fidelity.SortedKeys(s3, bucket);
        List<string> expected = [.. new[] { source, destOk }.Order(StringComparer.Ordinal)];
        Ensure(
            present.SequenceEqual(expected),
            $"bucket keys after the refusal have lengths {Py.Repr(present.Select(k => k.Length).ToList())}, expected the source and the 1024-byte copy only");
        var kept = await S3Fidelity.GetBytes(s3, bucket, source);
        Ensure(kept.SequenceEqual(content), $"the source changed to {Py.Repr(kept)} after the refused copy");
    }
}

// Translated from behavioral/s3/check_delete_objects_crc32c_mismatch_rejected_and_deletes_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Buffers.Binary;
using Amazon.Runtime.Internal;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-crc32c-mismatch-rejected-and-deletes-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsCrc32cMismatchRejectedAndDeletesNothing
{
    private const string Check = "delete-objects-crc32c-mismatch-rejected-and-deletes-nothing";
    private const string Header = "x-amz-checksum-crc32c";

    /// <summary>
    /// DeleteObjects sent with ChecksumAlgorithm CRC32C deletes the listed keys; the same request
    /// whose CRC32C does not match its body is refused with BadDigest and deletes none of them.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-crc32c-mismatch-rejected-and-deletes-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // s3.meta.events.register("before-sign.s3.DeleteObjects", _flip_crc32c) while `flip` is on.
        var flip = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (flip && S3Fidelity.IsDeleteObjects(request))
            {
                FlipCrc32c(request);
            }
        });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-delc32c-");
        foreach (var key in new[] { "spool/a.txt", "spool/b.txt", "spool/c.txt", "keep/d.txt" })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"contents of {key}" });
        }

        var control = await S3Fidelity.DeleteKeys(s3, bucket, ["spool/a.txt"], ChecksumAlgorithm.CRC32C);
        var removed = (control.DeletedObjects ?? []).Select(d => d.Key).ToList();
        Ensure(removed.SequenceEqual(["spool/a.txt"]) && (control.DeleteErrors ?? []).Count == 0,
            $"control DeleteObjects returned Deleted={Py.Repr(removed)} Errors={S3Fidelity.DeleteErrorsRepr(control)}");
        var keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(["keep/d.txt", "spool/b.txt", "spool/c.txt"]), $"after the control delete the bucket holds {Py.Repr(keys)}");

        string[] batch = ["spool/b.txt", "spool/c.txt"];
        flip = true;
        (string? Code, string? Message) refused;
        try
        {
            refused = await S3Fidelity.ErrorPair(() => s3.DeleteObjectsAsync(Request(bucket, batch)), "expected the call to be refused, but it returned a response");
        }
        finally
        {
            flip = false;
        }

        var (code, message) = refused;
        Ensure(code == "BadDigest", $"DeleteObjects with a wrong CRC32C answered code {Py.Repr(code)}, expected BadDigest");
        const string want = "The CRC32C you specified did not match the calculated checksum.";
        Ensure(message == want, $"DeleteObjects with a wrong CRC32C answered message {Py.Repr(message)}, expected {Py.Repr(want)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(["keep/d.txt", "spool/b.txt", "spool/c.txt"]), $"the refused DeleteObjects removed keys: the bucket now holds {Py.Repr(keys)}");

        var retried = await S3Fidelity.DeleteKeys(s3, bucket, batch, ChecksumAlgorithm.CRC32C);
        var gone = S3Fidelity.DeletedKeys(retried);
        Ensure(gone.SequenceEqual(batch) && (retried.DeleteErrors ?? []).Count == 0,
            $"the intact DeleteObjects returned Deleted={Py.Repr(gone)} Errors={S3Fidelity.DeleteErrorsRepr(retried)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual(["keep/d.txt"]), $"after the intact delete the bucket holds {Py.Repr(keys)}, expected only keep/d.txt");
    }

    /// <summary><c>_flip_crc32c</c>: replaces the request's CRC32C with its bitwise complement, which never matches the body.</summary>
    private static void FlipCrc32c(IRequest request)
    {
        var sent = S3Fidelity.RequestHeader(request, Header) ?? throw Fail($"the request carried no {Header} header to corrupt");
        var value = BinaryPrimitives.ReadUInt32BigEndian(Convert.FromBase64String(sent)) ^ 0xFFFFFFFFu;
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        S3Fidelity.SetRequestHeader(request, Header, Convert.ToBase64String(bytes));
    }

    private static DeleteObjectsRequest Request(string bucket, IEnumerable<string> keys) => new()
    {
        BucketName = bucket,
        ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
        Objects = [.. keys.Select(k => new KeyVersion { Key = k })],
        Quiet = false,
    };

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
}

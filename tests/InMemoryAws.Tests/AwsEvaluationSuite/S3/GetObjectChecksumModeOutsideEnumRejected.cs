// Translated from behavioral/s3/check_get_object_checksum_mode_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-checksum-mode-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectChecksumModeOutsideEnumRejected
{
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("ledger line 0001: opening balance 42.00\n", 64)));
    private const string BogusMode = "DISABLED";

    /// <summary>
    /// GetObject refuses a ChecksumMode other than ENABLED, while ENABLED returns the stored SHA-256.
    ///
    /// A reader that silently ignores a misspelt mode would believe checksums were never stored.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-checksum-mode-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ckmode-");

        const string key = "statements/ledger.txt";
        var digest = Convert.ToBase64String(SHA256.HashData(Payload));
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Payload), ChecksumSHA256 = digest });
        Ensure(put.ChecksumSHA256 == digest, $"PutObject echoed ChecksumSHA256 {Py.Repr(put.ChecksumSHA256)}, expected {Py.Repr(digest)}");

        // Positive control: the legal mode returns the checksum computed over the uploaded bytes.
        using (var enabled = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED }))
        {
            var body = await S3Fidelity.ReadBody(enabled);
            Ensure(body.SequenceEqual(Payload), $"GetObject returned {body.Length} bytes, expected {Payload.Length}");
            Ensure(enabled.ChecksumSHA256 == digest, $"ChecksumMode=ENABLED returned ChecksumSHA256 {Py.Repr(enabled.ChecksumSHA256)}, expected {Py.Repr(digest)}");
        }

        // The .NET SDK sends x-amz-checksum-mode only for ENABLED, where boto3 sends the mode as given,
        // so the header is written onto the request before it is signed.
        var bogus = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is GetObjectRequest)
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-mode", BogusMode);
            }
        });
        var fault = await S3Fidelity.Error(
            () => bogus.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }),
            "the request was expected to be refused but returned a body");
        var got = (fault.Code, fault.Message);
        var want = ("InvalidRequest", "Value for x-amz-checksum-mode header is invalid.");
        Ensure(got == want, $"ChecksumMode {Py.Repr(BogusMode)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        // The refusal leaves the object readable, and the legal mode still yields the same checksum.
        var again = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
        Ensure(again.ChecksumSHA256 == digest, $"after the refusal HeadObject reported ChecksumSHA256 {Py.Repr(again.ChecksumSHA256)}, expected {Py.Repr(digest)}");
        Ensure(again.ContentLength == Payload.Length, $"after the refusal the object is {Py.Repr(again.ContentLength)} bytes, expected {Payload.Length}");
    }
}

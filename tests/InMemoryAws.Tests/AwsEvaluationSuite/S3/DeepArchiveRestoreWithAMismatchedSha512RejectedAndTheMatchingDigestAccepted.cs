// Translated from behavioral/s3/check_deep_archive_restore_with_a_mismatched_sha512_rejected_and_the_matching_digest_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.deep-archive-restore-with-a-mismatched-sha512-rejected-and-the-matching-digest-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeepArchiveRestoreWithAMismatchedSha512RejectedAndTheMatchingDigestAccepted
{
    private const string Check = "deep-archive-restore-with-a-mismatched-sha512-rejected-and-the-matching-digest-accepted";
    private const string Object = "vault/deep-copy.dat";

    /// <summary>
    /// The body boto3 serializes for <c>RestoreRequest={"Days": 2, "GlacierJobParameters": {"Tier": "Standard"}}</c>.
    /// </summary>
    private static readonly byte[] RestoreBody = System.Text.Encoding.UTF8.GetBytes(
        "<RestoreRequest xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Days>2</Days><GlacierJobParameters><Tier>Standard</Tier></GlacierJobParameters></RestoreRequest>");

    /// <summary>
    /// RestoreObject on a DEEP_ARCHIVE object with a SHA-512 not of its body is refused with
    /// BadDigest and starts nothing; the matching SHA-512 is accepted and the object keeps its class.
    /// </summary>
    [Test]
    [DisplayName("s3.deep-archive-restore-with-a-mismatched-sha512-rejected-and-the-matching-digest-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-da-sha512-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var body = Enumerable.Repeat("deep archive payload\n"u8.ToArray(), 16).SelectMany(b => b).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Object, InputStream = new MemoryStream(body), StorageClass = S3StorageClass.DeepArchive });

        // A SHA-512 of the body with its XML whitespace stripped: right length, wrong bytes.
        var (status, code, message) = await AskRestore(ctx, bucket, b => Sha512B64([.. b.Where(c => c != (byte)' ')]));
        Ensure(status >= 300, $"the request should have been refused; it returned HTTP {status}");
        Ensure(
            (code, message) == ("BadDigest", "The SHA512 you specified did not match the calculated checksum."),
            $"a SHA-512 over other bytes gave ({Py.Repr(code)}, {Py.Repr(message)})");
        Ensure(status == 400, $"BadDigest came back with HTTP {status}, expected 400");
        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, Object);
        Ensure(head.StorageClass?.Value == "DEEP_ARCHIVE", $"storage class is {Py.Repr(head.StorageClass?.Value)}");
        Ensure(restore is null, $"the refused restore left Restore={Py.Repr(restore)} on the object");

        var (firstStatus, _, _) = await AskRestore(ctx, bucket, Sha512B64);
        Ensure(firstStatus == 202, $"the matching SHA-512 restore returned HTTP {firstStatus}");

        var end = FidelityTime.StartNew();
        GetObjectMetadataResponse after;
        string? afterRestore;
        while (true)
        {
            (after, afterRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Object);
            if (afterRestore is not null || end.Elapsed.TotalSeconds > 60)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        // The marker reads ongoing-request="true" while running and "false" with an expiry once done.
        Ensure(
            (afterRestore ?? "").StartsWith("ongoing-request=\"", StringComparison.Ordinal),
            $"HeadObject shows Restore={Py.Repr(afterRestore)} after the accepted restore");
        Ensure(
            after.StorageClass?.Value == "DEEP_ARCHIVE",
            $"a restore makes a temporary copy; the object itself reports {Py.Repr(after.StorageClass?.Value)}");
    }

    private static string Sha512B64(byte[] blob) => Convert.ToBase64String(SHA512.HashData(blob));

    /// <summary>
    /// <c>_ask_restore(s3, bucket, sign_body)</c>: a Standard-tier, 2-day RestoreObject sent with
    /// <c>ChecksumAlgorithm="SHA512"</c> whose <c>x-amz-checksum-sha512</c> is
    /// <paramref name="signBody"/> of its body. The .NET SDK can't rewrite that header, so the request
    /// boto3 sends goes out raw, SigV4-signed. Returns the status and, for a refusal, its code and message.
    /// </summary>
    private static async Task<(int Status, string? Code, string? Message)> AskRestore(FidelityContext ctx, string bucket, Func<byte[], string> signBody)
    {
        var (url, host, path) = S3Fidelity.PathStyleTarget(ctx.Region, bucket, Object);
        var extra = new Dictionary<string, string>
        {
            ["content-type"] = "application/xml",
            ["x-amz-sdk-checksum-algorithm"] = "SHA512",
            ["x-amz-checksum-sha512"] = signBody(RestoreBody),
        };
        var headers = S3Fidelity.SignHeaders(ctx.Region, "POST", host, path, RestoreBody, FidelityTime.UtcNow.UtcDateTime, extra, canonicalQuery: "restore=");
        var (status, _, response) = await S3Fidelity.Send(ctx, "POST", url + "?restore", headers, RestoreBody);
        if (status < 300 || response.Length == 0)
        {
            return (status, null, null);
        }

        var error = XElement.Parse(System.Text.Encoding.UTF8.GetString(response));
        return (status, error.Element("Code")?.Value, error.Element("Message")?.Value);
    }
}

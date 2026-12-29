// Translated from behavioral/s3/check_restore_object_without_an_integrity_header_is_accepted.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-without-an-integrity-header-is-accepted</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectWithoutAnIntegrityHeaderIsAccepted
{
    private const string Check = "restore-object-without-an-integrity-header-is-accepted";

    /// <summary>
    /// RestoreObject on an archived object is accepted with no Content-MD5 and no checksum header
    /// and starts the restore, while a Content-MD5 of other bytes is refused and starts none.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_RestoreObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-without-an-integrity-header-is-accepted")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        string? stampedMd5 = null;
        List<string>? sentIntegrity = null;

        // The recorder is the check's before-send hook; the stamper runs before the request is signed.
        var bare = ctx.S3ClientBeforeSend(
            request =>
            {
                sentIntegrity = IntegrityHeaders(request);
                return Task.CompletedTask;
            },
            RequestChecksumCalculation.WHEN_REQUIRED);
        bare.BeforeRequestEvent += (_, e) =>
        {
            if (stampedMd5 is not null && e is WebServiceRequestEventArgs request)
            {
                request.Headers["Content-MD5"] = stampedMd5;
            }
        };

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rstbare-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "cold/ledger-2019.csv";
        await S3Fidelity.PutArchived(s3, bucket, key, "year,total\n2019,4410\n"u8.ToArray());
        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        Ensure(head.StorageClass?.Value == "GLACIER", $"StorageClass is {Py.Repr(head.StorageClass?.Value)}");
        Ensure(restore is null, $"a new archived object already reports {Py.Repr(restore)}");

        stampedMd5 = Convert.ToBase64String(S3Fidelity.Md5("some other request body"u8.ToArray()));
        var refused = await S3Fidelity.ErrorPair(() => S3Fidelity.RestoreStatus(bare, bucket, key, 1, "Bulk"), "the request was expected to be refused, but succeeded");
        Ensure(sentIntegrity is ["content-md5"], $"the refused request sent {Py.Repr(sentIntegrity)}");
        Ensure(refused.Code == "BadDigest", $"a wrong Content-MD5 answered {S3Fidelity.Repr(refused)}");
        Ensure(
            refused.Message == "The Content-MD5 you specified did not match what we received.",
            $"the BadDigest refusal carried message {Py.Repr(refused.Message)}");
        var still = await S3Fidelity.RestoreHeader(s3, bucket, key);
        Ensure(still is null, $"the refused restore started one: {Py.Repr(still)}");

        stampedMd5 = null;
        var status = await S3Fidelity.RestoreStatus(bare, bucket, key, 1, "Bulk");
        Ensure(sentIntegrity is [], $"the bare request carried {Py.Repr(sentIntegrity)}");
        Ensure(status == 202, $"RestoreObject with no integrity header answered HTTP {status}");

        // A restore in progress or already finished both prove it started; its duration is not graded.
        var started = await S3Fidelity.RestoreHeader(s3, bucket, key) ?? string.Empty;
        Ensure(
            started.StartsWith("ongoing-request=\"true\"", StringComparison.Ordinal) || started.StartsWith("ongoing-request=\"false\"", StringComparison.Ordinal),
            $"after the accepted Bulk restore HeadObject reports Restore={Py.Repr(started)}");
    }

    /// <summary>The names of the sent headers that carry a digest of the request body.</summary>
    private static List<string> IntegrityHeaders(HttpRequestMessage request) =>
        [.. request.Headers.Concat(request.Content?.Headers.AsEnumerable() ?? [])
            .Select(h => h.Key.ToLowerInvariant())
            .Where(n => n is "content-md5" or "x-amz-sdk-checksum-algorithm" || n.StartsWith("x-amz-checksum-", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
}

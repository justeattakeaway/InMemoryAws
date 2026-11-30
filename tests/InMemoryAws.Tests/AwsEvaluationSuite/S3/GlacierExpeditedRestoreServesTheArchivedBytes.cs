// Translated from behavioral/s3/check_glacier_expedited_restore_serves_the_archived_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.glacier-expedited-restore-serves-the-archived-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class GlacierExpeditedRestoreServesTheArchivedBytes
{
    private const string Check = "glacier-expedited-restore-serves-the-archived-bytes";
    private const string Key = "vault/ledger.txt";

    /// <summary>
    /// An Expedited restore is accepted for a GLACIER object and makes its exact bytes readable,
    /// while the object keeps its archive storage class and GetObject was refused before the restore.
    /// </summary>
    [Test]
    [DisplayName("s3.glacier-expedited-restore-serves-the-archived-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most time_left() - 30 s, about 30 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-gxr-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var body = Enumerable.Repeat(System.Text.Encoding.UTF8.GetBytes($"ledger for {bucket}\n"), 8).SelectMany(b => b).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(body), StorageClass = S3StorageClass.Glacier });

        var (archived, archivedRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(archived.StorageClass?.Value == "GLACIER", $"a GLACIER put reads back StorageClass {Py.Repr(archived.StorageClass?.Value)}");
        Ensure(archivedRestore is null, $"an object never restored carries Restore {Py.Repr(archivedRestore)}");
        var before = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), "the call was expected to be refused but succeeded");
        Ensure(
            before == ("InvalidObjectState", "The operation is not valid for the object's storage class"),
            $"GetObject on an unrestored GLACIER object answered {S3Fidelity.Repr(before)}");

        var started = await s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = Key, Days = 1, RetrievalTier = GlacierJobTier.Expedited });
        var status = (int)started.HttpStatusCode;
        Ensure(status == 202, $"an Expedited restore of a GLACIER object answered HTTP {status}, not 202");

        var (restored, restoreHeader) = await AwaitRestored(ctx, s3, bucket, Key);
        Ensure(restoreHeader!.Contains("expiry-date=", StringComparison.Ordinal), $"a finished restore names no expiry date: {Py.Repr(restoreHeader)}");
        Ensure(
            restored.StorageClass?.Value == "GLACIER",
            $"the restored object reports StorageClass {Py.Repr(restored.StorageClass?.Value)}; a restore makes a temporary copy and leaves the object in GLACIER");

        using var got = await s3.GetObjectAsync(bucket, Key);
        var served = await S3Fidelity.ReadBody(got);
        Ensure(
            SHA256.HashData(served).SequenceEqual(SHA256.HashData(body)),
            $"the restored object served {served.Length} bytes that differ from the {body.Length} archived");
        Ensure(got.ContentLength == body.Length, $"GetObject ContentLength {Py.Repr(got.ContentLength)}, expected {body.Length}");
    }

    /// <summary><c>_wait_cap(ctx, cap_s)</c>: the cap, held under the runner's remaining budget, never below 5 s.</summary>
    private static double WaitCap(FidelityContext ctx, double capS) => Math.Max(5.0, Math.Min(capS, ctx.TimeLeftSeconds - 30.0));

    /// <summary><c>_await_restored(ctx, s3, bucket, key)</c>: HeadObject once the restore reports <c>ongoing-request="false"</c>.</summary>
    private static async Task<(GetObjectMetadataResponse Head, string? Restore)> AwaitRestored(FidelityContext ctx, AmazonS3Client s3, string bucket, string key)
    {
        var limit = WaitCap(ctx, 600.0);
        var start = FidelityTime.StartNew();
        var head = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        while (!(head.Restore ?? "").Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
        {
            Ensure(
                start.Elapsed.TotalSeconds <= limit,
                $"the Expedited restore had not finished after {limit:F0}s; last Restore header {Py.Repr(head.Restore)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
            head = await S3Fidelity.HeadWithRestore(s3, bucket, key);
        }

        return head;
    }
}

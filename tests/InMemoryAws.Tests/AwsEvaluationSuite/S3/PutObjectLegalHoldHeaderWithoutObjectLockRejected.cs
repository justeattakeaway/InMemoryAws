// Translated from behavioral/s3/check_put_object_legal_hold_header_without_object_lock_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-legal-hold-header-without-object-lock-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectLegalHoldHeaderWithoutObjectLockRejected
{
    private static readonly (string?, string?) MissingLock = ("InvalidRequest", "Bucket is missing ObjectLockConfiguration");

    /// <summary>
    /// A PutObject carrying a legal-hold header is refused on a bucket without Object Lock and
    /// writes no version; the same upload without the header is stored there, and with the header
    /// on an Object Lock bucket it is stored with the hold ON.
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-legal-hold-header-without-object-lock-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = await S3Fidelity.CreateBucket(ctx, "sim2real-lhhdr-");
        await S3Fidelity.PutVersioning(s3, plain, "Enabled");

        const string key = "ledger/entries.csv";
        var body = Encoding.UTF8.GetBytes("account,amount\nA-1,42\n");
        var got = await S3Fidelity.ClientError(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = plain, Key = key, InputStream = new MemoryStream(body), ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On }),
            "the call was expected to be refused but returned a response");
        Ensure(got == MissingLock, $"PutObject with a legal-hold header gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(MissingLock)}");

        var leaked = await VersionsOf(s3, plain, key);
        Ensure(leaked.Count == 0, $"the refused upload left {leaked.Count} version(s) of the key behind");
        var head = await S3Fidelity.ClientError(() => s3.GetObjectMetadataAsync(plain, key), "the call was expected to be refused but returned a response");
        Ensure(head == ("404", "Not Found"), $"HeadObject after the refused upload answered {S3Fidelity.Repr(head)}, expected ('404', 'Not Found')");

        // Legal neighbour: the identical upload without the header is accepted on the same bucket.
        var stored = await s3.PutObjectAsync(new PutObjectRequest { BucketName = plain, Key = key, InputStream = new MemoryStream(body) });
        using (var fetched = await s3.GetObjectAsync(new GetObjectRequest { BucketName = plain, Key = key, VersionId = stored.VersionId }))
        {
            var read = await S3Fidelity.ReadBody(fetched);
            Ensure(read.AsSpan().SequenceEqual(body), "the header-free upload did not read back its own bytes");
            Ensure(
                string.IsNullOrEmpty(fetched.ObjectLockLegalHoldStatus?.Value),
                $"an object in a bucket without Object Lock reports a legal hold: {Py.Repr(fetched.ObjectLockLegalHoldStatus?.Value)}");
        }

        // Twin: the header-carrying upload succeeds once the bucket has Object Lock.
        var locked = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-lhhdr-lk-");
        var held = await s3.PutObjectAsync(new PutObjectRequest { BucketName = locked, Key = key, InputStream = new MemoryStream(body), ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On });
        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = locked, Key = key, VersionId = held.VersionId })).LegalHold;
        Ensure(hold?.Status?.Value == "ON", $"GetObjectLegalHold on the upload made with the header returned {Py.Repr(hold?.Status?.Value)}");
        var lockedHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = locked, Key = key, VersionId = held.VersionId });
        Ensure(
            lockedHead.ObjectLockLegalHoldStatus?.Value == "ON",
            $"HeadObject reports legal hold {Py.Repr(lockedHead.ObjectLockLegalHoldStatus?.Value)}, expected 'ON'");
    }

    /// <summary><c>_versions_of(s3, bucket, key)</c>: every version and delete marker id stored under exactly <paramref name="key"/>.</summary>
    private static async Task<List<string>> VersionsOf(IAmazonS3 s3, string bucket, string key)
    {
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = key });
        return [.. (listing.Versions ?? []).Where(v => v.Key == key).Select(v => v.VersionId)];
    }
}

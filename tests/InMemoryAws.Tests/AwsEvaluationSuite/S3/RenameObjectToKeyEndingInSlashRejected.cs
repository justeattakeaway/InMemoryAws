// Translated from behavioral/s3/check_rename_object_to_key_ending_in_slash_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.rename-object-to-key-ending-in-slash-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RenameObjectToKeyEndingInSlashRejected
{
    private static readonly (string?, string?) Refusal = ("InvalidRequest", "Both Key and SourceKey must not end in the delimiter");

    /// <summary>
    /// RenameObject in a directory bucket refuses a destination key ending in '/', leaving the
    /// source in place and creating nothing, while the same rename to a plain key succeeds.
    /// </summary>
    [Test]
    [DisplayName("s3.rename-object-to-key-ending-in-slash-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-ren-");
        var s3 = ctx.S3;

        var body = "quarterly figures"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "inbox/report.txt", InputStream = new MemoryStream(body) });
        var got = await S3Fidelity.ErrorPair(
            () => s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = "filed/", RenameSource = "inbox/report.txt" }),
            "the call was expected to be refused but succeeded");
        Ensure(got == Refusal, $"renaming onto 'filed/' gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Refusal)}");
        Ensure(await Status(s3, bucket, "inbox/report.txt") == 200, "the refused rename removed its source");
        Ensure(await Status(s3, bucket, "filed/") == 404, "the refused rename created its destination");

        await s3.RenameObjectAsync(new RenameObjectRequest { BucketName = bucket, Key = "filed/report.txt", RenameSource = "inbox/report.txt" });
        var moved = await S3Fidelity.GetBytes(s3, bucket, "filed/report.txt");
        Ensure(moved.SequenceEqual(body), $"the renamed object holds {Py.Repr(moved)}, expected {Py.Repr(body)}");
        Ensure(await Status(s3, bucket, "inbox/report.txt") == 404, "the source key survived its rename");
    }

    private static async Task<int> Status(IAmazonS3 s3, string bucket, string key)
    {
        var (response, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is not null ? (int)error.StatusCode : (int)response!.HttpStatusCode;
    }
}

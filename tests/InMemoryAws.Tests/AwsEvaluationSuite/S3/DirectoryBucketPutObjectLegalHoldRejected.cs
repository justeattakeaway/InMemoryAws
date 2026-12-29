// Translated from behavioral/s3/check_directory_bucket_put_object_legal_hold_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-put-object-legal-hold-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketPutObjectLegalHoldRejected
{
    private const string Accepted = "the request was accepted instead of refused";

    /// <summary>
    /// PutObject carrying x-amz-object-lock-legal-hold is refused by a directory bucket, which has no
    /// Object Lock, and stores nothing; the same upload without the header lands with no hold.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/s3-express-differences.html
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-put-object-legal-hold-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dblh");

        const string plain = "records/plain.txt";
        await S3BucketCompare.Put(data, bucket, plain, "no hold requested"u8.ToArray());
        using (var stored = await data.GetObjectAsync(bucket, plain))
        {
            Ensure((await S3Fidelity.ReadBody(stored)).AsSpan().SequenceEqual("no hold requested"u8), "the control upload read back changed");
            Ensure(stored.ObjectLockLegalHoldStatus is null, $"the control object reports a legal hold {Py.Repr(stored.ObjectLockLegalHoldStatus?.Value)}");
        }

        const string held = "records/held.txt";
        var refused = await S3Fidelity.ClientError(
            () => S3BucketCompare.Put(data, bucket, held, "hold requested"u8.ToArray(), r => r.ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On), Accepted);
        Ensure(refused == ("NotImplemented", "This bucket does not support Object Locks."), $"the legal-hold upload was refused with {S3Fidelity.Repr(refused)}");

        var missing = await S3Fidelity.HeadError(data, bucket, held, Accepted);
        Ensure(missing.Code == "404", $"HeadObject on the refused key answered {Py.Repr(missing)}");
        var listed = S3Fidelity.SortedKeys(await data.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }));
        Ensure(listed.SequenceEqual([plain]), $"after the refused upload the bucket lists {Py.Repr(listed)}");
    }
}

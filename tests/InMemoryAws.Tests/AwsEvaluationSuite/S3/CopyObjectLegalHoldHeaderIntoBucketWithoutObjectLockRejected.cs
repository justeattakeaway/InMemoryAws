// Translated from behavioral/s3/check_copy_object_legal_hold_header_into_bucket_without_object_lock_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-legal-hold-header-into-bucket-without-object-lock-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectLegalHoldHeaderIntoBucketWithoutObjectLockRejected
{
    private static readonly (string? Code, string? Message) MissingLock = ("InvalidRequest", "Bucket is missing ObjectLockConfiguration");

    /// <summary>
    /// CopyObject asking for a legal hold on its copy is refused when the destination bucket has no
    /// Object Lock and writes no copy; the copy without the header lands there, and with the header
    /// into an Object Lock bucket the copy is held while its source is not.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-legal-hold-header-into-bucket-without-object-lock-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var plain = FidelityContext.UniqueName("sim2real-cplh-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, plain));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteObjectLockBucket(s3, plain));
        const string sourceKey = "inbox/statement.txt";
        const string copyKey = "filed/statement.txt";
        var body = "statement for period 14\n"u8.ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = plain, Key = sourceKey, InputStream = new MemoryStream(body) });

        var got = await S3Fidelity.ErrorPair(
            () => s3.CopyObjectAsync(Copy(plain, sourceKey, plain, copyKey, ObjectLockLegalHoldStatus.On)),
            "the call was expected to be refused but returned a response");
        Ensure(got == MissingLock, $"CopyObject with a legal-hold header gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(MissingLock)}");
        var head = await S3Fidelity.HeadErrorPair(() => s3.GetObjectMetadataAsync(plain, copyKey), "the call was expected to be refused but returned a response");
        Ensure(head == ("404", "Not Found"), $"HeadObject on the refused copy's key answered {S3Fidelity.Repr(head)}, expected ('404', 'Not Found')");

        // Legal neighbour: the same copy without the header lands in the same bucket.
        await s3.CopyObjectAsync(Copy(plain, sourceKey, plain, copyKey, null));
        var copied = await S3Fidelity.GetBytes(s3, plain, copyKey);
        Ensure(copied.SequenceEqual(body), $"the header-free copy read back {Py.Repr(copied)}, expected {Py.Repr(body)}");

        // Twin: an Object Lock destination accepts the header, and only the copy is held.
        var locked = FidelityContext.UniqueName("sim2real-cplh-lk-");
        var create = S3Fidelity.CreateBucketRequest(ctx, locked);
        create.ObjectLockEnabledForBucket = true;
        await s3.PutBucketAsync(create);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteObjectLockBucket(s3, locked));
        var held = await s3.CopyObjectAsync(Copy(plain, sourceKey, locked, copyKey, ObjectLockLegalHoldStatus.On));
        var hold = (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = locked, Key = copyKey, VersionId = held.VersionId })).LegalHold;
        Ensure(hold?.Status?.Value == "ON", $"GetObjectLegalHold on the held copy returned {(hold is null ? "None" : $"{{'Status': {Py.Repr(hold.Status?.Value)}}}")}");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = locked, Key = copyKey, VersionId = held.VersionId }))
        {
            var heldBody = await S3Fidelity.ReadBody(read);
            Ensure(heldBody.SequenceEqual(body), $"the held copy read back {Py.Repr(heldBody)}, expected {Py.Repr(body)}");
        }

        var srcHead = await s3.GetObjectMetadataAsync(plain, sourceKey);
        Ensure(srcHead.ObjectLockLegalHoldStatus is null,
            $"copying with a hold changed the source's legal hold to {Py.Repr(srcHead.ObjectLockLegalHoldStatus?.Value)}");
    }

    private static CopyObjectRequest Copy(string sourceBucket, string sourceKey, string bucket, string key, ObjectLockLegalHoldStatus? hold) => new()
    {
        SourceBucket = sourceBucket,
        SourceKey = sourceKey,
        DestinationBucket = bucket,
        DestinationKey = key,
        ObjectLockLegalHoldStatus = hold,
    };
}

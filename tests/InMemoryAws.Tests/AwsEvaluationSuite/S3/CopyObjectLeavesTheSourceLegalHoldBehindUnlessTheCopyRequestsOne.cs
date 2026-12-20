// Translated from behavioral/s3/check_copy_object_leaves_the_source_legal_hold_behind_unless_the_copy_requests_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.copy-object-leaves-the-source-legal-hold-behind-unless-the-copy-requests-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class CopyObjectLeavesTheSourceLegalHoldBehindUnlessTheCopyRequestsOne
{
    private const string Check = "copy-object-leaves-the-source-legal-hold-behind-unless-the-copy-requests-one";

    private static readonly (string? Code, string? Message) NoLock = ("NoSuchObjectLockConfiguration", "The specified object does not have a ObjectLock configuration");
    private static readonly (string? Code, string? Message) Locked = ("AccessDenied", "Access Denied because object protected by object lock.");

    private static async Task<string?> Hold(IAmazonS3 s3, string bucket, string key, string version) =>
        (await s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = version })).LegalHold.Status?.Value;

    private static Task PutHold(IAmazonS3 s3, string bucket, string key, string version, ObjectLockLegalHoldStatus status) =>
        s3.PutObjectLegalHoldAsync(new PutObjectLegalHoldRequest { BucketName = bucket, Key = key, VersionId = version, LegalHold = new ObjectLockLegalHold { Status = status } });

    /// <summary>Lift any legal hold on each version, so the bucket's cleanup can delete it.</summary>
    private static async Task ReleaseHolds(IAmazonS3 s3, string bucket)
    {
        foreach (var v in (await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket })).Versions ?? [])
        {
            if (v.IsDeleteMarker != true)
            {
                await PutHold(s3, bucket, v.Key, v.VersionId, ObjectLockLegalHoldStatus.Off);
            }
        }
    }

    /// <summary>
    /// A legal hold put on a version stays on that version: a CopyObject of it carries no hold and
    /// deletes freely, while a copy asking ObjectLockLegalHoldStatus ON reads back ON and refuses deletion.
    /// </summary>
    [Test]
    [DisplayName("s3.copy-object-leaves-the-source-legal-hold-behind-unless-the-copy-requests-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lhc-", objectLockEnabled: true);
        ctx.OnCleanup(() => ReleaseHolds(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var body = "evidence held for review\n"u8.ToArray();
        var srcV = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source.txt", InputStream = new MemoryStream(body) })).VersionId;
        await PutHold(s3, bucket, "source.txt", srcV, ObjectLockLegalHoldStatus.On);
        Ensure(await Hold(s3, bucket, "source.txt", srcV) == "ON", "the source's legal hold did not read back ON");

        var plain = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "source.txt",
            SourceVersionId = srcV,
            DestinationBucket = bucket,
            DestinationKey = "plain-copy.txt",
        });
        var plainV = plain.VersionId;
        var plainHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "plain-copy.txt", VersionId = plainV });
        Ensure(
            plainHead.ObjectLockLegalHoldStatus is null,
            $"a copy made without lock headers reports legal hold {Py.Repr(plainHead.ObjectLockLegalHoldStatus?.Value)}");
        var got = await S3Fidelity.ErrorPair(
            () => s3.GetObjectLegalHoldAsync(new GetObjectLegalHoldRequest { BucketName = bucket, Key = "plain-copy.txt", VersionId = plainV }),
            "the call was expected to be refused but returned a response");
        Ensure(got == NoLock, $"GetObjectLegalHold on the unheld copy gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoLock)}");

        var held = await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = "source.txt",
            SourceVersionId = srcV,
            DestinationBucket = bucket,
            DestinationKey = "held-copy.txt",
            ObjectLockLegalHoldStatus = ObjectLockLegalHoldStatus.On,
        });
        var heldV = held.VersionId;
        Ensure(await Hold(s3, bucket, "held-copy.txt", heldV) == "ON", "the copy that asked for a hold reads it back other than ON");
        var heldHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "held-copy.txt", VersionId = heldV });
        Ensure(
            heldHead.ObjectLockLegalHoldStatus?.Value == "ON",
            $"HeadObject on the held copy reports {Py.Repr(heldHead.ObjectLockLegalHoldStatus?.Value)}");
        got = await S3Fidelity.ErrorPair(
            () => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = "held-copy.txt", VersionId = heldV }),
            "the call was expected to be refused but returned a response");
        Ensure(got == Locked, $"deleting the held copy's version gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(Locked)}");
        using (var heldBody = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = "held-copy.txt", VersionId = heldV }))
        {
            Ensure((await S3Fidelity.ReadBody(heldBody)).SequenceEqual(body), "the held copy's bytes changed after the refused delete");
        }

        await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = "plain-copy.txt", VersionId = plainV });
        var listed = ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = "plain-copy.txt" })).Versions ?? [])
            .Where(v => v.IsDeleteMarker != true).Select(v => v.VersionId).ToList();
        Ensure(!listed.Contains(plainV), "the unheld copy's version survived its delete");

        await PutHold(s3, bucket, "held-copy.txt", heldV, ObjectLockLegalHoldStatus.Off);
        Ensure(await Hold(s3, bucket, "held-copy.txt", heldV) == "OFF", "the held copy's hold did not read back OFF");
        Ensure(await Hold(s3, bucket, "source.txt", srcV) == "ON", "releasing the copy's hold changed the source's hold");
    }
}

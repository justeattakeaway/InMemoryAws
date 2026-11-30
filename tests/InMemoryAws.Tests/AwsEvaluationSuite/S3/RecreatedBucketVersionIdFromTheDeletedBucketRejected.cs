// Translated from behavioral/s3/check_recreated_bucket_version_id_from_the_deleted_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.recreated-bucket-version-id-from-the-deleted-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RecreatedBucketVersionIdFromTheDeletedBucketRejected
{
    private const string Key = "report.csv";

    /// <summary>
    /// A version id minted in a deleted bucket names nothing in a bucket re-created under its name:
    /// GetObject with it is refused NoSuchVersion, while the new bucket's own version id reads back.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/RetrievingObjectVersions.html
    /// </summary>
    [Test]
    [DisplayName("s3.recreated-bucket-version-id-from-the-deleted-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var name = FidelityContext.UniqueName("sim2real-verreuse-");

        await Create(ctx, s3, name);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await S3Fidelity.SetVersioning(s3, name, VersionStatus.Enabled);
        var oldVid = (await Put(s3, name, "old,rows\n")).VersionId;
        var old = await Read(s3, name, oldVid);
        Ensure(old.AsSpan().SequenceEqual("old,rows\n"u8), $"the first bucket served {Py.Repr(old)} for its own version");

        await S3Fidelity.EmptyAndDelete(s3, name);
        Ensure(await S3Fidelity.HeadBucketStatus(s3, name) == 404, "HeadBucket kept finding the deleted bucket");

        // The name is released at once here, so the first CreateBucket succeeds (it never answers OperationAborted).
        await Create(ctx, s3, name);
        await S3Fidelity.SetVersioning(s3, name, VersionStatus.Enabled);
        var newVid = (await Put(s3, name, "new,rows\n")).VersionId;
        Ensure(newVid != oldVid, "the re-created bucket minted the deleted bucket's version id again");

        var control = await Read(s3, name, newVid);
        Ensure(control.AsSpan().SequenceEqual("new,rows\n"u8), $"the new bucket's own version served {Py.Repr(control)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.GetObjectAsync(new GetObjectRequest { BucketName = name, Key = Key, VersionId = oldVid }),
            "the call was accepted");
        Ensure(got == ("NoSuchVersion", "The specified version does not exist."), $"GetObject with the deleted bucket's version id gave {S3Fidelity.Repr(got)}");

        var listed = (await S3Fidelity.Versions(s3, name, Key)).Select(v => v.VersionId).ToList();
        Ensure(Py.Equal(listed, new[] { newVid }), $"the re-created bucket lists {listed.Count} version(s); expected only its own write");
    }

    /// <summary><c>_create(ctx, s3, name)</c>: CreateBucket in the run's region, then tag it.</summary>
    private static async Task Create(FidelityContext ctx, IAmazonS3 s3, string name)
    {
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [new Tag { Key = "sim2real", Value = "version-after-reuse" }] });
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = body });

    private static async Task<byte[]> Read(IAmazonS3 s3, string bucket, string versionId)
    {
        using var response = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = versionId });
        return await S3Fidelity.ReadBody(response);
    }
}

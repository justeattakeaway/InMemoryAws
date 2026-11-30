// Translated from behavioral/s3/check_deleted_bucket_name_recreates_as_an_empty_unconfigured_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.deleted-bucket-name-recreates-as-an-empty-unconfigured-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedBucketNameRecreatesAsAnEmptyUnconfiguredBucket
{
    private static Tag NewTag() => new() { Key = "sim2real", Value = "bucket-name-reuse" };

    /// <summary>
    /// Deleting a bucket frees its name: CreateBucket for the same name succeeds again, and the
    /// new bucket holds none of the old one's objects, versioning or tags.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/delete-bucket.html
    /// </summary>
    [Test]
    [DisplayName("s3.deleted-bucket-name-recreates-as-an-empty-unconfigured-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var name = FidelityContext.UniqueName("sim2real-reuse-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [NewTag()] });
        await S3Fidelity.SetVersioning(s3, name, VersionStatus.Enabled);
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = "ledger.txt", InputStream = new MemoryStream("first incarnation"u8.ToArray()) });
        var first = await S3Fidelity.GetBytes(s3, name, "ledger.txt");
        Ensure(first.AsSpan().SequenceEqual("first incarnation"u8), $"the first bucket served {Py.Repr(first)}");

        await S3Fidelity.EmptyAndDelete(s3, name);
        await UntilGone(ctx, s3, name);
        // _recreate: the name is free at once here, so the first CreateBucket succeeds (it never
        // answers OperationAborted).
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, name));

        var tagRefusal = await S3Fidelity.ErrorPair(() => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = name }), "the call was expected to be refused but returned a response");
        Ensure(tagRefusal == ("NoSuchTagSet", "The TagSet does not exist"), $"the re-created bucket's tag read gave {S3Fidelity.Repr(tagRefusal)}, not an absent tag set");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = name, TagSet = [NewTag()] });
        var versions = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = name });
        var left = (versions.Versions ?? []).Select(v => v.Key).ToList();
        Ensure(left.Count == 0, $"the re-created bucket lists versions from its predecessor: {Py.Repr(left)}");
        var status = await S3Fidelity.VersioningStatus(s3, name);
        Ensure(status is null, $"the re-created bucket reports versioning {Py.Repr(status)}, not unversioned");
        var (code, message) = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(name, "ledger.txt"), "the call was expected to be refused but returned a response");
        Ensure((code, message) == ("NoSuchKey", "The specified key does not exist."), $"reading the predecessor's key gave {S3Fidelity.Repr((code, message))}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = name, Key = "ledger.txt", InputStream = new MemoryStream("second incarnation"u8.ToArray()) });
        using var second = await s3.GetObjectAsync(name, "ledger.txt");
        Ensure((await S3Fidelity.ReadBody(second)).AsSpan().SequenceEqual("second incarnation"u8), "the re-created bucket served other bytes");
        Ensure(second.VersionId is null, $"a read from the unversioned re-created bucket carried a version id of length {second.VersionId?.Length}");
    }

    /// <summary><c>_until_gone</c>: polls HeadBucket until it answers 404.</summary>
    private static async Task UntilGone(FidelityContext ctx, IAmazonS3 s3, string name)
    {
        var clock = FidelityTime.StartNew();
        var wait = TimeSpan.FromSeconds(Math.Max(15.0, Math.Min(120.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name }));
            if (error is not null)
            {
                if (S3Fidelity.HeadError(error).Code == "404")
                {
                    return;
                }

                throw error.Exception;
            }

            if (clock.Elapsed > wait)
            {
                throw Fail("HeadBucket still finds the deleted bucket after the deadline");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

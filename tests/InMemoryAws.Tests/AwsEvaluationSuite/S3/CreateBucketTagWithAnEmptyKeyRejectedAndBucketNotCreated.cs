// Translated from behavioral/s3/check_create_bucket_tag_with_an_empty_key_rejected_and_bucket_not_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-tag-with-an-empty-key-rejected-and-bucket-not-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketTagWithAnEmptyKeyRejectedAndBucketNotCreated
{
    private const string Check = "create-bucket-tag-with-an-empty-key-rejected-and-bucket-not-created";

    /// <summary>
    /// A CreateBucket tag whose key is empty is refused and no bucket is made, while the same
    /// request with a one-character key, the shortest legal key, creates the bucket with its tags.
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-tag-with-an-empty-key-rejected-and-bucket-not-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // boto3 enforces the key's minimum length itself, and the check switches that off so S3
        // decides; the .NET SDK never checks it, so the ordinary client sends the empty key.
        var unchecked_ = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-ctagkey-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var bad = S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true);
        bad.PutBucketConfiguration.Tags = [new Tag { Key = string.Empty, Value = "teal" }, new Tag { Key = "sim2real", Value = Check }];
        var got = await S3Fidelity.ErrorPair(() => unchecked_.PutBucketAsync(bad), "expected a refusal, the call succeeded");
        Ensure(got == ("InvalidTag", "The TagKey you have provided is invalid"), $"an empty tag key on CreateBucket answered {S3Fidelity.Repr(got)}");
        var status = await S3Fidelity.HeadBucketStatus(s3, bucket);
        Ensure(status == 404, $"after the refused create, HeadBucket answered HTTP {status}, not 404");

        var good = S3Fidelity.CreateBucketRequest(ctx, bucket, alwaysLocate: true);
        good.PutBucketConfiguration.Tags = [new Tag { Key = "c", Value = "teal" }, new Tag { Key = "sim2real", Value = Check }];
        await s3.PutBucketAsync(good);
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }); // bucket_exists: the bucket answers at once
        // _tags_until: the tags are there at once, so one read decides.
        var seen = await S3Fidelity.BucketTags(s3, bucket);
        var want = new Dictionary<string, object?> { ["c"] = "teal", ["sim2real"] = Check };
        Ensure(Py.Equal(seen, want), $"the bucket created with a one-character key carries tags {Py.Repr(seen)}");
        var region = await S3Fidelity.BucketLocation(s3, bucket);
        Ensure(region == ctx.Region, $"the created bucket reports region {Py.Repr(region)}");
    }
}

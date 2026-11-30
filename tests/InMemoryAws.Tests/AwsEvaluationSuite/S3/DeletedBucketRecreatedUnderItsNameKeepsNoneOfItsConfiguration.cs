// Translated from behavioral/s3/check_deleted_bucket_recreated_under_its_name_keeps_none_of_its_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.deleted-bucket-recreated-under-its-name-keeps-none-of-its-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeletedBucketRecreatedUnderItsNameKeepsNoneOfItsConfiguration
{
    private const string Check = "deleted-bucket-recreated-under-its-name-keeps-none-of-its-configuration";
    private const string Key = "ledger/entry.txt";

    /// <summary>
    /// A deleted bucket answers HeadBucket 404 and refuses ListObjectVersions and PutBucketTagging
    /// with NoSuchBucket, and a bucket created again under the same name starts with no tags, lifecycle
    /// rules, versioning or object versions of the old one.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/delete-bucket.html
    /// </summary>
    [Test]
    [DisplayName("s3.deleted-bucket-recreated-under-its-name-keeps-none-of-its-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-rcb-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        await s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new LifecycleConfiguration
            {
                Rules = [new LifecycleRule { Id = "age-out", Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter(), Expiration = new LifecycleRuleExpiration { Days = 90 } }],
            },
        });

        // The lifecycle rule and the tag hold at once here, so one read of each decides.
        var (lifecycle, lifecycleError) = await FidelityContext.Capture(() => s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = bucket }));
        var rules = lifecycleError is null ? (lifecycle!.Configuration?.Rules ?? []).Select(r => r.Id).ToList() : [lifecycleError.Code ?? string.Empty];
        Ensure(rules.SequenceEqual(["age-out"]), $"the original bucket should hold its lifecycle rule; read {Py.Repr(rules)}");
        var tagged = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(tagged, new Dictionary<string, object?> { ["sim2real"] = Check }), $"the original bucket should hold its tag; read {Py.Repr(tagged)}");

        var first = (await Put(s3, bucket, "first entry")).VersionId;
        var second = (await Put(s3, bucket, "second entry")).VersionId;
        Ensure(first != second, $"two writes under versioning should make two versions; got {Py.Repr(first)} twice");
        using (var read = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = Key, VersionId = first }))
        {
            var body = await S3Fidelity.ReadBody(read);
            Ensure(body.AsSpan().SequenceEqual("first entry"u8), $"the first version should read back its bytes; got {Py.Repr(body)}");
        }

        await S3Fidelity.EmptyAndDelete(s3, bucket);
        var head = await HeadCode(s3, bucket);
        Ensure(head == "404", $"HeadBucket on the deleted bucket should answer 404; answered {Py.Repr(head)}");
        (string?, string?) gone = ("NoSuchBucket", "The specified bucket does not exist");
        var listed = await S3Fidelity.ErrorPair(() => s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket }), "the call was expected to be refused but succeeded");
        Ensure(listed == gone, $"ListObjectVersions on the deleted bucket should be refused with {S3Fidelity.Repr(gone)}; got {S3Fidelity.Repr(listed)}");
        var retag = await S3Fidelity.ErrorPair(
            () => s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] }),
            "the call was expected to be refused but succeeded");
        Ensure(retag == gone, $"PutBucketTagging on the deleted bucket should be refused with {S3Fidelity.Repr(gone)}; got {S3Fidelity.Repr(retag)}");

        // The name is released at once here, so the first CreateBucket succeeds (it never answers OperationAborted).
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        var tagRead = await S3Fidelity.ErrorPair(() => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }), "the call was expected to be refused but succeeded");
        Ensure(tagRead == ("NoSuchTagSet", "The TagSet does not exist"), $"the recreated bucket should carry none of the old tags; GetBucketTagging gave {S3Fidelity.Repr(tagRead)}");
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket });
        var left = (listing.Versions ?? []).Select(v => (object?)$"({Py.Repr(v.Key)}, {Py.Repr(v.VersionId)})").ToList();
        Ensure(left.Count == 0, $"the recreated bucket should hold no versions of the old data; it lists {Py.Repr(left)}");
        var old = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), "the call was expected to be refused but succeeded");
        Ensure(old == ("NoSuchKey", "The specified key does not exist."), $"the old key should not be readable from the recreated bucket; got {S3Fidelity.Repr(old)}");
        // The .NET SDK answers GetBucketLifecycleConfiguration's 404 as an empty success; the refusal is read off the wire.
        var lifecycleRefusal = await S3Fidelity.RawError(ctx, "GET", $"{bucket}?lifecycle", "the call was expected to be refused but succeeded");
        var noLifecycle = (lifecycleRefusal.Code, lifecycleRefusal.Message);
        Ensure(noLifecycle == ("NoSuchLifecycleConfiguration", "The lifecycle configuration does not exist"),
            $"the recreated bucket should carry no lifecycle rules; got {S3Fidelity.Repr(noLifecycle)}");
        var status = await S3Fidelity.VersioningStatus(s3, bucket);
        Ensure(status is null, $"the recreated bucket should start unversioned; Status is {Py.Repr(status)}");
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string body) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, ContentBody = body });

    private static async Task<string> HeadCode(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        return error is null ? "200" : S3Fidelity.HeadError(error).Code;
    }
}

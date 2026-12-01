// Translated from behavioral/s3/check_put_bucket_tagging_rejected_while_bucket_abac_is_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-tagging-rejected-while-bucket-abac-is-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketTaggingRejectedWhileBucketAbacIsEnabled
{
    private const string Check = "put-bucket-tagging-rejected-while-bucket-abac-is-enabled";

    /// <summary>
    /// With ABAC enabled a bucket's tags are managed only through TagResource, so PutBucketTagging
    /// is refused and the tag set stays as it was; once ABAC is disabled the same call succeeds.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutBucketAbac.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-tagging-rejected-while-bucket-abac-is-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-abactag-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var original = Tags(("sim2real", Check), ("stage", "initial"));
        await PutTags(s3, bucket, original);
        var read = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(read, original), $"with ABAC disabled the bucket tags read back as {Py.Repr(read)}, expected {Py.Repr(original)}");

        await PutAbac(s3, bucket, "Enabled");
        var status = await AbacStatus(s3, bucket);
        Ensure(Py.Equal(status, Status("Enabled")), $"GetBucketAbac after enabling answered {Py.Repr(status)}");

        var replacement = Tags(("sim2real", Check), ("stage", "replaced"));
        var got = await S3Fidelity.ErrorPair(() => PutTags(s3, bucket, replacement), "the call was expected to be refused but returned a response");
        (string?, string?) want = (
            "BadRequest",
            "This S3 general purpose bucket has attribute-based access control (ABAC) enabled. "
            + "To add tags to this bucket, initiate a TagResource request. "
            + "To delete tags from this bucket, initiate an UntagResource request.");
        Ensure(got == want, $"PutBucketTagging under ABAC answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var kept = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(kept, original), $"the refused PutBucketTagging changed the tags to {Py.Repr(kept)}");

        await PutAbac(s3, bucket, "Disabled");
        status = await AbacStatus(s3, bucket);
        Ensure(Py.Equal(status, Status("Disabled")), $"GetBucketAbac after disabling answered {Py.Repr(status)}");
        await PutTags(s3, bucket, replacement);
        var applied = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(
            Py.Equal(applied, replacement),
            $"with ABAC disabled again the same PutBucketTagging left tags {Py.Repr(applied)}, expected {Py.Repr(replacement)}");
    }

    private static Dictionary<string, object?> Tags(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal);

    private static Dictionary<string, object?> Status(string? status) =>
        status is null ? new Dictionary<string, object?>(StringComparer.Ordinal) : new Dictionary<string, object?>(StringComparer.Ordinal) { ["Status"] = status };

    private static Task PutTags(IAmazonS3 s3, string bucket, Dictionary<string, object?> mapping) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [.. mapping.Select(p => new Tag { Key = p.Key, Value = (string?)p.Value })],
        });

    private static Task PutAbac(IAmazonS3 s3, string bucket, string status) =>
        s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = status } });

    /// <summary><c>s3.get_bucket_abac(Bucket=bucket)["AbacStatus"]</c>.</summary>
    private static async Task<Dictionary<string, object?>> AbacStatus(IAmazonS3 s3, string bucket) =>
        Status((await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus?.Status?.Value);
}

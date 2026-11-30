// Translated from behavioral/s3/check_bucket_abac_lowercase_status_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-abac-lowercase-status-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketAbacLowercaseStatusRejected
{
    private const string Lower = "enabled";

    /// <summary>
    /// PutBucketAbac's Status is case-sensitive: 'enabled' is refused and ABAC stays off, so
    /// PutBucketTagging keeps working; 'Enabled' then turns ABAC on and PutBucketTagging is refused.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-abac-lowercase-status-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // boto3 sends the status as written; the .NET SDK corrects "enabled" to its constant
        // "Enabled", so while `asWritten` is set the hook puts the lower-case status back.
        var asWritten = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (asWritten && request.OriginalRequest is PutBucketAbacRequest)
            {
                S3Fidelity.ReplaceInRequestBody(request, ">Enabled<", $">{Lower}<");
            }
        });
        var bucket = FidelityContext.UniqueName("sim2real-abac-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        await PutTag(s3, bucket, "one");
        var tags = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(tags, Stage("one")), $"tags read back {Py.Repr(tags)}");

        await PutAbac(s3, bucket, "Disabled");
        var status = await AbacStatus(s3, bucket);
        Ensure(status == "Disabled", $"after Status 'Disabled' GetBucketAbac reads {Py.Repr(status)}");

        asWritten = true;
        (string? Code, string? Message) got;
        try
        {
            got = await S3Fidelity.ErrorPair(() => PutAbac(s3, bucket, Lower), "the request was expected to be refused but returned a response");
        }
        finally
        {
            asWritten = false;
        }

        (string?, string?) want = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");
        Ensure(got == want, $"ABAC Status {Py.Repr(Lower)} answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        status = await AbacStatus(s3, bucket);
        Ensure(status == "Disabled", $"a refused PutBucketAbac left the bucket with ABAC {Py.Repr(status)}");

        // ABAC is still off, so the bucket-tagging API still owns the bucket's tags.
        await PutTag(s3, bucket, "two");
        tags = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(tags, Stage("two")), $"tags after the refused ABAC call read {Py.Repr(tags)}, expected stage=two");

        // Legal neighbour: the documented spelling turns ABAC on.
        await PutAbac(s3, bucket, "Enabled");
        status = await AbacStatus(s3, bucket);
        Ensure(status == "Enabled", $"after Status 'Enabled' GetBucketAbac reads {Py.Repr(status)}");
        var refused = await S3Fidelity.ErrorPair(() => PutTag(s3, bucket, "three"), "the request was expected to be refused but returned a response");
        (string?, string?) expected = ("BadRequest",
            "This S3 general purpose bucket has attribute-based access control (ABAC) enabled. "
            + "To add tags to this bucket, initiate a TagResource request. To delete tags from this "
            + "bucket, initiate an UntagResource request.");
        Ensure(refused == expected, $"PutBucketTagging on an ABAC-enabled bucket answered {S3Fidelity.Repr(refused)}, expected {S3Fidelity.Repr(expected)}");
        tags = await S3Fidelity.BucketTags(s3, bucket);
        Ensure(Py.Equal(tags, Stage("two")), $"tags after the refused PutBucketTagging read {Py.Repr(tags)}, expected stage=two");
    }

    private static Dictionary<string, object?> Stage(string value) => new() { ["stage"] = value };

    private static Task<PutBucketTaggingResponse> PutTag(IAmazonS3 s3, string bucket, string stage) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "stage", Value = stage }] });

    private static Task<PutBucketAbacResponse> PutAbac(IAmazonS3 s3, string bucket, string status) =>
        s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = status } });

    private static async Task<string?> AbacStatus(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status?.Value;
}

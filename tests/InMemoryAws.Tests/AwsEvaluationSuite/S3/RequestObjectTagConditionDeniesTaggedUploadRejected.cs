// Translated from behavioral/s3/check_request_object_tag_condition_denies_tagged_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.request-object-tag-condition-denies-tagged-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class RequestObjectTagConditionDeniesTaggedUploadRejected
{
    private const string Check = "request-object-tag-condition-denies-tagged-upload-rejected";

    /// <summary>
    /// A bucket policy denying s3:PutObject when s3:RequestObjectTag/classification is restricted
    /// refuses an upload carrying that tag; another value and an untagged upload are stored.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging-and-policies.html
    /// </summary>
    [Test]
    [DisplayName("s3.request-object-tag-condition-denies-tagged-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rqtg-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketPolicyAsync(new PutBucketPolicyRequest
        {
            BucketName = bucket,
            Policy = JsonSerializer.Serialize(new
            {
                Version = "2012-10-17",
                Statement = new[]
                {
                    new
                    {
                        Sid = "NoRestrictedUploads",
                        Effect = "Deny",
                        Principal = new { AWS = ctx.Account },
                        Action = "s3:PutObject",
                        Resource = $"arn:aws:s3:::{bucket}/*",
                        Condition = new { StringEquals = new Dictionary<string, string> { ["s3:RequestObjectTag/classification"] = "restricted" } },
                    },
                },
            }),
        });
        await S3PolicyConditions.UntilDenied(
            ctx,
            async k => $"('accepted', {(await S3Fidelity.PutWithInlineTags(s3, bucket, $"warmup/{k}", "w"u8.ToArray(), ("classification", "restricted"))).HttpStatusCode})",
            (waitCap, latest) => $"no enforced denial within {waitCap:F0}s, last {latest}");

        const string key = "report.csv";
        var table = "a,b\n1,2\n"u8.ToArray();
        var got = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, key, table, ("classification", "restricted"), ("team", "ops")),
            "the request should have been refused");
        var want = S3PolicyConditions.ExplicitDeny(ctx, "s3:PutObject", bucket, key);
        Ensure(got == want, $"a restricted-tagged upload was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var gone = await S3Fidelity.HeadError(s3, bucket, key, "the request should have been refused");
        Ensure(gone.Code == "404", $"the refused upload left an object: {Py.Repr(gone)}");

        await S3Fidelity.PutWithInlineTags(s3, bucket, key, table, ("classification", "internal"));
        var tagSet = await S3Fidelity.ReadObjectTagSet(s3, bucket, key);
        Ensure(S3Fidelity.TagsAre(tagSet, ("classification", "internal")), $"the allowed upload stored tags {S3Fidelity.TagRepr(tagSet)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual(table), $"the allowed upload reads back as {Py.Repr(body)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "untagged.csv", InputStream = new MemoryStream("x\n"u8.ToArray()) });
        var bare = await S3Fidelity.ReadObjectTagSet(s3, bucket, "untagged.csv");
        Ensure(bare.Count == 0, $"an upload with no tagging header carries tags {S3Fidelity.TagRepr(bare)}");
    }
}

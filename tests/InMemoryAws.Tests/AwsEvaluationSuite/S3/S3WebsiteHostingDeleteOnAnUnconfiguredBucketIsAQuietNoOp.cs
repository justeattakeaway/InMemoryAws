// Translated from behavioral/s3/check_s3_website_hosting_delete_on_an_unconfigured_bucket_is_a_quiet_no_op.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3Fidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-website-hosting-delete-on-an-unconfigured-bucket-is-a-quiet-no-op</summary>
/// <remarks>
/// Python's <c>{k: v for k, v in resp.items() if k != "ResponseMetadata"}</c> of DeleteBucketWebsite is
/// the response body's members; S3 answers 204 with no body, so it is <c>{}</c> whenever the status
/// is 204 and the body empty.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class S3WebsiteHostingDeleteOnAnUnconfiguredBucketIsAQuietNoOp
{
    /// <summary>
    /// DeleteBucketWebsite on a bucket with no website succeeds twice, creates nothing, touches nothing else.
    ///
    /// Teardowns rely on deleting a website that may not exist.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-website-hosting-delete-on-an-unconfigured-bucket-is-a-quiet-no-op")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await AclBucket(ctx, "sim2real-scn-web-", null);

        var neighbour = await AclBucket(ctx, "sim2real-scn-web-", null);
        var cfg = IndexOnlyWebsite();
        await PutWebsite(s3, neighbour, cfg);

        // Two deletes on the never-configured bucket: each must succeed (a raise fails the check here)
        // with an empty body, and neither may touch another bucket's website.
        var bodies = new List<object?>();
        for (var i = 0; i < 2; i++)
        {
            var response = await s3.DeleteBucketWebsiteAsync(new DeleteBucketWebsiteRequest { BucketName = bucket });
            bodies.Add(response.ContentLength == 0 ? Dict() : Dict(("ContentLength", response.ContentLength)));
        }

        Ensure(
            Py.Equal(bodies, new List<object?> { Dict(), Dict() }),
            $"DeleteBucketWebsite on a never-configured bucket must succeed with an empty body twice; got {Py.Repr(bodies)}");
        var (code, message) = await WebsiteRefusal(ctx, bucket);
        Ensure(
            code == "NoSuchWebsiteConfiguration",
            $"the no-op deletes must not leave a website document behind; GetBucketWebsite answered {Py.Repr(code)}");
        Ensure(
            message == NoWebsiteConfigurationMessage,
            $"the NoSuchWebsiteConfiguration refusal must carry its documented message; got {Py.Repr(message)}");
        var kept = await Website(s3, neighbour);
        Ensure(
            Py.Equal(kept, cfg),
            $"deleting a website that does not exist must not touch the neighbouring bucket's {Py.Repr(cfg)}; it now reads {Py.Repr(kept)}");
    }
}

// Translated from behavioral/s3/check_head_object_response_names_amazons3_as_its_server.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-object-response-names-amazons3-as-its-server</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadObjectResponseNamesAmazons3AsItsServer
{
    /// <summary>
    /// A HeadObject answer, which has no body, still carries the Server: AmazonS3 header beside the
    /// object's length and type, so a metadata probe identifies the S3 origin as a read does.
    /// </summary>
    [Test]
    [DisplayName("s3.head-object-response-names-amazons3-as-its-server")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-srv-");
        await S3Fidelity.TagBucket(s3, bucket, "true");
        const string key = "pages/index.html";
        var body = System.Text.Encoding.UTF8.GetBytes($"<p>{FidelityContext.UniqueName("srv-")}</p>");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), ContentType = "text/html" });

        // head["ResponseMetadata"]["HTTPHeaders"]: every response header, lower-cased.
        var (head, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, key));
        var server = headers.GetValueOrDefault("server");
        Ensure(head.ContentLength == body.Length, $"HeadObject reported ContentLength {Py.Repr(head.ContentLength)}, expected {body.Length}");
        Ensure(head.Headers.ContentType == "text/html", $"HeadObject Content-Type was {Py.Repr(head.Headers.ContentType)}");
        Ensure(
            server == "AmazonS3",
            $"HeadObject answered with Server {Py.Repr(server)}, expected 'AmazonS3'; headers were {Py.Repr(headers.Keys.Order(StringComparer.Ordinal).ToList())}");
    }
}

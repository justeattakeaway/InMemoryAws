// Translated from behavioral/s3/check_get_object_response_names_amazons3_as_its_server.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-response-names-amazons3-as-its-server</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectResponseNamesAmazons3AsItsServer
{
    /// <summary>A cleanup running <paramref name="undo"/> where a failed delete raises, unless the resource is gone.</summary>
    private static Func<Task> Teardown(Func<Task> undo, params string[] notFound) => async () =>
    {
        var error = await FidelityContext.CaptureError(undo);
        if (error is not null && !notFound.Contains(error.Code))
        {
            throw error.Exception;
        }
    };

    /// <summary>A new private bucket in the run's region, tagged and registered for deletion.</summary>
    private static async Task<string> Bucket(FidelityContext ctx, IAmazonS3 s3)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-srv-").ToLowerInvariant();
        await S3Fidelity.CreateNamedBucket(ctx, name);
        ctx.OnCleanup(Teardown(() => s3.DeleteBucketAsync(name), "NoSuchBucket"));
        await S3Fidelity.TagBucket(s3, name, "true");
        return name;
    }

    /// <summary>
    /// A GetObject answer carries the Server: AmazonS3 response header beside the stored bytes;
    /// CDN and proxy front ends pass it on and clients key on it to recognise an S3 origin.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-response-names-amazons3-as-its-server")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, s3);
        const string key = "pages/index.html";
        var body = System.Text.Encoding.UTF8.GetBytes($"<p>{FidelityContext.UniqueName("srv-")}</p>");
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), ContentType = "text/html" });
        ctx.OnCleanup(Teardown(() => s3.DeleteObjectAsync(bucket, key), "NoSuchKey"));

        var (got, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectAsync(bucket, key));
        var data = await S3Fidelity.ReadBody(got);
        Ensure(data.SequenceEqual(body), $"GetObject returned {Py.Repr(data)}, expected the stored {Py.Repr(body)}");
        Ensure(got.Headers.ContentType == "text/html", $"GetObject Content-Type was {Py.Repr(got.Headers.ContentType)}");
        Ensure(
            headers.GetValueOrDefault("server") == "AmazonS3",
            $"GetObject answered with Server {Py.Repr(headers.GetValueOrDefault("server"))}, expected 'AmazonS3'; "
            + $"headers were {Py.Repr(headers.Keys.Order(StringComparer.Ordinal).ToList())}");
    }
}

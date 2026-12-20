// Translated from behavioral/s3/check_get_object_of_a_missing_key_rejected_with_server_amazons3.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-of-a-missing-key-rejected-with-server-amazons3</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectOfAMissingKeyRejectedWithServerAmazons3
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
    /// GetObject of a key the bucket never held is refused NoSuchKey with S3's exact message, and
    /// that 404 error answer carries Server: AmazonS3 just as the stored neighbour's 200 does.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-of-a-missing-key-rejected-with-server-amazons3")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, s3);
        const string key = "present.txt";
        var body = System.Text.Encoding.UTF8.GetBytes(FidelityContext.UniqueName("present-"));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        ctx.OnCleanup(Teardown(() => s3.DeleteObjectAsync(bucket, key), "NoSuchKey"));

        var (control, controlHeaders) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectAsync(bucket, key));
        var controlServer = controlHeaders.GetValueOrDefault("server");
        Ensure((await S3Fidelity.ReadBody(control)).SequenceEqual(body), "the stored neighbour did not read back its own bytes");
        Ensure(controlServer == "AmazonS3", $"the 200 answer named Server {Py.Repr(controlServer)}");

        const string missing = "absent.txt";
        var refused = await S3Fidelity.Error(
            () => s3.GetObjectAsync(bucket, missing),
            "GetObject of a key never written succeeded");
        var status = (int)refused.StatusCode;
        // The .NET SDK drops the error's Key member and the error answer's headers: read them raw.
        var (_, headers, raw) = await S3Fidelity.Send(ctx, "GET", S3Fidelity.ObjectUrl(ctx, bucket, missing));
        var err = S3Fidelity.ErrorMembers(raw);
        Ensure(
            (status, refused.Code) == (404, "NoSuchKey"),
            $"GetObject of a missing key answered {status} {Py.Repr(refused.Code)}, expected 404 NoSuchKey");
        Ensure(refused.Message == "The specified key does not exist.", $"the NoSuchKey message was {Py.Repr(refused.Message)}");
        Ensure(err.GetValueOrDefault("Key") == missing, $"the error names key {Py.Repr(err.GetValueOrDefault("Key"))}, expected {Py.Repr(missing)}");
        Ensure(
            headers.GetValueOrDefault("server") == "AmazonS3",
            $"the 404 error answer named Server {Py.Repr(headers.GetValueOrDefault("server"))}, expected 'AmazonS3'");
    }
}

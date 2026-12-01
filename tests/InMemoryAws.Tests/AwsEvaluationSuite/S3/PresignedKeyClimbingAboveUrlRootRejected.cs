// Translated from behavioral/s3/check_presigned_key_climbing_above_url_root_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.presigned-key-climbing-above-url-root-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PresignedKeyClimbingAboveUrlRootRejected
{
    private const string Check = "presigned-key-climbing-above-url-root-rejected";
    private const string Inside = "media/2024/../../clip.txt";
    private const string Climbing = "media/../../../clip.txt";

    /// <summary>
    /// S3 refuses with a bare 400 a presigned request whose ../ segments climb above the URL root,
    /// and stores literally a key whose ../ segments stay within it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-keys.html
    /// </summary>
    [Test]
    [DisplayName("s3.presigned-key-climbing-above-url-root-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // Path-style URLs carry the bucket as the first path segment, so headroom is the same everywhere.
        var s3 = ctx.S3Client(pathStyle: true);
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-dots-", s3);
        await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = Check }] });
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });

        // generate_presigned_url keeps a key's ../ segments as written (the .NET SDK's Uri would resolve them).
        string Url(string method, string key) => S3Fidelity.Presign(ctx, method, bucket, key, 300, pathStyle: true);

        var (status, _, body) = await S3Fidelity.Send(ctx, "PUT", Url("PUT", Inside), data: "inside"u8.ToArray());
        Ensure(status == 200, $"presigned PUT of {Py.Repr(Inside)} answered {status}: {S3Fidelity.Head(body, 300)}");
        (status, _, body) = await S3Fidelity.Send(ctx, "GET", Url("GET", Inside));
        Ensure(status == 200 && body.SequenceEqual("inside"u8.ToArray()), $"presigned GET of {Py.Repr(Inside)}: {status} {S3Fidelity.Head(body, 300)}");

        (status, _, body) = await S3Fidelity.Send(ctx, "PUT", Url("PUT", Climbing), data: "climbing"u8.ToArray());
        Ensure(
            status == 400 && body.Length == 0,
            $"presigned PUT of {Py.Repr(Climbing)} answered {status} {S3Fidelity.Head(body, 300)}; expected a bare 400");
        (status, _, body) = await S3Fidelity.Send(ctx, "GET", Url("GET", Climbing));
        Ensure(
            status == 400 && body.Length == 0,
            $"presigned GET of {Py.Repr(Climbing)} answered {status} {S3Fidelity.Head(body, 300)}; expected a bare 400");

        var listed = (await S3CoreFidelity.ListAllKeys(s3, bucket)).Order(StringComparer.Ordinal).ToList();
        Ensure(listed.SequenceEqual([Inside]), $"after the refused PUT the bucket lists {Py.Repr(listed)}");
    }
}

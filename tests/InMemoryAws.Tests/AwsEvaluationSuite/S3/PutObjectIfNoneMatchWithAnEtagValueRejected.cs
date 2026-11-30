// Translated from behavioral/s3/check_put_object_if_none_match_with_an_etag_value_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-if-none-match-with-an-etag-value-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectIfNoneMatchWithAnEtagValueRejected
{
    private static readonly byte[] Original = Encoding.UTF8.GetBytes("original body that a refused write must leave in place");
    private static readonly byte[] Replacement = Encoding.UTF8.GetBytes("replacement body sent under an If-None-Match ETag");

    /// <summary>
    /// PutObject's If-None-Match accepts only "*": an ETag value there is refused as unimplemented
    /// and the stored bytes stay, while "*" on a fresh key writes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-if-none-match-with-an-etag-value-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // botocore keeps the error document's Header member, which the .NET SDK drops: the client
        // reads it off each error response as it arrives.
        Dictionary<string, string>? lastError = null;
        var s3 = ctx.S3ClientBeforeSend(
            _ => Task.CompletedTask,
            afterReceive: async response =>
            {
                if ((int)response.StatusCode >= 300)
                {
                    lastError = S3Fidelity.XmlFields(await response.Content.ReadAsByteArrayAsync());
                }
            });
        var bucket = FidelityContext.UniqueName("sim2real-inmv-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 is the one Region whose CreateBucket takes no LocationConstraint.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(ctx.S3, bucket));
        const string key = "guarded/object.txt";

        // Positive control: the one value the header supports writes a key that does not exist yet.
        var etag = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Original), IfNoneMatch = "*" })).ETag;
        var stored = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(stored.AsSpan().SequenceEqual(Original), $"the If-None-Match '*' write stored {Py.Repr(stored)}");

        var error = await S3Fidelity.Error(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Replacement), IfNoneMatch = etag }),
            "expected the write to be refused, but it succeeded");
        var got = ((int)error.StatusCode, error.Code, error.Message, lastError?.GetValueOrDefault("Header"));
        var want = (501, "NotImplemented", "A header you provided implies functionality that is not implemented", "If-None-Match");
        Ensure(
            got == want,
            $"PutObject with If-None-Match set to an ETag answered ({got.Item1}, {Py.Repr(got.Code)}, {Py.Repr(got.Message)}, {Py.Repr(got.Item4)}), "
            + $"expected ({want.Item1}, {Py.Repr(want.Item2)}, {Py.Repr(want.Item3)}, {Py.Repr(want.Item4)})");

        using var after = await s3.GetObjectAsync(bucket, key);
        var afterBody = await S3Fidelity.ReadBody(after);
        Ensure(
            afterBody.AsSpan().SequenceEqual(Original) && after.ETag == etag,
            $"the refused write changed the object: body {Py.Repr(afterBody)}, ETag match {(after.ETag == etag ? "True" : "False")}");
    }
}

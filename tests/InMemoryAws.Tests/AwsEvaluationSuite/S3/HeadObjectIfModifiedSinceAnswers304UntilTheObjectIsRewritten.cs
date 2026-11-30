// Translated from behavioral/s3/check_head_object_if_modified_since_answers_304_until_the_object_is_rewritten.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-object-if-modified-since-answers-304-until-the-object-is-rewritten</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadObjectIfModifiedSinceAnswers304UntilTheObjectIsRewritten
{
    /// <summary>
    /// HeadObject with If-Modified-Since answers 304 at or after LastModified and 200 before it, a
    /// rewrite flips the old date to 200, and a false If-None-Match beside a true date still answers 304.
    /// </summary>
    [Test]
    [DisplayName("s3.head-object-if-modified-since-answers-304-until-the-object-is-rewritten")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-ims-");
        await S3Fidelity.TagBucket(s3, bucket, "head-object-if-modified-since-answers-304-until-the-object-is-rewritten");

        const string key = "site/index.html";
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "<p>first edition</p>", ContentType = "text/html" });
        var first = await s3.GetObjectMetadataAsync(bucket, key);
        var stamp = S3Fidelity.Utc(first.LastModified);
        var etag = first.ETag;
        var earlier = stamp.AddDays(-1);

        var got = await NotModified(() => Head(s3, bucket, key, stamp));
        Ensure(got == ("304", 304), $"If-Modified-Since equal to LastModified: expected ('304', 304), got {Py.Repr(got)}");

        var fresh = await Head(s3, bucket, key, earlier);
        var seen = ((int)fresh.HttpStatusCode, fresh.ETag, fresh.ContentLength);
        Ensure(seen == (200, etag, 20), $"If-Modified-Since a day earlier: expected {Py.Repr((200, etag, 20))}, got {Py.Repr(seen)}");

        // The documented precedence: If-None-Match false and If-Modified-Since true answers 304.
        got = await NotModified(() => Head(s3, bucket, key, earlier, etag));
        Ensure(got == ("304", 304), $"If-None-Match on the current ETag with an earlier date: got {Py.Repr(got)}");

        // fixed-wait: LastModified has one-second resolution, so the rewrite must land in a later second,
        // and a date one second after LastModified must already be in the past.
        await ctx.Delay(TimeSpan.FromSeconds(1.5));
        var later = stamp.AddSeconds(1);
        got = await NotModified(() => Head(s3, bucket, key, later));
        Ensure(got == ("304", 304), $"If-Modified-Since a second after LastModified: expected ('304', 304), got {Py.Repr(got)}");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = "<p>second edition, longer</p>", ContentType = "text/html" });
        var second = await s3.GetObjectMetadataAsync(bucket, key);
        var secondStamp = S3Fidelity.Utc(second.LastModified);
        Ensure(
            secondStamp > stamp && second.ETag != etag,
            $"after the rewrite LastModified {Py.Repr(secondStamp.ToString("O"))} (was {Py.Repr(stamp.ToString("O"))}), ETag {Py.Repr(second.ETag)} (was {Py.Repr(etag)})");

        var changed = await Head(s3, bucket, key, stamp);
        seen = ((int)changed.HttpStatusCode, changed.ETag, changed.ContentLength);
        var want = (200, second.ETag, 29L);
        Ensure(seen == want, $"the first LastModified after the rewrite: expected {Py.Repr(want)}, got {Py.Repr(seen)}");

        got = await NotModified(() => Head(s3, bucket, key, secondStamp));
        Ensure(got == ("304", 304), $"If-Modified-Since equal to the new LastModified: got {Py.Repr(got)}");
    }

    private static Task<GetObjectMetadataResponse> Head(IAmazonS3 s3, string bucket, string key, DateTime ifModifiedSince, string? ifNoneMatch = null) =>
        s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
        {
            BucketName = bucket,
            Key = key,
            ModifiedSinceDate = ifModifiedSince,
            EtagToNotMatch = ifNoneMatch,
        });

    /// <summary><c>_not_modified(fn)</c>: (code, status) of the error a HEAD raises; an answer with headers fails the check.</summary>
    private static async Task<(string?, int)> NotModified(Func<Task> call)
    {
        var (code, status, _) = await S3Fidelity.BotoError(call, "HeadObject answered 200, expected 304 Not Modified");
        return (code, status);
    }
}

// Translated from behavioral/s3/check_put_object_tagging_header_past_the_tag_length_limits_rejected_and_stores_no_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-tagging-header-past-the-tag-length-limits-rejected-and-stores-no-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectTaggingHeaderPastTheTagLengthLimitsRejectedAndStoresNoObject
{
    private const string Check = "put-object-tagging-header-past-the-tag-length-limits-rejected-and-stores-no-object";
    private static readonly (string? Code, string? Message) KeyTooLong = ("InvalidTag", "The TagKey you have provided is invalid");
    private static readonly (string? Code, string? Message) ValueTooLong = ("InvalidTag", "The TagValue you have provided is invalid");

    /// <summary>
    /// A PutObject whose x-amz-tagging header carries a 129-character key or a 257-character value
    /// is refused InvalidTag and stores no object; the same upload at 128 and 256 stores body and tag.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/tagging-managing.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-tagging-header-past-the-tag-length-limits-rejected-and-stores-no-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-taghdr-");

        const string onSuccess = "expected a refusal, but the call succeeded";
        var longKey = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, "long-key.txt", "refused"u8.ToArray(), (new string('k', 129), "v")), onSuccess);
        Ensure(longKey == KeyTooLong, $"a 129-character key in x-amz-tagging answered {S3Fidelity.Repr(longKey)}");
        var status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, "long-key.txt");
        Ensure(status == 404, $"the refused upload left an object behind: HeadObject answered {status}");

        var longValue = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, "long-value.txt", "refused"u8.ToArray(), ("k", new string('v', 257))), onSuccess);
        Ensure(longValue == ValueTooLong, $"a 257-character value in x-amz-tagging answered {S3Fidelity.Repr(longValue)}");
        status = await S3Fidelity.HeadObjectHttpStatus(s3, bucket, "long-value.txt");
        Ensure(status == 404, $"the refused upload left an object behind: HeadObject answered {status}");

        var body = "stored with tags at the limits"u8.ToArray();
        await S3Fidelity.PutWithInlineTags(s3, bucket, "at-limit.txt", body, (new string('k', 128), new string('v', 256)));
        using (var got = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = "at-limit.txt" }))
        {
            var read = await S3Fidelity.ReadBody(got);
            Ensure(read.AsSpan().SequenceEqual(body), $"the accepted upload reads back {Py.Repr(read)}, wrote {Py.Repr(body)}");
            Ensure(got.TagCount == 1, $"GetObject reports TagCount {Py.Repr(got.TagCount)}");
        }

        var stored = S3Fidelity.TagSetAsMap(await S3Fidelity.ReadObjectTagSet(s3, bucket, "at-limit.txt"));
        Ensure(
            Py.Equal(stored, new Dictionary<string, object?> { [new string('k', 128)] = new string('v', 256) }),
            $"the header tag was stored as keys of lengths {Py.Repr(stored.Keys.Select(k => k.Length).Order().ToList())} "
            + $"with values of {Py.Repr(stored.Values.Select(v => ((string?)v)?.Length ?? 0).Order().ToList())}");
    }
}

// Translated from behavioral/s3/check_put_object_inline_tag_set_holds_ten_and_eleven_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-inline-tag-set-holds-ten-and-eleven-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectInlineTagSetHoldsTenAndElevenRejected
{
    private const string Check = "put-object-inline-tag-set-holds-ten-and-eleven-rejected";
    private const int Limit = 10;
    private const string TooManyMessage = "Object tags cannot be greater than 10";

    /// <summary>
    /// PutObject stores an inline tag set of exactly ten tags and refuses eleven with
    /// BadRequest, writing no object, so the per-object tag limit holds on the upload itself.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/object-tagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-inline-tag-set-holds-ten-and-eleven-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-tagcap-");

        const string atLimitKey = "uploads/ten-tags.txt";
        var (header, wanted) = TagHeader(Limit, "kept");
        await S3Fidelity.PutWithInlineTags(s3, bucket, atLimitKey, "ten tags ride along"u8.ToArray(), header);
        var stored = await S3Fidelity.ReadObjectTagSet(s3, bucket, atLimitKey);
        var storedMap = S3Fidelity.TagSetAsMap(stored);
        Ensure(
            stored.Count == Limit && Py.Equal(storedMap, wanted),
            $"an upload carrying {Limit} inline tags stored {stored.Count} tags {Py.Repr(storedMap)}; expected {Py.Repr(wanted)}");
        using (var body = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = atLimitKey }))
        {
            Ensure(body.TagCount == Limit, $"GetObject reports TagCount {Py.Repr(body.TagCount)} for the ten-tag object");
        }

        const string overKey = "uploads/eleven-tags.txt";
        (header, _) = TagHeader(Limit + 1, "dropped");
        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutWithInlineTags(s3, bucket, overKey, "one tag too many"u8.ToArray(), header),
            "the request was accepted, expected a refusal");
        (string?, string?) want = ("BadRequest", TooManyMessage);
        Ensure(
            (code, message) == want,
            $"an upload carrying {Limit + 1} inline tags was refused with {S3Fidelity.Repr((code, message))}; expected {S3Fidelity.Repr(want)}");
        var missing = (await S3Fidelity.HeadError(s3, bucket, overKey, "object exists")).Code;
        Ensure(missing == "404", $"HeadObject on the refused key answered {Py.Repr(missing)}, expected '404'");

        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket, "uploads/");
        Ensure(listed.SequenceEqual([atLimitKey]), $"the bucket lists {Py.Repr(listed)} under uploads/; only the ten-tag upload should exist");
        var still = await S3Fidelity.ReadObjectTagSet(s3, bucket, atLimitKey);
        Ensure(Py.Equal(S3Fidelity.TagSetAsMap(still), wanted), $"the refused upload disturbed the stored ten-tag set: {Py.Repr(S3Fidelity.TagSetAsDicts(still))}");
    }

    /// <summary><c>_tag_header(count, flavour)</c>: <paramref name="count"/> distinct keys, and the set they encode.</summary>
    private static ((string Key, string Value)[] Header, Dictionary<string, object?> Pairs) TagHeader(int count, string flavour)
    {
        var pairs = Enumerable.Range(0, count).Select(i => ($"attr-{i:00}", $"{flavour}-{i}")).ToArray();
        return (pairs, pairs.ToDictionary(p => p.Item1, p => (object?)p.Item2, StringComparer.Ordinal));
    }
}

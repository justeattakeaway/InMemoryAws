// Translated from behavioral/s3/check_put_object_if_match_on_an_etag_replaced_by_new_content_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-if-match-on-an-etag-replaced-by-new-content-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectIfMatchOnAnEtagReplacedByNewContentRejected
{
    private const string Check = "put-object-if-match-on-an-etag-replaced-by-new-content-rejected";
    private static readonly byte[] Original = "inventory snapshot: 12 crates\n"u8.ToArray();
    private static readonly byte[] Changed = "inventory snapshot: 15 crates\n"u8.ToArray();
    private static readonly byte[] Late = "inventory snapshot: written by a stale reader\n"u8.ToArray();
    private static readonly byte[] Fresh = "inventory snapshot: written by a current reader\n"u8.ToArray();

    /// <summary>
    /// If-Match on PutObject compares content ETags: a metadata-only rewrite keeps a reader's ETag
    /// valid, but once the bytes change that ETag is refused with PreconditionFailed (412).
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/conditional-writes.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-if-match-on-an-etag-replaced-by-new-content-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-ifmatch-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "stock/snapshot.txt";

        var etag = (await s3.PutObjectAsync(Put(bucket, key, Original, null, "scanner"))).ETag;
        Ensure(
            etag.Length == 34 && etag.StartsWith('"') && etag.EndsWith('"'),
            $"PutObject returned an ETag of unexpected shape {Py.Repr(etag)}");

        // Same bytes, new metadata, conditioned on the ETag the reader holds: accepted.
        var relabel = await s3.PutObjectAsync(Put(bucket, key, Original, etag, "audit"));
        Ensure(relabel.ETag == etag, $"a metadata-only conditional rewrite returned ETag {Py.Repr(relabel.ETag)}, not {Py.Repr(etag)}");

        var changed = (await s3.PutObjectAsync(Put(bucket, key, Changed, etag, "audit"))).ETag;
        Ensure(changed != etag, $"new bytes kept the ETag {Py.Repr(etag)}");

        var got = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(Put(bucket, key, Late, etag, null)),
            "expected the write to be refused, but it succeeded");
        var want = ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold");
        Ensure(got == want, $"PutObject If-Match on a replaced ETag answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");

        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            var state = (await S3Fidelity.ReadBody(current), current.ETag, S3Fidelity.UserMetadata(current.Metadata));
            Ensure(
                Py.Equal(state, (Changed, changed, new Dictionary<string, string> { ["source"] = "audit" })),
                $"after the refused write the object is {Py.Repr(state)}");
        }

        var fresh = (await s3.PutObjectAsync(Put(bucket, key, Fresh, changed, null))).ETag;
        using var final = await s3.GetObjectAsync(bucket, key);
        var served = (await S3Fidelity.ReadBody(final), final.ETag);
        Ensure(Py.Equal(served, (Fresh, fresh)), $"after the write conditioned on the current ETag GetObject served {Py.Repr(served)}");
    }

    private static PutObjectRequest Put(string bucket, string key, byte[] body, string? ifMatch, string? source)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), IfMatch = ifMatch };
        if (source is not null)
        {
            request.Metadata.Add("source", source);
        }

        return request;
    }
}

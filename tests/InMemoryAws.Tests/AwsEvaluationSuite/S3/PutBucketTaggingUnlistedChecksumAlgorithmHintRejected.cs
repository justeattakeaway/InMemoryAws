// Translated from behavioral/s3/check_put_bucket_tagging_unlisted_checksum_algorithm_hint_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-tagging-unlisted-checksum-algorithm-hint-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketTaggingUnlistedChecksumAlgorithmHintRejected
{
    private const string Check = "put-bucket-tagging-unlisted-checksum-algorithm-hint-rejected";
    private const string Algo = "x-amz-sdk-checksum-algorithm";

    /// <summary>
    /// PutBucketTagging whose checksum algorithm header is not a supported algorithm is refused with
    /// a valid CRC32 beside it and adds no tags; the same tag set sent as CRC32 is stored.
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-tagging-unlisted-checksum-algorithm-hint-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // _tag_bucket: before-sign.s3.PutBucketTagging swaps the algorithm header for `algorithm`;
        // what goes out is captured as (hint, crc32 present).
        string? algorithm = null;
        List<(string? Hint, bool Crc)> outgoing = [];
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (algorithm is not null && request.OriginalRequest is PutBucketTaggingRequest)
            {
                S3Fidelity.SetRequestHeader(request, Algo, algorithm);
                outgoing.Add((S3Fidelity.RequestHeader(request, Algo), S3Fidelity.RequestHeader(request, "x-amz-checksum-crc32") is not null));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3tka-", client: s3);

        async Task TagBucket(List<Tag> tagSet, string hint)
        {
            algorithm = hint;
            try
            {
                await s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = tagSet, ChecksumAlgorithm = ChecksumAlgorithm.CRC32 });
            }
            finally
            {
                algorithm = null;
            }
        }

        var untagged = (404, "NoSuchTagSet", "The TagSet does not exist");
        var got = await Rejected(() => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }));
        Ensure(got == untagged, $"a new bucket's tagging read answered {got}");

        List<Tag> tagSet = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "tier", Value = "archive" }];
        got = await Rejected(() => TagBucket(tagSet, "CRC128"));
        Ensure(outgoing.SequenceEqual([("CRC128", true)]), $"the tagging write went out as {Show(outgoing)}");
        Ensure(got == (400, "InvalidRequest", "Value for x-amz-sdk-checksum-algorithm header is invalid."),
            $"an unsupported checksum algorithm on PutBucketTagging answered {got}");
        got = await Rejected(() => s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket }));
        Ensure(got == untagged, $"the tagging read after the refusal answered {got}");

        outgoing.Clear();
        await TagBucket(tagSet, "CRC32");
        Ensure(outgoing.SequenceEqual([("CRC32", true)]), $"the tagging write went out as {Show(outgoing)}");
        var stored = (await s3.GetBucketTaggingAsync(new GetBucketTaggingRequest { BucketName = bucket })).TagSet.OrderBy(t => t.Key, StringComparer.Ordinal).ToList();
        Ensure(stored.Select(t => (t.Key, t.Value)).SequenceEqual(tagSet.Select(t => (t.Key, t.Value))),
            $"after the CRC32 write the bucket's tag set is {Py.Repr(S3Fidelity.TagSetAsDicts(stored))}");
    }

    private static string Show(List<(string? Hint, bool Crc)> sent) =>
        "[" + string.Join(", ", sent.Select(s => $"({Py.Repr(s.Hint)}, {(s.Crc ? "True" : "False")})")) + "]";

    /// <summary>The (status, code, message) that refuses fn; raises when fn is accepted.</summary>
    private static async Task<(int, string?, string?)> Rejected(Func<Task> fn)
    {
        var error = await S3Fidelity.Error(fn, "the call should have been refused; it returned");
        return ((int)error.StatusCode, error.Code, error.Message);
    }
}

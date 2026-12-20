// Translated from behavioral/s3/check_upload_part_copy_from_a_tagged_source_completes_with_an_empty_tag_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-copy-from-a-tagged-source-completes-with-an-empty-tag-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartCopyFromATaggedSourceCompletesWithAnEmptyTagSet
{
    private const string Check = "upload-part-copy-from-a-tagged-source-completes-with-an-empty-tag-set";

    private static readonly string SourceTags = Py.Repr(new[] { ("owner", "etl"), ("stage", "raw") });

    private static byte[] Payload => [.. Enumerable.Repeat("ledger rows 0001-0400\n"u8.ToArray(), 64).SelectMany(b => b)];

    /// <summary>
    /// An object assembled by UploadPartCopy from a tagged source carries the source's bytes but
    /// no tags, so GetObjectTagging returns an empty TagSet, while CopyObject keeps the source's tags.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UploadPartCopy.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-copy-from-a-tagged-source-completes-with-an-empty-tag-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-upcopy-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "source.csv",
            InputStream = new MemoryStream(Payload),
            TagSet = [new Tag { Key = "stage", Value = "raw" }, new Tag { Key = "owner", Value = "etl" }],
        });
        Ensure(await TagPairs(s3, bucket, "source.csv") == SourceTags, "the source lost its upload tags");

        const string dest = "assembled.csv";
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = dest })).UploadId;
        ctx.OnCleanup(() => AbortUpload(s3, bucket, dest, uploadId));
        var part = await s3.CopyPartAsync(new CopyPartRequest
        {
            SourceBucket = bucket,
            SourceKey = "source.csv",
            DestinationBucket = bucket,
            DestinationKey = dest,
            UploadId = uploadId,
            PartNumber = 1,
        });
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = dest,
            UploadId = uploadId,
            PartETags = [new PartETag(1, part.ETag)],
        });

        var assembled = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = dest })).Tagging ?? [];
        Ensure(assembled.Count == 0, $"the assembled object has tags {Py.Repr(assembled.Select(t => (t.Key, t.Value)).ToList())}, expected an empty TagSet");
        using (var got = await s3.GetObjectAsync(bucket, dest))
        {
            Ensure(got.TagCount is null or 0 && !got.Headers.Keys.Contains("x-amz-tagging-count"), $"GetObject reported TagCount {Py.Repr(got.TagCount)} for no tags");
            Ensure((await S3Fidelity.ReadBody(got)).SequenceEqual(Payload), "the assembled object does not hold the source's bytes");
        }

        await s3.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = "source.csv", DestinationBucket = bucket, DestinationKey = "copied.csv" });
        var copied = await TagPairs(s3, bucket, "copied.csv");
        Ensure(copied == SourceTags, $"CopyObject gave tags {copied}, expected the source's");
        var after = await TagPairs(s3, bucket, "source.csv");
        Ensure(after == SourceTags, $"the source's tags became {after}");
    }

    /// <summary><c>_tag_pairs(s3, bucket, key)</c>: the object's (Key, Value) set, shown sorted.</summary>
    private static async Task<string> TagPairs(AmazonS3Client s3, string bucket, string key) =>
        Py.Repr((await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging
            .Select(t => (t.Key, t.Value))
            .Order()
            .ToList());

    private static async Task AbortUpload(AmazonS3Client s3, string bucket, string key, string uploadId)
    {
        try
        {
            await s3.AbortMultipartUploadAsync(bucket, key, uploadId);
        }
        catch (AmazonS3Exception e) when (e.ErrorCode is "NoSuchUpload" or "NoSuchBucket")
        {
        }
    }
}

// Translated from behavioral/s3/check_head_object_of_a_key_with_only_an_open_multipart_upload_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-object-of-a-key-with-only-an-open-multipart-upload-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadObjectOfAKeyWithOnlyAnOpenMultipartUploadRejected
{
    private const string Check = "head-object-of-a-key-with-only-an-open-multipart-upload-rejected";
    private const string Accepted = "expected a refusal, the call succeeded";
    private static readonly byte[] Part = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("quarterly-ledger-part-one;", 40)));
    private static readonly (string? Code, int Status, string? Message) HeadMissing = ("404", 404, "Not Found");

    /// <summary><c>_open_uploads</c>: the open upload ids on the key, read until the new upload lists (bounded).</summary>
    private static async Task<List<string>> OpenUploads(IAmazonS3 s3, string bucket, string key, string uploadId)
    {
        List<string> ids = [];
        for (var attempt = 0; attempt < 10; attempt++)
        {
            ids = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key);
            if (ids.Contains(uploadId))
            {
                return ids;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        return ids;
    }

    /// <summary>
    /// A key whose only bytes sit in an open multipart upload is not an object: HEAD answers 404
    /// and GET NoSuchKey until the upload completes, then HEAD serves the assembled part.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_HeadObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.head-object-of-a-key-with-only-an-open-multipart-upload-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-mpuhead-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string key = "ledgers/q3/summary.csv";
        const string sibling = "ledgers/q3/index.txt";
        await S3BucketCompare.Put(s3, bucket, sibling, "index"u8.ToArray());
        var siblingHead = await s3.GetObjectMetadataAsync(bucket, sibling);
        Ensure(siblingHead.ContentLength == "index".Length, $"HEAD of a written sibling reported length {siblingHead.ContentLength}, expected 5");

        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        Ensure(!string.IsNullOrWhiteSpace(uploadId), $"UploadId was {Py.Repr(uploadId)}");
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, Part);

        var got = await S3Fidelity.BotoError(() => s3.GetObjectMetadataAsync(bucket, key), Accepted);
        Ensure(got == HeadMissing, $"HEAD of a key with only an open upload gave {S3Fidelity.Repr(got)}");
        got = await S3Fidelity.BotoError(() => s3.GetObjectAsync(bucket, key), Accepted);
        Ensure(got == ("NoSuchKey", 404, "The specified key does not exist."), $"GET of a key with only an open upload gave {S3Fidelity.Repr(got)}");
        var names = S3Fidelity.SortedKeys(await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "ledgers/q3/" }));
        Ensure(names.SequenceEqual([sibling]), $"the listing under the prefix held {Py.Repr(names)}, expected only the sibling");
        var openIds = await OpenUploads(s3, bucket, key, uploadId);
        Ensure(openIds.SequenceEqual([uploadId]), $"open uploads on the key were {openIds.Count}, expected the one");

        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(head.ContentLength == Part.Length, $"HEAD after completion reported length {head.ContentLength}, expected {Part.Length}");
        Ensure(
            head.ETag.Trim('"').EndsWith("-1", StringComparison.Ordinal),
            $"HEAD after completion carried ETag {Py.Repr(head.ETag)}, expected a one-part multipart ETag");
        var part = await S3Fidelity.HeadObject(s3, bucket, key, r => r.PartNumber = 1);
        Ensure(part.PartsCount == 1, $"HEAD of part 1 reported PartsCount {Py.Repr(part.PartsCount)}");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.SequenceEqual(Part), $"GET after completion returned {body.Length} bytes, not the uploaded part");

        await s3.DeleteObjectAsync(bucket, key);
        got = await S3Fidelity.BotoError(() => s3.GetObjectMetadataAsync(bucket, key), Accepted);
        Ensure(got == HeadMissing, $"HEAD after the object was deleted gave {S3Fidelity.Repr(got)}");
    }
}

// Translated from behavioral/s3/check_create_multipart_upload_over_length_tag_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-over-length-tag-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadOverLengthTagKeyRejected
{
    private const int KeyLimit = 128;

    /// <summary>
    /// CreateMultipartUpload whose x-amz-tagging carries a 129-character key is refused InvalidTag
    /// and opens no upload; a 128-character key opens one whose completed object carries that tag.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-over-length-tag-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpu-tagkey-");
        const string key = "exports/batch-0001.dat";

        Task<InitiateMultipartUploadResponse> Start(string tagKey) => s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            TagSet = [new Tag { Key = tagKey, Value = "on" }],
        });

        var tooLong = new string('t', KeyLimit + 1);
        var got = await S3Fidelity.ErrorWithStatus(() => Start(tooLong), "the request should have been refused but returned");
        var keyInvalid = ("InvalidTag", "The TagKey you have provided is invalid", 400);
        Ensure(
            (got.Code, got.Message, got.Status) == keyInvalid,
            $"a {KeyLimit + 1}-character tag key gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(keyInvalid)}");
        Ensure((await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key)).Count == 0, "the refused request left an upload in progress");

        var atLimit = new string('t', KeyLimit);
        var uploadId = (await Start(atLimit)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var open = await S3Fidelity.OpenUploadIdsOnKey(s3, bucket, key);
        Ensure(open.SequenceEqual([uploadId]), $"the accepted upload is not the one in progress: {Py.Repr(open)}");
        var content = "row-1\nrow-2\n"u8.ToArray();
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, content);
        await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag));
        var tagSet = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [];
        Ensure(
            tagSet.Select(t => (t.Key, t.Value)).SequenceEqual([(atLimit, "on")]),
            $"the completed object's tag set is {Py.Repr(tagSet.Select(t => (t.Key, t.Value)).ToList())}, expected one {KeyLimit}-character key");
        var body = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(body.AsSpan().SequenceEqual(content), $"the completed object's bytes are {Py.Repr(body)}");
    }
}

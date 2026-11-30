// Translated from behavioral/s3/check_complete_multipart_rejected_for_unknown_part_keeps_the_existing_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-rejected-for-unknown-part-keeps-the-existing-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartRejectedForUnknownPartKeepsTheExistingObject
{
    private const string Check = "complete-multipart-rejected-for-unknown-part-keeps-the-existing-object";
    private const int PartSize = 5 * 1024 * 1024;

    private static readonly (string?, string?) InvalidPart = (
        "InvalidPart",
        "One or more of the specified parts could not be found.  The part may not have been "
        + "uploaded, or the specified entity tag may not match the part's entity tag.");

    /// <summary>
    /// A CompleteMultipartUpload naming a part ETag never uploaded is refused InvalidPart: the
    /// object already at the key keeps its bytes, the upload and its parts stay open, and the
    /// corrected request then replaces the object with the assembled parts.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-rejected-for-unknown-part-keeps-the-existing-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpukeep-");
        const string key = "exports/archive.bin";
        var original = "nightly export, generation 1\n"u8.ToArray();
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(original) });

        var first = S3Fidelity.Repeat('\x11', PartSize);
        var second = S3Fidelity.Repeat('\x22', 4096);
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key })).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var etag1 = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 1, first);
        var etag2 = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, 2, second);

        // The MD5 of bytes that were never uploaded as part 2.
        var stranger = "\"" + S3Fidelity.Md5Hex(S3Fidelity.Repeat('\x33', 4096)) + "\"";
        Ensure(stranger != etag2, "the substitute ETag collided with the uploaded part's ETag");
        var got = await S3Fidelity.ClientError(
            () => S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag1), S3Fidelity.Part(2, stranger)),
            "expected the call to be refused, but it succeeded");
        Ensure(got == InvalidPart, $"completing with an unknown part ETag gave {S3Fidelity.Repr(got)}");

        using (var current = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(current);
            Ensure(
                body.AsSpan().SequenceEqual(original),
                $"after the refused completion the key holds {body.Length} bytes, not the {original.Length}-byte object written before it");
            Ensure(current.ETag == put.ETag, "the refused completion changed the object's ETag");
        }

        var uploads = await S3Fidelity.OpenUploads(s3, bucket, key);
        Ensure(uploads.ContainsKey(uploadId), $"the refused completion closed the upload; {uploads.Count} upload(s) remain listed");
        var seen = await S3Fidelity.ListedPartSizes(s3, bucket, key, uploadId);
        Ensure(
            seen.SequenceEqual([((int?)1, etag1, (long?)PartSize), ((int?)2, etag2, (long?)second.Length)]),
            $"the open upload's parts after the refusal were {Py.Repr(seen)}");

        // Positive control: the same upload completes once the uploaded ETag is named.
        var done = await S3Fidelity.Complete(s3, bucket, key, uploadId, S3Fidelity.Part(1, etag1), S3Fidelity.Part(2, etag2));
        using (var assembled = await s3.GetObjectAsync(bucket, key))
        {
            var data = await S3Fidelity.ReadBody(assembled);
            Ensure(
                data.AsSpan().SequenceEqual([.. first, .. second]),
                $"the assembled object holds {data.Length} bytes, expected {first.Length + second.Length} in part order");
            Ensure(
                assembled.ETag == done.ETag && done.ETag != put.ETag,
                "the object read after completion does not carry the completion's new ETag");
        }

        Ensure(!(await S3Fidelity.OpenUploads(s3, bucket, key)).ContainsKey(uploadId), "the completed upload is still listed");
    }
}

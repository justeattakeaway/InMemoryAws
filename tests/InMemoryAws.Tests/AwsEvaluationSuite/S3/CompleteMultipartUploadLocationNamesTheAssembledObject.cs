// Translated from behavioral/s3/check_complete_multipart_upload_location_names_the_assembled_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-upload-location-names-the-assembled-object</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartUploadLocationNamesTheAssembledObject
{
    private const string Key = "archive/two parts/assembled.bin";

    /// <summary>
    /// CompleteMultipartUpload returns a Location URL naming the bucket and the form-encoded key of
    /// the object it assembled, which then reads back at that key with both parts' bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-upload-location-names-the-assembled-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var partOne = S3Fidelity.Repeat('a', 5 * 1024 * 1024);
        var partTwo = "tail of the assembled object"u8.ToArray();
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mpuloc-");
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId;
        var parts = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, partOne), (2, partTwo) })
        {
            parts.Add(S3Fidelity.Part(number, await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, number, body)));
        }

        var done = await S3Fidelity.Complete(s3, bucket, Key, uploadId, [.. parts]);
        Ensure(done.BucketName == bucket, $"CompleteMultipartUpload named bucket {Py.Repr(done.BucketName)}");
        Ensure(done.Key == Key, $"CompleteMultipartUpload named key {Py.Repr(done.Key)}");
        var location = done.Location;
        Ensure(location is not null, "CompleteMultipartUpload returned no Location");
        // quote_plus(key): every reserved character but the space percent-encoded, the space as '+'.
        var problem = S3Fidelity.PublishedObjectUrlMismatch(
            location, bucket, Regex.Escape("/" + S3Fidelity.Quote(Key, string.Empty).Replace("%20", "+", StringComparison.Ordinal)));
        Ensure(problem is null, $"Location {Py.Repr(location)} does not name the object: {problem}");

        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        var size = partOne.Length + partTwo.Length;
        Ensure(head.ContentLength == size, $"assembled object is {head.ContentLength} bytes, not {size}");
        Ensure(head.ETag == done.ETag, $"HeadObject ETag {Py.Repr(head.ETag)} != {Py.Repr(done.ETag)}");
        Ensure(head.ETag.Trim('"').EndsWith("-2", StringComparison.Ordinal), $"assembled ETag {Py.Repr(head.ETag)} lacks '-2'");
        var read = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(read.AsSpan(0, partOne.Length).SequenceEqual(partOne), "the first part's bytes do not read back as uploaded");
        Ensure(read.AsSpan(partOne.Length).SequenceEqual(partTwo), $"bytes after part one read {Py.Repr(read[partOne.Length..])}");

        // The completed upload is consumed: its parts can no longer be listed.
        var gone = await S3Fidelity.ClientError(
            () => s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = Key, UploadId = uploadId }),
            "the call was expected to be refused, but returned");
        Ensure(gone == ("NoSuchUpload", S3Fidelity.NoSuchUploadMessage), $"ListParts on the completed upload answered {S3Fidelity.Repr(gone)}");
    }
}

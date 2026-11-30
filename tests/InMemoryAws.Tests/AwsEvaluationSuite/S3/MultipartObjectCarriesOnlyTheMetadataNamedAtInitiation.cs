// Translated from behavioral/s3/check_multipart_object_carries_only_the_metadata_named_at_initiation.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-object-carries-only-the-metadata-named-at-initiation</summary>
[Category("AwsEvaluationSuite")]
public sealed class MultipartObjectCarriesOnlyTheMetadataNamedAtInitiation
{
    private const string Check = "multipart-object-carries-only-the-metadata-named-at-initiation";

    /// <summary>
    /// A multipart object takes its user metadata and content headers from CreateMultipartUpload
    /// alone; a later upload of the same key that names none leaves the new version without them.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-object-carries-only-the-metadata-named-at-initiation")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var partOne = S3Fidelity.Repeat('m', 5 * 1024 * 1024);
        var partTwo = S3Fidelity.RepeatText("tail-of-the-object\n", 64);
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpmd-");
        await S3Fidelity.PutVersioning(s3, bucket, "Enabled");
        const string key = "exports/batch.csv";
        var metadata = new Dictionary<string, string> { ["pipeline-stage"] = "final", ["row-count"] = "1088" };

        var initiation = new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ContentType = "text/csv",
        };
        initiation.Headers.ContentDisposition = "attachment; filename=\"batch.csv\"";
        foreach (var (name, value) in metadata)
        {
            initiation.Metadata.Add(name, value);
        }

        await Upload(initiation);
        var first = await s3.GetObjectMetadataAsync(bucket, key);
        var firstMetadata = S3Fidelity.UserMetadata(first.Metadata);
        Ensure(Py.Equal(firstMetadata, metadata), $"the completed object's user metadata is {Py.Repr(firstMetadata)}, expected {Py.Repr(metadata)}");
        Ensure(first.Headers.ContentType == "text/csv", $"ContentType is {Py.Repr(first.Headers.ContentType)}");
        Ensure(first.Headers.ContentDisposition == "attachment; filename=\"batch.csv\"", $"ContentDisposition is {Py.Repr(first.Headers.ContentDisposition)}");
        Ensure(first.ContentLength == partOne.Length + partTwo.Length, $"ContentLength is {first.ContentLength}");

        // boto3 sends no Content-Type where none is named; the .NET SDK sends one it guesses from the
        // key's extension, so this upload is started by a client that drops it.
        var bare = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is InitiateMultipartUploadRequest)
            {
                S3Fidelity.SetRequestHeader(request, "Content-Type", null);
            }
        });
        await Upload(new InitiateMultipartUploadRequest { BucketName = bucket, Key = key }, bare);
        var second = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(second.VersionId != first.VersionId, "the second upload did not add a version");
        var secondMetadata = S3Fidelity.UserMetadata(second.Metadata);
        Ensure(secondMetadata.Count == 0, $"an upload initiated with no metadata carries {Py.Repr(secondMetadata)}");
        Ensure(second.Headers.ContentType == "binary/octet-stream", $"an upload initiated with no ContentType stored {Py.Repr(second.Headers.ContentType)}");
        Ensure(second.Headers.ContentDisposition is null, $"an upload initiated with no ContentDisposition stored {Py.Repr(second.Headers.ContentDisposition)}");

        using var earlier = await s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = first.VersionId });
        var body = await S3Fidelity.ReadBody(earlier);
        Ensure(
            SHA256.HashData(body).AsSpan().SequenceEqual(SHA256.HashData([.. partOne, .. partTwo])),
            $"the first version's body ({body.Length} bytes) is not the two parts joined");
        var earlierMetadata = S3Fidelity.UserMetadata(earlier.Metadata);
        Ensure(Py.Equal(earlierMetadata, metadata), $"the first version's metadata changed to {Py.Repr(earlierMetadata)} after the second upload");

        // Run a two-part upload of the fixed body; return the completed object's ETag.
        async Task<string> Upload(InitiateMultipartUploadRequest request, Amazon.S3.IAmazonS3? initiator = null)
        {
            var uploadId = (await (initiator ?? s3).InitiateMultipartUploadAsync(request)).UploadId;
            var parts = new List<PartETag>();
            foreach (var (number, chunk) in new[] { (1, partOne), (2, partTwo) })
            {
                parts.Add(S3Fidelity.Part(number, await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, chunk)));
            }

            return (await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. parts])).ETag;
        }
    }
}

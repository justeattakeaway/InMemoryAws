// Translated from behavioral/s3/check_multipart_upload_carries_its_initiation_metadata_onto_the_completed_object.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.multipart-upload-carries-its-initiation-metadata-onto-the-completed-object</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class MultipartUploadCarriesItsInitiationMetadataOntoTheCompletedObject
{
    private const string Check = "multipart-upload-carries-its-initiation-metadata-onto-the-completed-object";

    [GeneratedRegex("^\"[0-9a-f]{32}\"$")]
    private static partial Regex PartEtag();

    [GeneratedRegex("^\"[0-9a-f]{32}-2\"$")]
    private static partial Regex TwoPartEtag();

    /// <summary>
    /// User metadata, content headers and tags given when a multipart upload starts are on the object
    /// CompleteMultipartUpload assembles, as HeadObject, GetObject and GetObjectTagging read it.
    /// </summary>
    [Test]
    [DisplayName("s3.multipart-upload-carries-its-initiation-metadata-onto-the-completed-object")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var partOne = S3Fidelity.RepeatText("ab", 5 * 1024 * 1024 / 2); // exactly 5 MiB: the minimum for a non-final part
        var partTwo = "final segment of the assembled object\n"u8.ToArray();
        var meta = new Dictionary<string, string> { ["stage"] = "assembled", ["batch-number"] = "42" };
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpmeta-");
        const string key = "reports/assembled.csv";

        var request = new InitiateMultipartUploadRequest
        {
            BucketName = bucket,
            Key = key,
            ContentType = "text/csv",
            TagSet = [new Tag { Key = "team", Value = "ledger" }, new Tag { Key = "tier", Value = "gold" }],
        };
        request.Headers.ContentDisposition = "attachment; filename=\"assembled.csv\"";
        request.Headers.CacheControl = "max-age=120";
        request.Headers["Content-Language"] = "en-GB";
        foreach (var (name, value) in meta)
        {
            request.Metadata.Add(name, value);
        }

        var uploadId = (await s3.InitiateMultipartUploadAsync(request)).UploadId;
        if (uploadId is not { Length: > 0 })
        {
            throw Fail($"CreateMultipartUpload answered UploadId of length {uploadId?.Length ?? 0}, expected a non-empty string");
        }

        ctx.OnCleanup(S3Fidelity.AbortUnlessGone(s3, bucket, key, uploadId));
        var parts = new List<PartETag>();
        foreach (var (number, body) in new[] { (1, partOne), (2, partTwo) })
        {
            var etag = await S3Fidelity.UploadPartETag(s3, bucket, key, uploadId, number, body);
            Ensure(PartEtag().IsMatch(etag), $"UploadPart {number} answered ETag {Py.Repr(etag)}, expected a quoted 32-digit hex digest");
            parts.Add(S3Fidelity.Part(number, etag));
        }

        var completed = await S3Fidelity.Complete(s3, bucket, key, uploadId, [.. parts]);
        Ensure(
            TwoPartEtag().IsMatch(completed.ETag ?? string.Empty),
            $"CompleteMultipartUpload answered ETag {Py.Repr(completed.ETag)}, expected the multipart form of a quoted hex digest suffixed -2");

        var head = await s3.GetObjectMetadataAsync(bucket, key);
        var headMeta = S3Fidelity.UserMetadata(head.Metadata);
        Ensure(Py.Equal(headMeta, meta), $"HeadObject user metadata is {Py.Repr(headMeta)}, expected {Py.Repr(meta)}");
        var headers = new Dictionary<string, string?>
        {
            ["ContentType"] = head.Headers.ContentType,
            ["ContentDisposition"] = head.Headers.ContentDisposition,
            ["CacheControl"] = head.Headers.CacheControl,
            ["ContentLanguage"] = head.Headers["Content-Language"],
        };
        var expectedHeaders = new Dictionary<string, string?>
        {
            ["ContentType"] = "text/csv",
            ["ContentDisposition"] = "attachment; filename=\"assembled.csv\"",
            ["CacheControl"] = "max-age=120",
            ["ContentLanguage"] = "en-GB",
        };
        Ensure(Py.Equal(headers, expectedHeaders), $"HeadObject content headers are {Py.Repr(headers)}, expected {Py.Repr(expectedHeaders)}");
        var wantLen = partOne.Length + partTwo.Length;
        Ensure(head.ContentLength == wantLen, $"HeadObject reports length {head.ContentLength}, expected {wantLen}");

        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(
                SHA256.HashData(body).AsSpan().SequenceEqual(SHA256.HashData([.. partOne, .. partTwo])),
                $"GetObject returned {body.Length} bytes that are not the two parts in order");
            var gotMeta = S3Fidelity.UserMetadata(got.Metadata);
            Ensure(Py.Equal(gotMeta, meta), $"GetObject user metadata is {Py.Repr(gotMeta)}, expected {Py.Repr(meta)}");
        }

        var tagSet = (await s3.GetObjectTaggingAsync(new GetObjectTaggingRequest { BucketName = bucket, Key = key })).Tagging ?? [];
        var tagsRead = tagSet.ToDictionary(t => t.Key, t => t.Value);
        Ensure(
            Py.Equal(tagsRead, new Dictionary<string, string> { ["team"] = "ledger", ["tier"] = "gold" }),
            $"GetObjectTagging returned {Py.Repr(tagsRead)}, expected the tags given at initiation");
        var pending = (await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket })).MultipartUploads ?? [];
        Ensure(pending.All(u => u.UploadId != uploadId), "the completed upload is still listed as in progress");
    }
}

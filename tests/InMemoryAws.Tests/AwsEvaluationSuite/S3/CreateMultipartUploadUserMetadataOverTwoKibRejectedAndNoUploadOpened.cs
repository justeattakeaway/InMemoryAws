// Translated from behavioral/s3/check_create_multipart_upload_user_metadata_over_two_kib_rejected_and_no_upload_opened.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-multipart-upload-user-metadata-over-two-kib-rejected-and-no-upload-opened</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateMultipartUploadUserMetadataOverTwoKibRejectedAndNoUploadOpened
{
    private const int MaxBytes = 2048;
    private const string Refused = "Your metadata headers exceed the maximum allowed metadata size";

    /// <summary>
    /// CreateMultipartUpload holds user metadata to 2 KB of key and value bytes: at the limit the
    /// completed object carries it, one byte over is MetadataTooLarge and no upload is opened.
    /// </summary>
    [Test]
    [DisplayName("s3.create-multipart-upload-user-metadata-over-two-kib-rejected-and-no-upload-opened")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-mdmpu-");

        // One entry: a 4-byte key and a value padded so the pair totals the limit.
        var fitting = new string('m', MaxBytes - 4);
        var started = new InitiateMultipartUploadRequest { BucketName = bucket, Key = "fits/archive.bin" };
        started.Metadata.Add("note", fitting);
        var uploadId = (await s3.InitiateMultipartUploadAsync(started)).UploadId;
        var payload = "single final part of a multipart upload\n"u8.ToArray();
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, "fits/archive.bin", uploadId, 1, payload);
        await S3Fidelity.Complete(s3, bucket, "fits/archive.bin", uploadId, new PartETag(1, etag));
        var head = await s3.GetObjectMetadataAsync(bucket, "fits/archive.bin");
        var metadata = head.Metadata.Keys.ToDictionary(k => k.StartsWith("x-amz-meta-", StringComparison.Ordinal) ? k["x-amz-meta-".Length..] : k, k => head.Metadata[k], StringComparer.Ordinal);
        Ensure(
            metadata.Count == 1 && metadata.GetValueOrDefault("note") == fitting,
            $"the completed object carries metadata keys {Py.Repr(metadata.Keys.Order(StringComparer.Ordinal).ToList())} with lengths " +
            $"{{{string.Join(", ", metadata.Select(m => $"{Py.Repr(m.Key)}: {m.Value.Length}"))}}}, not the {MaxBytes}-byte entry");
        var body = await S3Fidelity.GetBytes(s3, bucket, "fits/archive.bin");
        Ensure(body.SequenceEqual(payload), $"completed object holds {body.Length} bytes, not the uploaded part");

        var oversized = new string('m', MaxBytes - 3);
        var refused = new InitiateMultipartUploadRequest { BucketName = bucket, Key = "over/archive.bin" };
        refused.Metadata.Add("note", oversized);
        var (code, message) = await S3Fidelity.ErrorPair(() => s3.InitiateMultipartUploadAsync(refused), "the call was expected to be refused, yet it returned a response");
        Ensure((code, message) == ("MetadataTooLarge", Refused), $"{MaxBytes + 1} bytes of metadata drew {Py.Repr(code)}: {Py.Repr(message)}");

        // The .NET SDK drops the error's extra members; the same request over raw HTTP reads them.
        var err = await S3Fidelity.RawErrorMembers(
            ctx, HttpMethod.Post, $"{bucket}/over/archive.bin?uploads", new Dictionary<string, string> { ["x-amz-meta-note"] = oversized });
        var sizes = (err.GetValueOrDefault("Size"), err.GetValueOrDefault("MaxSizeAllowed"));
        Ensure(
            sizes == ((MaxBytes + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), MaxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            $"refusal sizes were {Py.Repr(sizes.Item1)}/{Py.Repr(sizes.Item2)}, expected {MaxBytes + 1}/{MaxBytes}");

        var stray = await S3Fidelity.OpenUploadKeys(s3, bucket, "over/");
        Ensure(stray.Count == 0, $"the refused create left open uploads for {Py.Repr(stray)}");
        Ensure((await S3Fidelity.OpenUploadKeys(s3, bucket, "fits/")).Count == 0, "the completed upload is still listed as open");
    }
}

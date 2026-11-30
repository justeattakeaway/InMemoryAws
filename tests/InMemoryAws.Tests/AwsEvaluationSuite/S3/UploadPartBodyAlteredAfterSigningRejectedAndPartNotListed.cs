// Translated from behavioral/s3/check_upload_part_body_altered_after_signing_rejected_and_part_not_listed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Security.Cryptography;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.upload-part-body-altered-after-signing-rejected-and-part-not-listed</summary>
[Category("AwsEvaluationSuite")]
public sealed class UploadPartBodyAlteredAfterSigningRejectedAndPartNotListed
{
    private const string Check = "upload-part-body-altered-after-signing-rejected-and-part-not-listed";
    private const string Mismatch = "The provided 'x-amz-content-sha256' header does not match what was computed.";
    private static readonly byte[] PartBytes = S3Fidelity.RepeatText("segment-0001;sensor=north;reading=0042\n", 16);
    private static readonly byte[] OnWire = ReplaceFirst(PartBytes, "reading=0042", "reading=7042");

    /// <summary>
    /// An UploadPart whose bytes differ from the signed x-amz-content-sha256 is refused with
    /// XAmzContentSHA256Mismatch and records no part; the unaltered part then completes the object.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/sig-v4-header-based-auth.html
    /// </summary>
    [Test]
    [DisplayName("s3.upload-part-body-altered-after-signing-rejected-and-part-not-listed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var armed = false;
        Dictionary<string, string>? errorMembers = null;

        // botocore's before-send handler: the request is signed, then its body swapped on the way out.
        var s3 = ctx.S3ClientBeforeSend(
            request =>
            {
                if (armed && request.Method == HttpMethod.Put && request.RequestUri?.Query.Contains("partNumber=", StringComparison.Ordinal) == true)
                {
                    var original = request.Content!;
                    var rewritten = new ByteArrayContent(OnWire);
                    foreach (var header in original.Headers)
                    {
                        rewritten.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }

                    request.Content = rewritten;
                }

                return Task.CompletedTask;
            },
            RequestChecksumCalculation.WHEN_REQUIRED,
            async response =>
            {
                // botocore keeps the error document's members; the .NET SDK drops them.
                if (armed && (int)response.StatusCode >= 300)
                {
                    errorMembers = S3Fidelity.XmlFields(await response.Content.ReadAsByteArrayAsync());
                }
            });
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-behav-s3mpsha-");

        const string key = "telemetry/north.log";
        var uploadId = (await s3.InitiateMultipartUploadAsync(bucket, key)).UploadId;
        ctx.OnCleanup(S3Fidelity.AbortQuietly(s3, bucket, key, uploadId));
        Ensure(OnWire.Length == PartBytes.Length && !OnWire.AsSpan().SequenceEqual(PartBytes), "the rewritten part must keep its size");

        armed = true;
        var refused = await S3Fidelity.ExpectError(
            () => s3.UploadPartAsync(Upload(bucket, key, uploadId)),
            "the request was expected to be refused but returned a response");
        armed = false;
        var got = ((int)refused.StatusCode, refused.Code, refused.Message);
        Ensure(got == (400, "XAmzContentSHA256Mismatch", Mismatch), $"a part whose bytes changed after signing was answered {Py.Repr(got)}");

        var received = errorMembers?.GetValueOrDefault("S3ComputedContentSHA256");
        Ensure(received == Convert.ToHexStringLower(SHA256.HashData(OnWire)), $"the refusal must name the SHA-256 of the bytes received, got {Py.Repr(received)}");

        var listed = await PartNumbers(s3, bucket, key, uploadId);
        Ensure(listed.Count == 0, $"a refused part must not be recorded; ListParts shows {Py.Repr(listed)}");

        var etag = (await s3.UploadPartAsync(Upload(bucket, key, uploadId))).ETag;
        var want = $"\"{S3Fidelity.Md5Hex(PartBytes)}\"";
        listed = await PartNumbers(s3, bucket, key, uploadId);
        Ensure(
            listed is [var only] && only == (1, want, PartBytes.Length),
            $"the unaltered part should list as (1, {want}, {PartBytes.Length}); ListParts shows {Py.Repr(listed)}");
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartETags = [S3Fidelity.Part(1, etag)] });
        using var read = await s3.GetObjectAsync(bucket, key);
        var stored = await S3Fidelity.ReadBody(read);
        Ensure(stored.AsSpan().SequenceEqual(PartBytes), $"the completed object holds {Py.Repr(stored.Take(60).ToArray())}, expected the signed part bytes");
    }

    /// <summary>
    /// <c>s3.upload_part(..., PartNumber=1, Body=_PART)</c> with <c>payload_signing_enabled</c>: the
    /// whole body's SHA-256 is signed, never a chunked stream.
    /// </summary>
    private static UploadPartRequest Upload(string bucket, string key, string uploadId) => new()
    {
        BucketName = bucket,
        Key = key,
        UploadId = uploadId,
        PartNumber = 1,
        InputStream = new MemoryStream(PartBytes),
        UseChunkEncoding = false,
        DisablePayloadSigning = false,
    };

    /// <summary><c>_part_numbers</c>: (PartNumber, ETag, Size) of every part, every page.</summary>
    private static async Task<List<(int?, string, long?)>> PartNumbers(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        [.. (await S3Fidelity.AllParts(s3, bucket, key, uploadId)).Select(p => (p.PartNumber, p.ETag, p.Size))];

    private static byte[] ReplaceFirst(byte[] data, string oldText, string newText)
    {
        var text = Encoding.ASCII.GetString(data);
        var at = text.IndexOf(oldText, StringComparison.Ordinal);
        return Encoding.ASCII.GetBytes(string.Concat(text.AsSpan(0, at), newText, text.AsSpan(at + oldText.Length)));
    }
}

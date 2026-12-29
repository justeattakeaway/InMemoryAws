// Translated from behavioral/s3/check_complete_multipart_empty_part_number_element_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.complete-multipart-empty-part-number-element-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CompleteMultipartEmptyPartNumberElementRejected
{
    private const string Check = "complete-multipart-empty-part-number-element-rejected";
    private const string Key = "assembled/one-part.bin";
    private const string Filled = "<PartNumber>1</PartNumber>";
    private const string Blanked = "<PartNumber></PartNumber>";
    private static readonly byte[] Payload =
        [.. "part-one-of-one:"u8, .. Enumerable.Repeat(Enumerable.Range(0, 256).Select(i => (byte)i), 8).SelectMany(b => b)];

    /// <summary>
    /// <c>_complete_with_blank_part_number(...)</c>: CompleteMultipartUpload whose one Part carries an empty
    /// PartNumber element. The SDK serialises PartNumber only as an integer, so the element is blanked before
    /// signing; a body checksum header the SDK sent is recomputed over the edited body.
    /// </summary>
    private static Task CompleteWithBlankPartNumber(FidelityContext ctx, string bucket, string uploadId, PartETag part)
    {
        var blanking = ctx.S3ClientBeforeSign(request =>
        {
            if (request.OriginalRequest is not CompleteMultipartUploadRequest)
            {
                return;
            }

            var body = Encoding.UTF8.GetString(S3Fidelity.RequestBody(request));
            Ensure(body.Split(Filled).Length == 2, $"the serialised body has no single {Filled}");
            S3Fidelity.ReplaceInRequestBody(request, Filled, Blanked);
        });
        return S3Fidelity.Complete(blanking, bucket, Key, uploadId, part);
    }

    /// <summary>
    /// CompleteMultipartUpload refuses a part list whose PartNumber element is empty: no object is
    /// created and the upload keeps its part, which the same list with PartNumber 1 then assembles.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CompleteMultipartUpload.html
    /// </summary>
    [Test]
    [DisplayName("s3.complete-multipart-empty-part-number-element-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-cmpn-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var uploadId = await S3Fidelity.StartUpload(ctx, s3, bucket, Key);
        var etag = await S3Fidelity.UploadPartETag(s3, bucket, Key, uploadId, 1, Payload);
        var part = S3Fidelity.Part(1, etag);

        var got = await S3Fidelity.ErrorPair(
            () => CompleteWithBlankPartNumber(ctx, bucket, uploadId, part), "S3 accepted the request instead of refusing it");
        Ensure(got == ("InvalidArgument", "PartNumber must be >= 1"), $"completing with an empty PartNumber element answered {S3Fidelity.Repr(got)}");

        var missing = await S3Fidelity.HeadError(s3, bucket, Key, "S3 accepted the request instead of refusing it");
        Ensure(missing == ("404", "Not Found"), $"after the refused completion HeadObject answered {S3Fidelity.Repr(missing)}");
        var listed = await S3Fidelity.ListedPartSizes(s3, bucket, Key, uploadId);
        Ensure(listed.SequenceEqual([(1, etag, Payload.Length)]), $"after the refused completion the upload lists parts {Py.Repr(listed)}");

        var done = await S3Fidelity.Complete(s3, bucket, Key, uploadId, part);
        Ensure(
            done.ETag.Trim('"').EndsWith("-1", StringComparison.Ordinal),
            $"the one-part completion returned ETag {Py.Repr(done.ETag)}, expected a '-1' part count");
        var body = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(body.AsSpan().SequenceEqual(Payload), $"the assembled object holds {body.Length} bytes, not the part sent");
    }
}

// Translated from behavioral/s3/check_list_multipart_uploads_unsupported_encoding_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Xml.Linq;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-multipart-uploads-unsupported-encoding-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListMultipartUploadsUnsupportedEncodingTypeRejected
{
    private const string Check = "list-multipart-uploads-unsupported-encoding-type-rejected";

    // A key whose space, plus sign, parentheses and non-ASCII letter all change under URL encoding.
    private const string Key = "drafts/q3 summary (v2)+été.bin";

    /// <summary>
    /// ListMultipartUploads takes only EncodingType=url: another value is refused, while url
    /// returns the open upload's key percent-encoded and an unencoded listing returns it verbatim.
    /// </summary>
    [Test]
    [DisplayName("s3.list-multipart-uploads-unsupported-encoding-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mpuenc-");
        var uploadId = (await s3.InitiateMultipartUploadAsync(new InitiateMultipartUploadRequest { BucketName = bucket, Key = Key })).UploadId;

        // The .NET SDK decodes url-encoded keys before handing them over; botocore's are read off the wire.
        var encodedResp = await Converge(
            UrlListing,
            r => r.Uploads.Count >= 1,
            "the url-encoded listing of the open upload");
        Ensure(encodedResp.EncodingType == "url", $"an url-encoded listing must echo EncodingType 'url'; got {Py.Repr(encodedResp.EncodingType)}");
        var encoded = encodedResp.Uploads;
        Ensure(
            encoded.Count == 1 && encoded[0].UploadId == uploadId,
            $"expected exactly the one open upload in the url-encoded listing; got {encoded.Count} entries");
        var wireKey = encoded[0].Key;
        Ensure(wireKey != Key, $"EncodingType=url left the key unencoded: {Py.Repr(wireKey)}");
        Ensure(
            Uri.UnescapeDataString(wireKey.Replace("+", " ", StringComparison.Ordinal)) == Key,
            $"the url-encoded key {Py.Repr(wireKey)} does not decode back to {Py.Repr(Key)}");

        var got = await S3Fidelity.ClientError(
            () => s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket, Encoding = new EncodingType("utf8") }),
            "the listing was accepted instead of refused");
        Ensure(
            got == ("InvalidArgument", "Invalid Encoding Method specified in Request"),
            $"EncodingType 'utf8' must be refused as InvalidArgument with its exact message; got {S3Fidelity.Repr(got)}");
        var plain = await Listed();
        Ensure(
            plain.SequenceEqual([(Key, uploadId)]),
            $"after the refused listing the upload must still be listed with its raw key; got {Py.Repr(plain)}");

        await s3.AbortMultipartUploadAsync(bucket, Key, uploadId);
        var afterAbort = await Converge(UrlListing, v => v.Uploads.Count == 0, "the post-abort listing");
        Ensure(afterAbort.Uploads.Count == 0, $"the aborted upload is still listed: {Py.Repr(afterAbort.Uploads)}");

        async Task<List<(string, string)>> Listed()
        {
            var resp = await s3.ListMultipartUploadsAsync(new ListMultipartUploadsRequest { BucketName = bucket });
            return [.. (resp.MultipartUploads ?? []).Select(u => (u.Key, u.UploadId))];
        }

        async Task<(string? EncodingType, List<(string Key, string UploadId)> Uploads)> UrlListing()
        {
            var xml = XElement.Parse(await S3CoreFidelity.RawBucketSubresource(ctx, bucket, "uploads&encoding-type=url"));
            return (
                xml.Elements().FirstOrDefault(e => e.Name.LocalName == "EncodingType")?.Value,
                [.. xml.Elements().Where(e => e.Name.LocalName == "Upload").Select(u => (
                    u.Elements().First(e => e.Name.LocalName == "Key").Value,
                    u.Elements().First(e => e.Name.LocalName == "UploadId").Value))]);
        }

        async Task<T> Converge<T>(Func<Task<T>> read, Func<T, bool> done, string what)
        {
            var value = await read();
            for (var i = 0; i < 10; i++)
            {
                if (done(value))
                {
                    return value;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2), ctx.CancellationToken);
                value = await read();
            }

            throw Fail($"{what} never converged; last read {Py.Repr(value)}");
        }
    }
}

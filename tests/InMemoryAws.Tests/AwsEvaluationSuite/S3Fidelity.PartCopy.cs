using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the UploadPart and UploadPartCopy ports share: <c>s3.upload_part_copy(...)</c> from a key
/// of the same bucket, and every part of an upload as the <c>list_parts</c> paginator yields them.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.upload_part_copy(Bucket=bucket, Key=key, UploadId=uploadId, PartNumber=partNumber,
    /// CopySource={"Bucket": bucket, "Key": sourceKey})</c>; <paramref name="configure"/> sets the rest
    /// (<c>CopySourceRange</c> is <c>FirstByte</c>/<c>LastByte</c>).
    /// </summary>
    public static Task<CopyPartResponse> CopyPart(
        IAmazonS3 s3, string bucket, string key, string uploadId, int partNumber, string sourceKey, Action<CopyPartRequest>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new CopyPartRequest
        {
            SourceBucket = bucket,
            SourceKey = sourceKey,
            DestinationBucket = bucket,
            DestinationKey = key,
            UploadId = uploadId,
            PartNumber = partNumber,
        };
        configure?.Invoke(request);
        return s3.CopyPartAsync(request);
    }

    /// <summary>Every part of an upload, every page of <c>list_parts</c>, in the order listed.</summary>
    public static async Task<List<PartDetail>> AllParts(IAmazonS3 s3, string bucket, string key, string uploadId)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var parts = new List<PartDetail>();
        string? marker = null;
        while (true)
        {
            var page = await s3.ListPartsAsync(new ListPartsRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumberMarker = marker });
            parts.AddRange(page.Parts ?? []);
            if (page.IsTruncated != true)
            {
                return parts;
            }

            marker = page.NextPartNumberMarker?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>The part numbers of an upload, every page of <c>list_parts</c>, sorted.</summary>
    public static async Task<List<int>> PartNumbers(IAmazonS3 s3, string bucket, string key, string uploadId) =>
        [.. (await AllParts(s3, bucket, key, uploadId)).Select(p => p.PartNumber ?? 0).Order()];
}

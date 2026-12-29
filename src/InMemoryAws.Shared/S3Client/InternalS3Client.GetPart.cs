using System.Globalization;
using System.Net;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// GetPart: one part of a multipart upload, read by upload id and part number. An open upload
/// serves the part last uploaded under the number (<c>IN_PROGRESS</c>); a completed one serves the
/// part of the object it became (<c>COMPLETED</c>), while that object is still stored. A Range is
/// measured against the part alone. Parts of an SSE-C upload can't be read, nor those of an archived
/// object, restored or not.
/// </summary>
internal sealed partial class InternalS3Client
{
    public override GetPartOutput GetPart(GetPartRequest request)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var key = CheckKey(request.Key);
            var uploadId = request.UploadId;
            var partNumber = request.PartNumber ?? 0;
            if (partNumber is < 1 or > 10000)
            {
                throw S3Errors.InvalidArgument("Part number must be an integer between 1 and 10000, inclusive", "partNumber", partNumber.ToString(CultureInfo.InvariantCulture));
            }

            var output = new GetPartOutput { AcceptRanges = "bytes" };
            byte[] data;
            long partOffset;
            long partSize;
            string? algorithm;
            string? checksum;
            if (uploadId is not null && bucket.Uploads.TryGetValue(uploadId, out var upload) && upload.Key == key)
            {
                RefuseSseCustomerKey(upload.SseCustomerKeyMd5);
                if (!upload.Parts.TryGetValue(partNumber, out var uploaded))
                {
                    throw NoSuchPart(uploadId, partNumber);
                }

                (data, partOffset, partSize) = (uploaded.Data, 0, uploaded.Data.LongLength);
                algorithm = upload.ChecksumAlgorithm;
                checksum = algorithm is not null && uploaded.Checksums.TryGetValue(algorithm, out var value) ? value : null;
                output.ETag = uploaded.ETag;
                output.MultipartUploadStatus = "IN_PROGRESS";
                output.StorageClass = upload.StorageClass;
                output.ServerSideEncryption = upload.ServerSideEncryption;
                output.SSEKMSKeyId = upload.SseKmsKeyId;
                output.BucketKeyEnabled = upload.BucketKeyEnabled;
            }
            else if (CompletedVersion(bucket, key, uploadId) is { Parts: { } parts } version)
            {
                RefuseSseCustomerKey(version.SseCustomerKeyMd5);
                if (Array.IndexOf(ArchivedStorageClasses, version.StorageClass) >= 0)
                {
                    throw InvalidObjectState(version);
                }

                if (parts.Where((part, index) => part.PartNumber != index + 1).Any())
                {
                    throw new S3Exception(
                        "UnsupportedOperation",
                        "GetPart is not supported for this object because its multipart upload was completed with non-consecutive part numbers. Use GetObject instead.",
                        HttpStatusCode.MethodNotAllowed);
                }

                if (partNumber > parts.Count)
                {
                    throw NoSuchPart(uploadId, partNumber);
                }

                var part = parts[partNumber - 1];
                (data, partOffset, partSize) = (version.Data, part.Offset, part.Size);
                algorithm = version.ChecksumAlgorithm;
                checksum = part.Checksum;
                output.ETag = part.ETag;
                output.MultipartUploadStatus = "COMPLETED";
                output.StorageClass = version.StorageClass;
                output.VersionId = VersionIdHeader(bucket, version);
                output.ServerSideEncryption = version.ServerSideEncryption;
                output.SSEKMSKeyId = version.SseKmsKeyId;
                output.BucketKeyEnabled = version.BucketKeyEnabled;
            }
            else
            {
                throw new S3Exception(
                    "NoSuchUpload",
                    "The specified upload does not exist. The upload ID may be invalid, or the upload may have been aborted or deleted.",
                    HttpStatusCode.NotFound,
                    ("UploadId", uploadId));
            }

            long offset = 0;
            var length = partSize;
            var wholePart = true;
            if (request.Range is { } rangeHeader)
            {
                // Unlike GetObject, which ignores them, GetPart refuses several ranges or an unparseable one.
                var range = ParseRange(rangeHeader, partSize)
                    ?? throw S3Errors.InvalidArgument("The requested range is not valid.", "Range", rangeHeader);
                offset = range.Offset;
                length = range.Length;
                output.ContentRange = $"bytes {Invariant(offset)}-{Invariant(offset + length - 1)}/{Invariant(partSize)}";
                wholePart = offset == 0 && length == partSize;
            }

            // A part's checksum covers all of it, so a range that leaves some bytes out answers none.
            if (request.ChecksumMode == "ENABLED" && checksum is not null && wholePart)
            {
                SetChecksum(output, algorithm, checksum);
            }

            output.ContentLength = length;
            output.Body = new ReadOnlyMemory<byte>(data, (int)(partOffset + offset), (int)length);
            return output;
        }
    }

    /// <summary>The stored object version the upload <paramref name="uploadId"/> completed as, if the key still holds it.</summary>
    private static S3ObjectVersion? CompletedVersion(S3Bucket bucket, string key, string? uploadId) =>
        uploadId is null || !bucket.CompletedUploads.Contains(uploadId) || !bucket.Objects.TryGetValue(key, out var entry)
            ? null
            : entry.Versions.FirstOrDefault(v => v.UploadId == uploadId && !v.IsDeleteMarker);

    private static void RefuseSseCustomerKey(string? keyMd5)
    {
        if (keyMd5 is not null)
        {
            throw S3Errors.InvalidRequest("Server-side encryption with customer-provided keys (SSE-C) is not supported for this operation.");
        }
    }

    private static S3Exception NoSuchPart(string? uploadId, int partNumber) =>
        new("NoSuchPart", "The specified part does not exist.", HttpStatusCode.NotFound,
            ("UploadId", uploadId), ("PartNumber", partNumber.ToString(CultureInfo.InvariantCulture)));
}

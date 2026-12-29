using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the ports about the checksums of copied parts share: sources whose blocks all differ, a part
/// copied from a byte range, and the shapes of an upload id and a part's ETag.
/// </summary>
public static class S3CopiedRanges
{
    /// <summary><paramref name="size"/> bytes of <c>block(0) + block(1) + ...</c>, so a misplaced range changes the digest.</summary>
    public static byte[] Blocks(int size, Func<int, byte[]> block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var bytes = new List<byte>(size + 64);
        for (var i = 0; bytes.Count < size; i++)
        {
            bytes.AddRange(block(i));
        }

        return [.. bytes.Take(size)];
    }

    /// <summary>
    /// <c>s3.upload_part_copy(..., CopySource={"Bucket": bucket, "Key": source}, CopySourceRange=f"bytes={first}-{last}")["CopyPartResult"]</c>.
    /// </summary>
    public static Task<CopyPartResponse> Copy(IAmazonS3 s3, string bucket, string key, string uploadId, int number, string source, long first, long last) =>
        S3Fidelity.CopyPart(s3, bucket, key, uploadId, number, source, r => (r.FirstByte, r.LastByte) = (first, last));

    /// <summary>Whether a part's ETag is 32 lowercase hex digits in double quotes.</summary>
    public static bool IsPartETag(string? etag) => etag is not null && Regex.IsMatch(etag, "\\A\"[0-9a-f]{32}\"\\z");

    /// <summary>Fails unless <paramref name="uploadId"/> is a token of visible ASCII characters.</summary>
    public static void AssertOpaqueToken(string? uploadId) =>
        Ensure(
            uploadId is not null && Regex.IsMatch(uploadId, @"\A[!-~]+\z"),
            $"CreateMultipartUpload answered an UploadId of length {uploadId?.Length ?? 0}, expected a non-empty opaque token");
}

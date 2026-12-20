using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the GetPart ports share.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.get_part(Bucket=..., Key=..., UploadId=..., PartNumber=..., Range=..., ChecksumMode="ENABLED")</c>,
    /// its body read: <c>(response, response["Body"].read())</c>.
    /// </summary>
    public static async Task<(GetPartResponse Response, byte[] Body)> GetPart(
        IAmazonS3 s3, string bucket, string key, string uploadId, int partNumber, string? range = null, bool checksumMode = false)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new GetPartRequest { BucketName = bucket, Key = key, UploadId = uploadId, PartNumber = partNumber };
        if (range is not null)
        {
            request.Range = range;
        }

        if (checksumMode)
        {
            request.ChecksumMode = ChecksumMode.ENABLED;
        }

        using var response = await s3.GetPartAsync(request);
        using var memory = new MemoryStream();
        await response.ResponseStream.CopyToAsync(memory);
        return (response, memory.ToArray());
    }

    /// <summary>
    /// <c>{k: v for k, v in resp.items() if k.startswith("Checksum") and k != "ChecksumType"}</c>, as
    /// <c>repr</c> would print it: the checksums a GetPart answer carries.
    /// </summary>
    public static SortedDictionary<string, string> PartChecksums(GetPartResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                found[name] = value;
            }
        }

        Add("ChecksumCRC32", response.ChecksumCRC32);
        Add("ChecksumCRC32C", response.ChecksumCRC32C);
        Add("ChecksumCRC64NVME", response.ChecksumCRC64NVME);
        Add("ChecksumSHA1", response.ChecksumSHA1);
        Add("ChecksumSHA256", response.ChecksumSHA256);
        Add("ChecksumSHA512", response.ChecksumSHA512);
        Add("ChecksumMD5", response.ChecksumMD5);
        Add("ChecksumXXHASH64", response.ChecksumXXHASH64);
        Add("ChecksumXXHASH3", response.ChecksumXXHASH3);
        Add("ChecksumXXHASH128", response.ChecksumXXHASH128);
        return found;
    }
}

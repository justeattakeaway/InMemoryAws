using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the DeleteObjects checks share: batches, their answers, and tampering with their request checksums.</summary>
public static partial class S3Fidelity
{
    /// <summary>
    /// <c>s3.delete_objects(Bucket=bucket, Delete={"Objects": [{"Key": k} ...], "Quiet": quiet}, ChecksumAlgorithm=algorithm)</c>:
    /// the response, also when it reports per-key <c>Errors</c> (the .NET SDK raises
    /// <see cref="DeleteObjectsException"/> for those; botocore returns them).
    /// </summary>
    public static async Task<DeleteObjectsResponse> DeleteKeys(
        IAmazonS3 s3, string bucket, IEnumerable<KeyVersion> objects, ChecksumAlgorithm? algorithm = null, bool quiet = false, bool bypassGovernanceRetention = false)
    {
        ArgumentNullException.ThrowIfNull(s3);
        try
        {
            return await s3.DeleteObjectsAsync(new DeleteObjectsRequest
            {
                BucketName = bucket,
                Objects = [.. objects],
                Quiet = quiet,
                ChecksumAlgorithm = algorithm,
                BypassGovernanceRetention = bypassGovernanceRetention ? true : null,
            });
        }
        catch (DeleteObjectsException ex)
        {
            return ex.Response;
        }
    }

    /// <summary><see cref="DeleteKeys(IAmazonS3, string, IEnumerable{KeyVersion}, ChecksumAlgorithm?, bool, bool)"/> for keys alone.</summary>
    public static Task<DeleteObjectsResponse> DeleteKeys(IAmazonS3 s3, string bucket, IEnumerable<string> keys, ChecksumAlgorithm? algorithm = null, bool quiet = false) =>
        DeleteKeys(s3, bucket, keys.Select(k => new KeyVersion { Key = k }), algorithm, quiet);

    /// <summary><c>sorted(d["Key"] for d in resp.get("Deleted", []))</c>.</summary>
    public static List<string> DeletedKeys(DeleteObjectsResponse response) =>
        [.. (response?.DeletedObjects ?? []).Select(d => d.Key).Order(StringComparer.Ordinal)];

    /// <summary><c>resp.get("Errors")</c> as Python's <c>repr</c> shows it (key and code of each).</summary>
    public static string DeleteErrorsRepr(DeleteObjectsResponse response) =>
        response?.DeleteErrors is { Count: > 0 } errors
            ? "[" + string.Join(", ", errors.Select(e => $"{{'Key': {Py.Repr(e.Key)}, 'Code': {Py.Repr(e.Code)}, 'Message': {Py.Repr(e.Message)}}}")) + "]"
            : "None";
}

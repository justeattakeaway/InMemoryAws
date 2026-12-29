using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>What the DeleteObjects and conditional-completion checks in versioned buckets share.</summary>
public static class S3VersionedBatchDeletes
{
    /// <summary>
    /// <c>_await_versioning(s3, bucket)</c>: puts a probe key, up to ten times, until S3 assigns it a version
    /// id (enabling versioning takes effect late), waiting <paramref name="backoff"/>(attempt) seconds between puts.
    /// </summary>
    public static async Task AwaitVersioning(IAmazonS3 s3, string bucket, Func<int, double> backoff, Func<string?, string> failure)
    {
        ArgumentNullException.ThrowIfNull(backoff);
        ArgumentNullException.ThrowIfNull(failure);
        string? versionId = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            versionId = (await S3BucketCompare.Put(s3, bucket, "probe/versioning", "probe"u8.ToArray())).VersionId;
            if (!string.IsNullOrEmpty(versionId) && versionId != "null")
            {
                return;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(backoff(attempt)));
        }

        throw Fail(failure(versionId));
    }

    /// <summary>The batch-delete checks' <c>_await_versioning</c>, with their backoff and message.</summary>
    public static Task AwaitVersioning(IAmazonS3 s3, string bucket) =>
        AwaitVersioning(s3, bucket, attempt => Math.Min(2.0 * (attempt + 1), 10.0), _ => "puts still received no version id after versioning was enabled");

    /// <summary>
    /// The versions and the delete markers one <c>list_object_versions(Bucket=bucket, Prefix=key)</c>
    /// lists, as <c>(VersionId, IsLatest)</c> pairs.
    /// </summary>
    public static async Task<(List<(string VersionId, bool? IsLatest)> Versions, List<(string VersionId, bool? IsLatest)> Markers)> History(
        IAmazonS3 s3, string bucket, string prefix, Func<S3ObjectVersion, bool>? where = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var listing = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = prefix });
        var entries = (listing.Versions ?? []).Where(where ?? (_ => true)).ToList();
        return (
            [.. entries.Where(v => v.IsDeleteMarker != true).Select(v => (v.VersionId, v.IsLatest))],
            [.. entries.Where(v => v.IsDeleteMarker == true).Select(v => (v.VersionId, v.IsLatest))]);
    }

    /// <summary><c>re.fullmatch(pattern, value or "")</c>.</summary>
    public static bool FullMatch(string pattern, string? value) =>
        Regex.IsMatch(value ?? string.Empty, $@"\A(?:{pattern})\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>A DeleteObjects result entry as boto3's dict shows it: only the members S3 answered.</summary>
    public static Dictionary<string, object?> AsDict(DeletedObject deleted)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        void Add(string name, object? value)
        {
            if (value is not null)
            {
                dict[name] = value;
            }
        }

        Add("Key", deleted.Key);
        Add("VersionId", deleted.VersionId);
        Add("DeleteMarker", deleted.DeleteMarker);
        Add("DeleteMarkerVersionId", deleted.DeleteMarkerVersionId);
        return dict;
    }

    /// <summary><c>answer.get("Deleted", [])</c> as Python's <c>repr</c> shows it.</summary>
    public static string DeletedRepr(DeleteObjectsResponse answer) =>
        Py.Repr((answer?.DeletedObjects ?? []).Select(AsDict).ToList());

    /// <summary><c>answer.get("Errors", []) == []</c>.</summary>
    public static bool NoErrors(DeleteObjectsResponse answer) => (answer?.DeleteErrors ?? []).Count == 0;
}

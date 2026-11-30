// Translated from behavioral/s3/check_list_objects_v1_names_the_checksum_algorithm_each_object_was_written_with.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.list-objects-v1-names-the-checksum-algorithm-each-object-was-written-with</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListObjectsV1NamesTheChecksumAlgorithmEachObjectWasWrittenWith
{
    /// <summary>Each object is written under one algorithm; the listing must echo that algorithm per key.</summary>
    private static readonly string[] Algorithms = ["CRC32", "CRC32C", "SHA1", "SHA256", "CRC64NVME", "SHA512"];

    /// <summary>
    /// ListObjects (version 1) names, per key, the checksum algorithm its upload used, for
    /// CRC64NVME and SHA512 as well as CRC32, CRC32C, SHA1 and SHA256, and HEAD agrees.
    /// </summary>
    [Test]
    [DisplayName("s3.list-objects-v1-names-the-checksum-algorithm-each-object-was-written-with")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lov1ck");
        await S3Fidelity.TagBucket(s3, bucket, "list-objects-v1-names-the-checksum-algorithm-each-object-was-written-with");

        var expected = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var written = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var alg in Algorithms)
        {
            var key = $"by-{alg.ToLowerInvariant()}.txt";
            var put = await s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                ContentBody = $"written under {alg}\n",
                ChecksumAlgorithm = new ChecksumAlgorithm(alg),
            });
            expected[key] = alg;
            written[key] = Member(put, $"Checksum{alg}");
            Ensure(!string.IsNullOrEmpty(written[key]), $"PutObject under {alg} returned no Checksum{alg}");
        }

        var listed = await ListedAlgorithms(s3, bucket);
        var listedKeys = listed.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(listedKeys.SequenceEqual(expected.Keys), $"the listing returned keys {Py.Repr(listedKeys)}; expected {Py.Repr(expected.Keys.ToList())}");
        foreach (var (key, want) in expected)
        {
            Ensure(
                listed[key] is { } got && got.SequenceEqual([want]),
                $"ListObjects ChecksumAlgorithm for {Py.Repr(key)} was {Py.Repr(listed[key])}; expected {Py.Repr(new List<string> { want })}");
        }

        foreach (var (key, alg) in expected)
        {
            var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, ChecksumMode = ChecksumMode.ENABLED });
            var field = $"Checksum{alg}";
            Ensure(
                Member(head, field) == written[key],
                $"HEAD of {Py.Repr(key)} with checksum mode enabled reported {field} {Py.Repr(Member(head, field))}; PutObject returned {Py.Repr(written[key])}");
            var values = ChecksumValues(head);
            Ensure(values.SequenceEqual([field]), $"HEAD of {Py.Repr(key)} carried checksum fields {Py.Repr(values)}; expected only {Py.Repr(field)}");
        }
    }

    /// <summary><c>_listed_algorithms(s3, bucket)</c>: key to its ChecksumAlgorithm list, every page of MaxKeys=2 read.</summary>
    private static async Task<Dictionary<string, List<string>?>> ListedAlgorithms(IAmazonS3 s3, string bucket)
    {
        var rows = new Dictionary<string, List<string>?>(StringComparer.Ordinal);
        var request = new ListObjectsRequest { BucketName = bucket, MaxKeys = 2 };
        while (true)
        {
            var page = await s3.ListObjectsAsync(request);
            foreach (var entry in page.S3Objects ?? [])
            {
                rows[entry.Key] = entry.ChecksumAlgorithm is { Count: > 0 } algorithms ? [.. algorithms.Select(a => a.ToString()!)] : null;
            }

            if (page.IsTruncated != true)
            {
                return rows;
            }

            request.Marker = page.NextMarker;
        }
    }

    /// <summary><c>resp.get(name)</c> for a checksum member, which the SDK names as boto3 does.</summary>
    private static string? Member(object response, string name) =>
        response.GetType().GetProperty(name)?.GetValue(response) as string is { Length: > 0 } value ? value : null;

    /// <summary><c>sorted(k for k in head if k.startswith("Checksum") and k != "ChecksumType")</c>: the checksum values present.</summary>
    private static List<string> ChecksumValues(object response) =>
        [.. response.GetType().GetProperties()
            .Where(p => p.Name.StartsWith("Checksum", StringComparison.Ordinal) && p.PropertyType == typeof(string) && Member(response, p.Name) is not null)
            .Select(p => p.Name)
            .Order(StringComparer.Ordinal)];
}

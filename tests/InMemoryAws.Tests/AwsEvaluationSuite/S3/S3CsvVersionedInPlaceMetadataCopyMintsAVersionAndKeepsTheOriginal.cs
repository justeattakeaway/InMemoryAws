// Translated from behavioral/s3/check_s3_csv_versioned_in_place_metadata_copy_mints_a_version_and_keeps_the_original.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csv-versioned-in-place-metadata-copy-mints-a-version-and-keeps-the-original</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvVersionedInPlaceMetadataCopyMintsAVersionAndKeepsTheOriginal
{
    private const string Check = "s3-csv-versioned-in-place-metadata-copy-mints-a-version-and-keeps-the-original";
    private const string NewType = "text/csv; header=present";

    /// <summary>
    /// In a versioned bucket a CopyObject of the CSV onto itself with MetadataDirective=REPLACE mints a
    /// new current version with the new metadata and the same bytes; the original keeps its own.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csv-versioned-in-place-metadata-copy-mints-a-version-and-keeps-the-original")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3CsvEstate.Bucket(ctx, "sim2real-csv-ver-", tags: [("sim2real-check", Check)]);
        var v1 = (await S3CsvEstate.Seed(s3, bucket)).VersionId;

        var copy = new CopyObjectRequest
        {
            SourceBucket = bucket,
            SourceKey = S3CsvEstate.Key,
            DestinationBucket = bucket,
            DestinationKey = S3CsvEstate.Key,
            MetadataDirective = S3MetadataDirective.REPLACE,
            ContentType = NewType,
        };
        copy.Metadata.Add("schema", "people-v1");
        var copied = await s3.CopyObjectAsync(copy);
        var v2 = copied.VersionId;
        var minted = v2 is not null && v2 != v1;
        Ensure(
            copied.SourceVersionId == v1 && minted,
            $"the in-place copy must read version {Py.Repr(v1)} and mint a new one; got "
            + $"(CopySourceVersionId, minted) {Py.Repr((copied.SourceVersionId, minted))} with VersionId {Py.Repr(v2)}");

        using (var latest = await s3.GetObjectAsync(bucket, S3CsvEstate.Key))
        {
            var got = (latest.VersionId, latest.Headers.ContentType, S3Fidelity.UserMetadata(latest.Metadata), await S3Fidelity.ReadBody(latest),
                latest.ServerSideEncryptionMethod?.Value);
            var want = (v2, NewType, new Dictionary<string, string> { ["schema"] = "people-v1" }, S3CsvEstate.Csv, "aws:kms");
            Ensure(
                Py.Equal(got, want),
                $"the current version must carry the replaced metadata over the same SSE-KMS bytes; want {Py.Repr(want)}, got {Py.Repr(got)}");
        }

        using (var old = await S3Fidelity.GetObject(s3, bucket, S3CsvEstate.Key, r => r.VersionId = v1))
        {
            var got = (old.VersionId, old.Headers.ContentType, S3Fidelity.UserMetadata(old.Metadata), await S3Fidelity.ReadBody(old));
            var want = (v1, "text/csv", new Dictionary<string, string>(), S3CsvEstate.Csv);
            Ensure(Py.Equal(got, want), $"the original version must keep its own Content-Type and no user metadata; got {Py.Repr(got)}");
        }

        var versions = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = S3CsvEstate.Key });
        var listed = (versions.Versions ?? []).Where(v => !v.IsDeleteMarker.GetValueOrDefault()).Select(v => (v.VersionId, v.IsLatest, v.Size)).ToList();
        var expected = new List<(string?, bool?, long?)> { (v2, true, S3CsvEstate.Csv.Length), (v1, false, S3CsvEstate.Csv.Length) };
        Ensure(Py.Equal(listed, expected), $"ListObjectVersions must list the copy newest first; want {Py.Repr(expected)}, got {Py.Repr(listed)}");
    }
}

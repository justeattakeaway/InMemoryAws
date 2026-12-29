// Translated from behavioral/s3/check_versionless_annotation_behind_a_delete_marker_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.versionless-annotation-behind-a-delete-marker-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class VersionlessAnnotationBehindADeleteMarkerRejected
{
    private const string Check = "versionless-annotation-behind-a-delete-marker-rejected";

    /// <summary>
    /// While a delete marker is a key's current version, annotation calls that name no version are
    /// refused NoSuchKey and write nothing; writes and reads naming the data version work, and removing
    /// the marker lifts the refusal.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/annotations-overview.html
    /// </summary>
    [Test]
    [DisplayName("s3.versionless-annotation-behind-a-delete-marker-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-annmark-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.EnableVersioning(s3, bucket);

        const string key = "contracts/msa-2031.pdf";
        var dataVersion = await VersionedPut(s3, bucket, key, "%PDF-1.7 signed");
        await S3Fidelity.PutAnnotation(s3, bucket, key, "counterparty", "example.com"u8.ToArray());

        var marker = await s3.DeleteObjectAsync(bucket, key);
        Ensure(marker.DeleteMarker == "true", $"the plain DELETE answered DeleteMarker {Py.Repr(marker.DeleteMarker)}, VersionId {Py.Repr(marker.VersionId)}");
        var markerVersion = marker.VersionId;
        AssertVersionId(markerVersion, "the delete marker");
        Ensure(markerVersion != dataVersion, "the delete marker reused the data version's id");

        var noKey = ("NoSuchKey", 404, "The specified key does not exist.");
        const string accepted = "the call was expected to be refused";
        var putRefused = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.PutAnnotation(s3, bucket, key, "retention", "7y"u8.ToArray()), accepted);
        Ensure(putRefused == noKey, $"a versionless PutObjectAnnotation behind the marker gave {S3Fidelity.Repr(putRefused)}");
        var getRefused = await S3Fidelity.ErrorWithStatus(() => S3Fidelity.ReadAnnotation(s3, bucket, key, "counterparty"), accepted);
        Ensure(getRefused == noKey, $"a versionless GetObjectAnnotation behind the marker gave {S3Fidelity.Repr(getRefused)}");
        var listRefused = await S3Fidelity.ErrorWithStatus(
            () => s3.ListObjectAnnotationsAsync(new ListObjectAnnotationsRequest { BucketName = bucket, Key = key }), accepted);
        Ensure(listRefused == noKey, $"a versionless ListObjectAnnotations behind the marker gave {S3Fidelity.Repr(listRefused)}");

        // The data version under the marker still answers by its id, and the refused write left no trace.
        var under = await Names(s3, bucket, key, dataVersion);
        Ensure(under is ["counterparty"], $"the data version under the marker lists {Py.Repr(under)}");
        var (payload, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "counterparty", versionId: dataVersion);
        Ensure(payload.AsSpan().SequenceEqual("example.com"u8), $"reading by version id returned {Py.Repr(payload)}");
        var written = await S3Fidelity.PutAnnotation(s3, bucket, key, "jurisdiction", "NY"u8.ToArray(), versionId: dataVersion);
        Ensure(written.ObjectVersionId == dataVersion, "a write naming the data version behind the marker landed on another version");
        var (kept, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "jurisdiction", versionId: dataVersion);
        Ensure(kept.AsSpan().SequenceEqual("NY"u8), "the write by version id read back other bytes");

        await s3.DeleteObjectAsync(bucket, key, markerVersion);
        var landed = await S3Fidelity.PutAnnotation(s3, bucket, key, "retention", "7y"u8.ToArray());
        Ensure(landed.ObjectVersionId == dataVersion, "with the marker removed the versionless write did not land on the data version");
        var now = await Names(s3, bucket, key);
        Ensure(now is ["counterparty", "jurisdiction", "retention"], $"with the marker removed the key lists {Py.Repr(now)}");
        var (read, _) = await S3Fidelity.ReadAnnotation(s3, bucket, key, "retention");
        Ensure(read.AsSpan().SequenceEqual("7y"u8), "the versionless write read back other bytes");
    }

    /// <summary>Sorted annotation names on the key (or one of its versions), across all pages.</summary>
    private static async Task<List<string>> Names(AmazonS3Client s3, string bucket, string key, string? versionId = null)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectAnnotationsAsync(
                new ListObjectAnnotationsRequest { BucketName = bucket, Key = key, VersionId = versionId, ContinuationToken = token });
            names.AddRange(S3Fidelity.AnnotationNames(page));
            token = page.NextContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Fail unless <paramref name="version"/> is a real S3 version id, not empty and not the null version.</summary>
    private static void AssertVersionId(string? version, string what) =>
        Ensure(
            version is not null and not "null" && Regex.IsMatch(version, @"\A[A-Za-z0-9._-]{16,1024}\z"),
            $"{what} carries version id {Py.Repr(version)}");

    /// <summary>Write the key until it gets a real version id: newly enabled versioning takes a moment.</summary>
    private static async Task<string> VersionedPut(AmazonS3Client s3, string bucket, string key, string body)
    {
        for (var i = 0; i < 10; i++)
        {
            var version = (await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body })).VersionId ?? "null";
            if (version != "null")
            {
                AssertVersionId(version, "the object write");
                return version;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        throw Fail("versioning was enabled, yet ten writes still got the null version id");
    }
}

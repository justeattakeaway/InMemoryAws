// Translated from behavioral/s3/check_s3_csvcols_delete_marker_hides_latest_get_rejected_nosuchkey.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-delete-marker-hides-latest-get-rejected-nosuchkey</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsDeleteMarkerHidesLatestGetRejectedNosuchkey
{
    /// <summary>
    /// After a plain delete the latest GET is rejected NoSuchKey, yet the pre-delete VersionId still
    /// derives the exact same unique/duplicate columns a download-and-identify job depends on — recovery
    /// by VersionId must restore the CSV's full semantics, not merely its raw bytes.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-delete-marker-hides-latest-get-rejected-nosuchkey")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, put) = await Carve(ctx);
        var marker = await s3.DeleteObjectAsync(bucket, SeedKey);
        Ensure(marker.DeleteMarker == "true", $"a delete in a versioned bucket creates a delete marker; got {Py.Repr((marker.DeleteMarker, marker.VersionId))}");
        var code = (await S3Fidelity.Error(() => s3.GetObjectAsync(bucket, SeedKey))).Code;
        Ensure(code == "NoSuchKey", $"a key whose latest version is a delete marker must be NoSuchKey; got {Py.Repr(code)}");
        var (body, _) = await GetBytes(s3, bucket, SeedKey, r => r.VersionId = put!.VersionId);
        Ensure(body.AsSpan().SequenceEqual(SeedBytes), $"positive control: the pre-delete version still downloads; got {Py.Repr(body[..Math.Min(80, body.Length)])}");
        var recovered = Derive(body);
        Ensure(
            recovered.Answers(Unique, Duplicate),
            "the pre-delete version must still derive the original unique/duplicate columns even though "
            + $"the unqualified GET a plain download would use is rejected; derived {recovered}");
    }
}

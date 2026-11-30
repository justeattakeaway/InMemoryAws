// Translated from behavioral/s3/check_s3_csvcols_transfer_download_fileobj_matches_get_object_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-transfer-download-fileobj-matches-get-object-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsTransferDownloadFileobjMatchesGetObjectBytes
{
    /// <summary>
    /// download_fileobj (HeadObject, then ranged or whole GETs) yields the same bytes and derived
    /// answer as a plain GetObject of the same object.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-transfer-download-fileobj-matches-get-object-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx);
        // s3.download_fileobj(bucket, key, buf): the transfer manager's HeadObject, then ranged GetObjects.
        var managed = await S3Fidelity.CliDownload(s3, bucket, SeedKey);
        var (plain, _) = await GetBytes(s3, bucket, SeedKey);
        Ensure(plain.AsSpan().SequenceEqual(SeedBytes), $"positive control: GetObject returns the stored bytes; got {Py.Repr(plain[..Math.Min(120, plain.Length)])}");
        Ensure(
            managed.AsSpan().SequenceEqual(plain),
            $"the transfer-manager download must equal GetObject's {plain.Length} bytes; got {managed.Length}: "
            + Py.Repr(managed[..Math.Min(120, managed.Length)]));
        var got = Derive(managed);
        Ensure(Py.Equal(got.Duplicate, Duplicate), $"the managed download must still derive {Py.Repr(Duplicate)}; got {got}");
    }
}

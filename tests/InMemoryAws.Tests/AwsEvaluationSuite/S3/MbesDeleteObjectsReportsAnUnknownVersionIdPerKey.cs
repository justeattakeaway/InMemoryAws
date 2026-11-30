// Translated from behavioral/s3/check_mbes_delete_objects_reports_an_unknown_version_id_per_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-delete-objects-reports-an-unknown-version-id-per-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeleteObjectsReportsAnUnknownVersionIdPerKey
{
    private const string BogusVid = "sim2realnosuchversionid0000";

    /// <summary>
    /// DeleteObjects reports an unknown version id as a per-key NoSuchVersion even when Quiet
    /// suppresses the matching Deleted entry, so a purge loop reading only Errors still sees it; the
    /// valid pair's silent removal is the positive control proving Quiet only ate the success side.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-delete-objects-reports-an-unknown-version-id-per-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "auth");
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        var vid = await Put(s3, bucket, key, File1);
        var keep = await Put(s3, bucket, key, File1);

        var resp = await S3Fidelity.DeleteKeys(
            s3,
            bucket,
            [new KeyVersion { Key = key, VersionId = vid }, new KeyVersion { Key = key, VersionId = BogusVid }],
            quiet: true);
        Ensure(
            (resp.DeletedObjects ?? []).Count == 0,
            $"Quiet=True must suppress the Deleted entry for the valid pair; got {Py.Repr((resp.DeletedObjects ?? []).Select(d => (d.Key, d.VersionId)).ToList())}");
        var errors = resp.DeleteErrors ?? [];
        Ensure(errors.Count == 1, $"the bogus pair must still produce exactly one Errors entry under Quiet; got {S3Fidelity.DeleteErrorsRepr(resp)}");
        var err = errors[0];
        var repr = $"{{'Key': {Py.Repr(err.Key)}, 'VersionId': {Py.Repr(err.VersionId)}, 'Code': {Py.Repr(err.Code)}, 'Message': {Py.Repr(err.Message)}}}";
        Ensure(err.Code == "NoSuchVersion", $"the per-key code must be NoSuchVersion; got {repr}");
        Ensure(err.Message == NoSuchVersionMessage, $"the per-key message must be the stock NoSuchVersion text; got {repr}");
        Ensure((err.Key, err.VersionId) == (key, BogusVid), $"the Errors entry must echo the Key and VersionId it refused; got {repr}");

        var left = (await Entries(s3, bucket)).Select(e => e.VersionId).ToList();
        Ensure(
            left.SequenceEqual([keep]),
            $"the valid pair's deletion must have actually happened despite Quiet hiding it, leaving only the untouched version; got {Py.Repr(left)}");
    }
}

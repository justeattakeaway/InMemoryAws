// Translated from behavioral/s3/check_s3_txtsim_overwritten_text_file_keeps_both_versions.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-overwritten-text-file-keeps-both-versions</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimOverwrittenTextFileKeepsBothVersions
{
    private static byte[] First => "Production data for e-commerce system"u8.ToArray();
    private static byte[] Second => "Archived records from 2021 migration"u8.ToArray();

    /// <summary>
    /// Overwriting a text file in a versioned bucket makes GetObject return the new body by
    /// default, keeps the old body readable by its VersionId, and lists exactly two versions newest
    /// first with only the newest IsLatest — the shape a restore after an overwrite depends on.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-overwritten-text-file-keeps-both-versions")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-prod");
        var s3 = ctx.S3;
        var v1 = (await Put(s3, name, "prod_data.txt", First)).VersionId;
        var v2 = (await Put(s3, name, "prod_data.txt", Second)).VersionId;
        Ensure(
            !string.IsNullOrEmpty(v1) && !string.IsNullOrEmpty(v2) && v1 != v2,
            $"two PUTs must mint two distinct version ids; got {Py.Repr(v1)}, {Py.Repr(v2)}");

        using (var latest = await S3Fidelity.GetObject(s3, name, "prod_data.txt"))
        {
            var body = await S3Fidelity.ReadBody(latest);
            Ensure(
                body.AsSpan().SequenceEqual(Second) && latest.VersionId == v2,
                $"GetObject with no VersionId must return the latest write and its id {Py.Repr((Second, v2))}");
        }

        var old = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, name, "prod_data.txt", r => r.VersionId = v1));
        Ensure(old.AsSpan().SequenceEqual(First), $"the prior version must stay readable by id; it read {Py.Repr(old)}");

        var versions = ((await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = name, Prefix = "prod_data.txt" })).Versions ?? [])
            .Where(v => v.IsDeleteMarker != true)
            .ToList();
        var shape = versions.Select(v => (v.VersionId, v.IsLatest)).ToList();
        var want = new List<(string, bool?)> { (v2, true), (v1, false) };
        Ensure(
            shape.SequenceEqual(want),
            $"ListObjectVersions must list both, newest first, only the newest IsLatest: {Py.Repr(want)}; it listed {Py.Repr(shape)}");
        var keys = await Keys(s3, name);
        Ensure(keys.SequenceEqual(["prod_data.txt"]), $"the current listing must show the key once; it shows {Py.Repr(keys)}");
    }
}

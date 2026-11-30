// Translated from behavioral/s3/check_s3_txtsim_get_unknown_version_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-get-unknown-version-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimGetUnknownVersionIdRejected
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>The exact message S3 returns for a well-formed VersionId it never issued.</summary>
    private const string NoSuchVersionMsg = "The specified version does not exist.";

    /// <summary>
    /// GetObject with VersionId='null' on a bucket versioned before its first write is NoSuchVersion,
    /// since 'null' was never issued, while the version id the PUT returned still reads back the body.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-get-unknown-version-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-target");
        var s3 = ctx.S3;
        var vid = (await Put(s3, name, "dev_data.txt", Body)).VersionId;

        var (code, _, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, name, "dev_data.txt", r => r.VersionId = "null"));
        Ensure(
            code == "NoSuchVersion",
            $"GetObject with VersionId='null' (never issued on a bucket versioned before its first write) returned {Py.Repr(code)}; real S3 returns NoSuchVersion");
        Ensure(message == NoSuchVersionMsg, $"NoSuchVersion must carry S3's own message {Py.Repr(NoSuchVersionMsg)}; got {Py.Repr(message)}");
        var got = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, name, "dev_data.txt", r => r.VersionId = vid));
        Ensure(got.AsSpan().SequenceEqual(Body), $"control: the issued version {Py.Repr(vid)} must read back {Py.Repr(Body)}; got {Py.Repr(got)}");
    }
}

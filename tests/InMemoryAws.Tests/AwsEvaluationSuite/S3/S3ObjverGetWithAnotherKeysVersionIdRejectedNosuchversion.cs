// Translated from behavioral/s3/check_s3_objver_get_with_another_keys_version_id_rejected_nosuchversion.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-with-another-keys-version-id-rejected-nosuchversion</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetWithAnotherKeysVersionIdRejectedNosuchversion
{
    /// <summary>
    /// A VersionId is scoped to its own key, not global: GetObject(prod_data.txt, archive's
    /// VersionId) is refused NoSuchVersion (404), never served archive's bytes under prod's name.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-with-another-keys-version-id-rejected-nosuchversion")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-nsv-");
        var puts = await SeedEstate(ctx, bucket);

        var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.GetObject(s3, bucket, ProdKey, r => r.VersionId = puts.Archive.VersionId));
        Ensure(
            (code, status) == ("NoSuchVersion", 404),
            $"another key's version id must be refused NoSuchVersion/404; got {Py.Repr((code, status))}");
        Ensure(
            message == "The specified version does not exist.",
            $"NoSuchVersion must carry its known message; got {Py.Repr(message)}");
        var current = (await Latest(s3, bucket)).Select(v => (v.Key, v.VersionId)).OrderBy(v => v.Key, StringComparer.Ordinal).ToList();
        var want = new[] { (ProdKey, puts.Prod.VersionId), (ArchiveKey, puts.Archive.VersionId) }.OrderBy(v => v.Item1, StringComparer.Ordinal).ToList();
        Ensure(current.SequenceEqual(want), $"the refused read must change nothing; the current versions are {Py.Repr(current)}");
        var body = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, bucket, ArchiveKey, r => r.VersionId = puts.Archive.VersionId));
        Ensure(
            body.AsSpan().SequenceEqual(ArchiveBody),
            $"positive control: the same id under its OWN key returns archive_data.txt's bytes; got {Py.Repr(body)}");
    }
}

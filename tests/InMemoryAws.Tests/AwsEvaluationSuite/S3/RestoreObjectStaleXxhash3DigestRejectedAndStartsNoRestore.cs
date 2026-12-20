// Translated from behavioral/s3/check_restore_object_stale_xxhash3_digest_rejected_and_starts_no_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-stale-xxhash3-digest-rejected-and-starts-no-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectStaleXxhash3DigestRejectedAndStartsNoRestore
{
    private const string Check = "restore-object-stale-xxhash3-digest-rejected-and-starts-no-restore";
    private const string Twin = "vault/twin.bin";
    private const string Cold = "vault/cold.bin";

    /// <summary>
    /// RestoreObject validates an XXHASH3 request digest: a digest of other bytes is BadDigest and
    /// leaves the GLACIER object with no restore, while the request's own digest starts one (202).
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity-upload.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-stale-xxhash3-digest-rejected-and-starts-no-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xxh3rst-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var key in new[] { Twin, Cold })
        {
            await S3Fidelity.PutArchived(s3, bucket, key, [.. Enumerable.Repeat(Encoding.UTF8.GetBytes(key), 16).SelectMany(b => b)]);
        }

        // _restore(s3, bucket, key, digest_of): a Bulk one-day restore declaring XXHASH3, its header
        // set to digest_of(body) (or, without one, the SDK's own digest of the body).
        Task<(int Status, string? Code, string? Message)> Restore(string key, Func<byte[], string>? digestOf = null) =>
            S3Fidelity.RestoreWithChecksum(ctx, bucket, key, S3Fidelity.RestoreRequestXml(1, "Bulk"), "XXHASH3", digestOf ?? Xxhash3);

        var (status, _, _) = await Restore(Twin, Xxhash3);
        Ensure(status == 202, $"a restore carrying its own XXHASH3 digest returned HTTP {status}, not 202");
        var twin = await S3Fidelity.RestoreHeader(s3, bucket, Twin);
        Ensure(twin == "ongoing-request=\"true\"", $"the twin object reports Restore={Py.Repr(twin)} after an accepted restore");

        var stale = Xxhash3("<RestoreRequest><Days>9</Days></RestoreRequest>"u8.ToArray());
        var got = Refusal(await Restore(Cold, _ => stale));
        var want = ("BadDigest", "The XXHASH3 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"a RestoreObject with a stale XXHASH3 digest answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var (cold, coldRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Cold);
        Ensure(cold.StorageClass?.Value == "GLACIER", $"the refused object's class is {Py.Repr(cold.StorageClass?.Value)}");
        Ensure(coldRestore is null, $"the refused restore left Restore={Py.Repr(coldRestore)} on the object");

        (status, _, _) = await Restore(Cold);
        Ensure(status == 202, $"the same restore with the SDK's XXHASH3 digest returned HTTP {status}, not 202");
        coldRestore = await S3Fidelity.RestoreHeader(s3, bucket, Cold);
        Ensure(coldRestore == "ongoing-request=\"true\"", $"after the accepted restore the object reports Restore={Py.Repr(coldRestore)}");

        var again = Refusal(await Restore(Cold));
        want = ("RestoreAlreadyInProgress", "Object restore is already in progress", 409);
        Ensure(again == want, $"a second restore of the restoring object answered {Py.Repr(again)}, expected {Py.Repr(want)}");
    }

    private static string Xxhash3(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH3", data);

    /// <summary><c>_refusal(fn)</c>: (code, message, HTTP status) of the refusal; a success fails the check.</summary>
    private static (string? Code, string? Message, int Status) Refusal((int Status, string? Code, string? Message) answer)
    {
        Ensure(answer.Status >= 300, $"expected the request to be refused, but it succeeded: HTTP {answer.Status}");
        return (answer.Code, answer.Message, answer.Status);
    }
}

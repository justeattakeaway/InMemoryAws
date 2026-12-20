// Translated from behavioral/s3/check_restore_object_xxhash64_mismatch_rejected_and_matching_digest_starts_restore.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-xxhash64-mismatch-rejected-and-matching-digest-starts-restore</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectXxhash64MismatchRejectedAndMatchingDigestStartsRestore
{
    private const string Check = "restore-object-xxhash64-mismatch-rejected-and-matching-digest-starts-restore";
    private const string ArchivedKey = "cold/archive-record.dat";

    /// <summary>
    /// RestoreObject on a GLACIER object refuses an XXHASH64 that does not match its request body with
    /// BadDigest and starts no restore; the matching XXHASH64 is accepted and the restore begins.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/checking-object-integrity.html
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-xxhash64-mismatch-rejected-and-matching-digest-starts-restore")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rx64-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        byte[] payload = [.. Enumerable.Repeat("archived ledger row\n"u8.ToArray(), 40).SelectMany(b => b)];
        await S3Fidelity.PutArchived(s3, bucket, ArchivedKey, payload);

        // _restore(s3, bucket, corrupt): the XXHASH64 header computed from the signed body; corrupt
        // digests the body with one byte appended, so only its value is wrong.
        Task<(int Status, string? Code, string? Message)> Restore(bool corrupt) =>
            S3Fidelity.RestoreWithChecksum(
                ctx, bucket, ArchivedKey, S3Fidelity.RestoreRequestXml(1, "Bulk"), "XXHASH64",
                body => S3Fidelity.AnnotationChecksum("XXHASH64", corrupt ? [.. body, (byte)'!'] : body));

        var got = Refusal(await Restore(corrupt: true), "an XXHASH64 that does not match its body");
        var want = ("BadDigest", "The XXHASH64 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"RestoreObject with a mismatched XXHASH64: expected {Py.Repr(want)}, got {Py.Repr(got)}");
        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, ArchivedKey);
        Ensure(head.StorageClass?.Value == "GLACIER", $"archived object class is {Py.Repr(head.StorageClass?.Value)}");
        Ensure(restore is null, $"the refused RestoreObject left Restore={Py.Repr(restore)}");

        var (status, _, _) = await Restore(corrupt: false);
        Ensure(status == 202, $"the matching XXHASH64 restore answered HTTP {status}, expected 202");

        // The restore marker may lag the 202; a Bulk restore takes hours, so it stays ongoing here.
        var budgetS = Math.Min(60.0, ctx.TimeLeftSeconds - 30);
        var clock = FidelityTime.StartNew();
        string? marker;
        while (true)
        {
            marker = await S3Fidelity.RestoreHeader(s3, bucket, ArchivedKey);
            if (!string.IsNullOrEmpty(marker) || clock.Elapsed.TotalSeconds > budgetS)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(marker == "ongoing-request=\"true\"", $"HeadObject after the accepted restore reports Restore={Py.Repr(marker)}, expected an ongoing restore");
        var again = Refusal(await Restore(corrupt: false), "a second restore while the first is ongoing");
        want = ("RestoreAlreadyInProgress", "Object restore is already in progress", 409);
        Ensure(again == want, $"a second matching restore while one runs: expected {Py.Repr(want)}, got {Py.Repr(again)}");
    }

    /// <summary><c>_refusal(fn, what)</c>: (code, message, HTTP status) of the refusal; a success fails the check.</summary>
    private static (string? Code, string? Message, int Status) Refusal((int Status, string? Code, string? Message) answer, string what)
    {
        Ensure(answer.Status >= 300, $"RestoreObject accepted {what}: HTTP {answer.Status}");
        return (answer.Code, answer.Message, answer.Status);
    }
}

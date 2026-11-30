// Translated from behavioral/s3/check_s3_txtsim_get_stale_if_match_rejected_precondition_failed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-get-stale-if-match-rejected-precondition-failed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimGetStaleIfMatchRejectedPreconditionFailed
{
    private static byte[] First => "Production data for e-commerce system"u8.ToArray();
    private static byte[] Second => "Archived records from 2021 migration"u8.ToArray();

    private const string PreconditionFailed = "PreconditionFailed";
    private const string PreconditionMsg = "At least one of the pre-conditions you specified did not hold";
    private const string NoSuchKey = "NoSuchKey";
    private const string NoSuchKeyMsg = "The specified key does not exist.";

    /// <summary>
    /// GetObject conditioned on IfMatch=&lt;a superseded ETag&gt; is PreconditionFailed; once the key is
    /// deleted outright the SAME IfMatch is NoSuchKey instead, so a reader pinning an ETag can tell
    /// "it changed" apart from "it is gone" -- and restoring the key makes the call succeed again.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-get-stale-if-match-rejected-precondition-failed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var name = await MakeBucket(ctx, FidelityContext.UniqueName("sim2real-txtsim-") + "-prod");
        var s3 = ctx.S3;
        const string key = "prod_data.txt";
        var stale = (await Put(s3, name, key, First)).ETag;
        var current = (await Put(s3, name, key, Second)).ETag;
        Ensure(stale != current, $"two different bodies must have two ETags; both are {Py.Repr(stale)}");

        // Positive control before any break: the current ETag is honoured.
        var got = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, name, key, r => r.EtagToMatch = current));
        Ensure(got.AsSpan().SequenceEqual(Second), $"control: IfMatch on the current ETag must return {Py.Repr(Second)}; got {Py.Repr(got)}");

        var err = await Error(() => S3Fidelity.GetObject(s3, name, key, r => r.EtagToMatch = stale));
        Ensure(
            err == (PreconditionFailed, PreconditionMsg),
            $"IfMatch on a superseded ETag must be {Py.Repr((PreconditionFailed, PreconditionMsg))}; got {Py.Repr(err)}");

        // Break exactly one thing: delete the key outright instead of overwriting it again.
        var deleted = await s3.DeleteObjectAsync(name, key);
        Ensure(
            deleted.DeleteMarker == "true",
            $"the bucket is versioned, so deleting the key must create a delete marker; got {Py.Repr((deleted.DeleteMarker, deleted.VersionId))}");
        err = await Error(() => S3Fidelity.GetObject(s3, name, key, r => r.EtagToMatch = current));
        Ensure(
            err == (NoSuchKey, NoSuchKeyMsg),
            $"IfMatch on the still-current ETag over a delete marker must be {Py.Repr((NoSuchKey, NoSuchKeyMsg))}, "
            + $"not {Py.Repr(PreconditionFailed)} -- the key's absence is resolved before any precondition is evaluated; got {Py.Repr(err)}");

        // Restore: re-putting the identical bytes reproduces the same ETag, and the identical IfMatch
        // call that just failed succeeds again.
        var restored = (await Put(s3, name, key, Second)).ETag;
        Ensure(
            restored == current,
            $"re-putting the identical bytes onto an SSE-S3 bucket must reproduce the same ETag; got {Py.Repr(restored)}, want {Py.Repr(current)}");
        got = await S3Fidelity.ReadBody(await S3Fidelity.GetObject(s3, name, key, r => r.EtagToMatch = restored));
        Ensure(got.AsSpan().SequenceEqual(Second), $"restore: IfMatch on the restored ETag must return {Py.Repr(Second)}; got {Py.Repr(got)}");
    }

    /// <summary><c>_error(fn)</c>: (code, message) of the refusal.</summary>
    private static async Task<(string?, string?)> Error(Func<Task> call)
    {
        var (code, _, message) = await S3Fidelity.BotoError(call);
        return (code, message);
    }
}

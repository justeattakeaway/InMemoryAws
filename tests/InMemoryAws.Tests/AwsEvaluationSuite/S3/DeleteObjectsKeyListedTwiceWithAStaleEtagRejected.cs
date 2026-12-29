// Translated from behavioral/s3/check_delete_objects_key_listed_twice_with_a_stale_etag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-key-listed-twice-with-a-stale-etag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsKeyListedTwiceWithAStaleEtagRejected
{
    private const string Check = "delete-objects-key-listed-twice-with-a-stale-etag-rejected";
    private const string Key = "guarded/ledger.txt";
    private const string Precondition = "At least one of the pre-conditions you specified did not hold";
    private static readonly byte[] First = "first revision of the ledger"u8.ToArray();
    private static readonly byte[] Second = "second revision, the one stored now"u8.ToArray();

    /// <summary>
    /// DeleteObjects naming one key twice under the ETag of an overwritten revision reports one
    /// PreconditionFailed error for the key and keeps the object; the same pair under the current
    /// ETag deletes it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-key-listed-twice-with-a-stale-etag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dupetag-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var stale = (await S3BucketCompare.Put(s3, bucket, Key, First)).ETag;
        var current = (await S3BucketCompare.Put(s3, bucket, Key, Second)).ETag;
        Ensure(stale != current, $"two different bodies produced one ETag {Py.Repr(current)}");

        var refused = await S3Fidelity.DeleteObjectsAnswer(
            s3, bucket, new KeyVersion { Key = Key, ETag = stale }, new KeyVersion { Key = Key, ETag = stale });
        var deleted = S3Fidelity.DeletedKeys(refused);
        Ensure(deleted.Count == 0, $"entries under a stale ETag were reported deleted: {Py.Repr(deleted)}");
        var errors = S3Fidelity.DeleteErrors(refused);
        Ensure(errors.SequenceEqual([(Key, "PreconditionFailed", Precondition)]), $"the stale-ETag pair was reported as {Py.Repr(errors)}");

        using var kept = await s3.GetObjectAsync(bucket, Key);
        var body = await S3Fidelity.ReadBody(kept);
        Ensure(
            body.AsSpan().SequenceEqual(Second) && kept.ETag == current,
            $"after the refused delete the key holds {Py.Repr(body)} with ETag {Py.Repr(kept.ETag)}");

        var allowed = await S3Fidelity.DeleteObjectsAnswer(
            s3, bucket, new KeyVersion { Key = Key, ETag = current }, new KeyVersion { Key = Key, ETag = current });
        Ensure(S3VersionedBatchDeletes.NoErrors(allowed), $"the current-ETag pair produced errors: {S3Fidelity.DeleteErrorsRepr(allowed)}");
        var goneKeys = S3Fidelity.DeletedKeys(allowed).Distinct(StringComparer.Ordinal).ToList();
        Ensure(goneKeys.SequenceEqual([Key]), $"the current-ETag pair reported {Py.Repr(goneKeys)} deleted");
        var gone = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, Key), "expected the call to be refused, but it succeeded");
        Ensure(
            gone == ("NoSuchKey", "The specified key does not exist."),
            $"reading the key after the conditional delete answered {S3Fidelity.Repr(gone)}");
    }
}

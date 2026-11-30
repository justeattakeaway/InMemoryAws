// Translated from behavioral/s3/check_directory_bucket_delete_objects_size_mismatch_entry_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-objects-size-mismatch-entry-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectsSizeMismatchEntryRejected
{
    private const string EntryCode = "412 Precondition Failed";

    private const string PreconditionMessage = "At least one of the pre-conditions you specified did not hold";

    private static readonly byte[] MatchedBody = "removed when its size matches"u8.ToArray();

    private static readonly byte[] GuardedBody = "stays because the batch names the wrong size"u8.ToArray();

    /// <summary>
    /// In a directory-bucket DeleteObjects, an entry whose Size is not the object's fails alone with
    /// a 412 Precondition Failed entry and keeps its object, while the matching entry is deleted.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-objects-size-mismatch-entry-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await S3Fidelity.FirstZoneDirectoryBucket(ctx, "sim2real-dbs-");
        const string matched = "batch/matched.bin";
        const string guarded = "batch/guarded.bin";

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = matched, InputStream = new MemoryStream(MatchedBody) });
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = guarded, InputStream = new MemoryStream(GuardedBody) });
        var matchedValue = (await s3.GetObjectMetadataAsync(bucket, matched)).ContentLength;
        var guardedValue = (await s3.GetObjectMetadataAsync(bucket, guarded)).ContentLength;

        var answer = await S3Fidelity.DeleteObjectsAnswer(
            s3,
            bucket,
            new KeyVersion { Key = matched, Size = matchedValue },
            new KeyVersion { Key = guarded, Size = guardedValue + 1 });
        var deleted = S3Fidelity.DeletedKeys(answer);
        var errors = S3Fidelity.DeleteErrors(answer);
        Ensure(deleted.SequenceEqual([matched]), $"Deleted named {Py.Repr(deleted)}, expected only the matched key");
        Ensure(
            errors.SequenceEqual([(guarded, EntryCode, PreconditionMessage)]),
            $"Errors were {Py.Repr(errors.Select(e => new object?[] { e.Key, e.Code, e.Message }).ToList())}, expected one entry for the guarded key with code {Py.Repr(EntryCode)}");

        var listed = await S3Fidelity.SortedKeys(s3, bucket);
        Ensure(listed.SequenceEqual([guarded]), $"after the batch the bucket lists {Py.Repr(listed)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, guarded);
        Ensure(kept.SequenceEqual(GuardedBody), $"the guarded object now reads {Py.Repr(kept)}");

        var retry = await S3Fidelity.DeleteObjectsAnswer(s3, bucket, new KeyVersion { Key = guarded, Size = guardedValue });
        var again = S3Fidelity.DeletedKeys(retry);
        Ensure(
            again.SequenceEqual([guarded]) && (retry.DeleteErrors ?? []).Count == 0,
            $"the batch with the guarded key's true value answered Deleted={Py.Repr(again)} Errors={(retry.DeleteErrors is { Count: > 0 } ? Py.Repr(S3Fidelity.DeleteErrors(retry).Select(e => e.Code).ToList()) : "None")}");
        var gone = await S3Fidelity.ClientError(() => s3.GetObjectAsync(bucket, guarded), "the call succeeded where a refusal was expected");
        Ensure(gone == ("NoSuchKey", "The specified key does not exist."), $"reading the guarded key after its matched delete answered {S3Fidelity.Repr(gone)}");
    }
}

// Translated from behavioral/s3/check_delete_objects_with_a_key_listed_twice_removes_it_without_errors.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-with-a-key-listed-twice-removes-it-without-errors</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWithAKeyListedTwiceRemovesItWithoutErrors
{
    private const string Check = "delete-objects-with-a-key-listed-twice-removes-it-without-errors";
    private const string Doomed = "repeat/listed-twice.txt";
    private const string Kept = "repeat/kept.txt";

    /// <summary>
    /// A DeleteObjects request naming one key twice deletes that key and reports no error,
    /// while a key the request does not name keeps its bytes.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-with-a-key-listed-twice-removes-it-without-errors")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dupdel-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3BucketCompare.Put(s3, bucket, Doomed, "to be removed"u8.ToArray());
        await S3BucketCompare.Put(s3, bucket, Kept, "stays put"u8.ToArray());

        var resp = await S3Fidelity.DeleteKeys(s3, bucket, [Doomed, Doomed]);
        Ensure((resp.DeleteErrors ?? []).Count == 0, $"a key listed twice produced per-key errors: {S3Fidelity.DeleteErrorsRepr(resp)}");
        var deleted = S3Fidelity.DeletedKeys(resp).Distinct().ToList();
        Ensure(deleted.SequenceEqual([Doomed]), $"Deleted named {Py.Repr(deleted)}, expected only {Py.Repr(Doomed)}");

        var gone = await S3Fidelity.Refusal(() => s3.GetObjectAsync(bucket, Doomed));
        Ensure(gone == ("NoSuchKey", "The specified key does not exist."), $"reading the deleted key answered {S3Fidelity.Repr(gone)}");
        var kept = await S3Fidelity.GetBytes(s3, bucket, Kept);
        Ensure(kept.AsSpan().SequenceEqual("stays put"u8), $"the unnamed key now holds {Py.Repr(kept)}");

        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket, "repeat/");
        Ensure(listed.SequenceEqual([Kept]), $"the listing after the delete holds {Py.Repr(listed)}");
    }
}

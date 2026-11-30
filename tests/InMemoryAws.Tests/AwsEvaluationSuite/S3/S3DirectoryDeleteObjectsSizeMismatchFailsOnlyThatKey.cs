// Translated from behavioral/s3/check_s3_directory_delete_objects_size_mismatch_fails_only_that_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-directory-delete-objects-size-mismatch-fails-only-that-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3DirectoryDeleteObjectsSizeMismatchFailsOnlyThatKey
{
    /// <summary>DeleteObjects reports a failed precondition per entry with the status line as its Code.</summary>
    private const string EntryCode = "412 Precondition Failed";

    private const string EntryMessage = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// In a directory-bucket DeleteObjects, an entry whose Size differs fails alone as
    /// a 412 Precondition Failed while the entry with the right Size is deleted.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-directory-delete-objects-size-mismatch-fails-only-that-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dbt", S3Fidelity.ExpressZoneId);

        const string exact = "batch/exact.txt";
        const string stale = "batch/stale.txt";
        var exactBody = "seven!!"u8.ToArray();
        var staleBody = "twelve bytes"u8.ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = exact, InputStream = new MemoryStream(exactBody) });
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = stale, InputStream = new MemoryStream(staleBody) });

        var output = await S3Fidelity.DeleteObjectsAnswer(
            data,
            bucket,
            new KeyVersion { Key = exact, Size = exactBody.Length },
            new KeyVersion { Key = stale, Size = staleBody.Length - 1 });
        var deleted = (output.DeletedObjects ?? []).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(deleted.SequenceEqual([exact]), $"Deleted held {Py.Repr(deleted)}, expected only {Py.Repr(exact)}");
        var errors = S3Fidelity.DeleteErrors(output);
        Ensure(
            errors.SequenceEqual([(stale, EntryCode, EntryMessage)]),
            $"Errors held [{string.Join(", ", errors.Select(e => $"({Py.Repr(e.Key)}, {Py.Repr(e.Code)}, {Py.Repr(e.Message)})"))}], expected one '412 Precondition Failed' entry for {Py.Repr(stale)}");

        var left = ((await data.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "batch/" })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(left.SequenceEqual([stale]), $"after the batch the bucket lists {Py.Repr(left)}, expected only {Py.Repr(stale)}");
        var survivor = await S3Fidelity.GetBytes(data, bucket, stale);
        Ensure(survivor.SequenceEqual(staleBody), $"the refused entry's bytes changed to {Py.Repr(survivor)}");

        var retry = await S3Fidelity.DeleteObjectsAnswer(data, bucket, new KeyVersion { Key = stale, Size = staleBody.Length });
        var again = (retry.DeletedObjects ?? []).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(
            again.SequenceEqual([stale]) && (retry.DeleteErrors ?? []).Count == 0,
            $"the corrected Size gave Deleted={Py.Repr(again)} Errors={(retry.DeleteErrors is { Count: > 0 } ? Py.Repr(S3Fidelity.DeleteErrors(retry).Select(e => e.Code).ToList()) : "None")}");
        var gone = await S3Fidelity.ClientError(() => data.GetObjectMetadataAsync(bucket, stale), "the call was expected to be refused but returned a success");
        Ensure(gone.Code == "404", $"HeadObject after the corrected batch gave {S3Fidelity.Repr(gone)}, expected code '404'");
    }
}

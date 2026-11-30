// Translated from behavioral/s3/check_mbes_delete_objects_rejects_an_empty_batch.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-delete-objects-rejects-an-empty-batch</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeleteObjectsRejectsAnEmptyBatch
{
    /// <summary>
    /// DeleteObjects with zero objects is MalformedXML/400 even under Quiet=True, not a silent no-op.
    ///
    /// A purge loop that treats Quiet's suppressed response as license to send a trailing empty batch
    /// must still see this rejection, not a quiet success. The positive control deletes one real version.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-delete-objects-rejects-an-empty-batch")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "api");
        var service = Service(bucket);
        var key = $"{service}-file1.txt";
        var vid = await Put(s3, bucket, key, File1);

        var (code, status, message) = await Error(() => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [], Quiet = true }));
        Ensure((code, status) == ("MalformedXML", 400), $"an empty Delete.Objects must be MalformedXML/400 even under Quiet=True; got {Py.Repr(code)}/{status}");
        Ensure(message == MalformedXmlMessage, $"the MalformedXML refusal must carry S3's own message; got {Py.Repr(message)}");
        Ensure((await Entries(s3, bucket)).Select(e => e.VersionId).SequenceEqual([vid]), "the rejected batch must change nothing");

        var output = await s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [new KeyVersion { Key = key, VersionId = vid }] });
        var deleted = (output.DeletedObjects ?? []).Select(d => Deleted(d)).ToList();
        Ensure(
            Py.Equal(deleted, new List<Dictionary<string, object?>> { new() { ["Key"] = key, ["VersionId"] = vid } }),
            $"positive control: a one-entry batch must delete the version; got {Py.Repr(deleted)}");
        Ensure((await Entries(s3, bucket)).Count == 0, "after the control the bucket must hold no history");
    }

    private static Dictionary<string, object?> Deleted(DeletedObject d)
    {
        var entry = new Dictionary<string, object?> { ["Key"] = d.Key };
        if (d.VersionId is not null)
        {
            entry["VersionId"] = d.VersionId;
        }

        if (d.DeleteMarker is not null)
        {
            entry["DeleteMarker"] = d.DeleteMarker;
        }

        if (d.DeleteMarkerVersionId is not null)
        {
            entry["DeleteMarkerVersionId"] = d.DeleteMarkerVersionId;
        }

        return entry;
    }
}

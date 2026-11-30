// Translated from behavioral/s3/check_mbes_delete_objects_caps_a_batch_at_one_thousand_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-delete-objects-caps-a-batch-at-one-thousand-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeleteObjectsCapsABatchAtOneThousandKeys
{
    /// <summary>
    /// 1001 keys in one DeleteObjects is MalformedXML/400, enforced as a schema failure, not a
    /// per-key error; exactly 1000 keys succeeds and, because a versionless delete in a versioned
    /// bucket always writes one, reports 1000 new delete markers.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-delete-objects-caps-a-batch-at-one-thousand-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "data");
        var keys = Enumerable.Range(0, 1001).Select(i => "probe/" + i.ToString("D4", CultureInfo.InvariantCulture)).ToList();

        var (code, status, message) = await Error(() => s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. keys.Select(k => new KeyVersion { Key = k })],
        }));
        Ensure((code, status) == ("MalformedXML", 400), $"a 1001-key batch must be MalformedXML/400; got {Py.Repr(code)}/{status}");
        Ensure(message == MalformedXmlMessage, $"a 1001-key batch's MalformedXML must carry the exact schema-failure message; got {Py.Repr(message)}");
        Ensure((await Entries(s3, bucket)).Count == 0, "the rejected batch must write no marker at all");

        var output = await S3Fidelity.DeleteKeys(s3, bucket, keys.Take(1000));
        var deleted = output.DeletedObjects ?? [];
        Ensure(deleted.Count == 1000, $"positive control: exactly 1000 keys must be accepted; got {deleted.Count}");
        Ensure(deleted.All(d => d.DeleteMarker == true), "each versionless delete in a versioned bucket must report a new delete marker");
        var markers = (await Entries(s3, bucket)).Where(e => e.Kind == "marker").ToList();
        Ensure(markers.Count == 1000, $"the bucket must now list 1000 markers; it lists {markers.Count}");
    }
}

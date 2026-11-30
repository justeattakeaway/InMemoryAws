// Translated from behavioral/s3/check_delete_objects_with_a_mismatched_crc32_checksum_rejected_and_no_delete_marker_lands.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-with-a-mismatched-crc32-checksum-rejected-and-no-delete-marker-lands</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWithAMismatchedCrc32ChecksumRejectedAndNoDeleteMarkerLands
{
    /// <summary>
    /// DeleteObjects with ChecksumAlgorithm CRC32 checks the CRC32 of its body: a CRC32 of other bytes
    /// is refused with BadDigest and lays no delete marker; the matching CRC32 lays one per key.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-with-a-mismatched-crc32-checksum-rejected-and-no-delete-marker-lands")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var tamper = false;
        // _swap_crc32 on before-sign.s3.DeleteObjects: the CRC32 of the body plus a newline.
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (tamper && S3Fidelity.IsDeleteObjects(request))
            {
                S3Fidelity.SetRequestHeader(request, "x-amz-checksum-crc32", S3Fidelity.Crc32B64([.. S3Fidelity.RequestBody(request), (byte)'\n']));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-delcrc-");
        await S3Fidelity.SetVersioning(s3, bucket, VersionStatus.Enabled);
        string[] keys = ["archive/jan.log", "archive/feb.log"];
        foreach (var key in keys.Append("probe/control.log"))
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = $"{key} lines\n" });
        }

        var done = await S3Fidelity.DeleteKeys(s3, bucket, ["probe/control.log"], ChecksumAlgorithm.CRC32);
        var markers = (done.DeletedObjects ?? []).Select(d => d.DeleteMarker).ToList();
        Ensure(markers.SequenceEqual([(bool?)true]),
            $"the control DeleteObjects with a matching CRC32 returned {Deleted(done)}, errors {S3Fidelity.DeleteErrorsRepr(done)}");
        var probe = await Markers(s3, bucket, "probe/");
        Ensure(probe.SequenceEqual(["probe/control.log"]), $"the control left markers on {Py.Repr(probe)}");

        tamper = true;
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, ChecksumAlgorithm = ChecksumAlgorithm.CRC32, Objects = [.. keys.Select(k => new KeyVersion { Key = k })] }),
            "expected DeleteObjects to be refused, but it returned a response");
        Ensure(code == "BadDigest", $"DeleteObjects with a CRC32 of other bytes answered {Py.Repr(code)}");
        Ensure(message == "The CRC32 you specified did not match the calculated checksum.", $"the BadDigest refusal carried the message {Py.Repr(message)}");
        var archive = await Markers(s3, bucket, "archive/");
        Ensure(archive.Count == 0, $"the refused DeleteObjects laid delete markers on {Py.Repr(archive)}");
        foreach (var key in keys)
        {
            var data = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(data.SequenceEqual(Encoding.UTF8.GetBytes($"{key} lines\n")), $"{Py.Repr(key)} now reads {Py.Repr(data)}");
        }

        tamper = false;
        done = await S3Fidelity.DeleteKeys(s3, bucket, keys, ChecksumAlgorithm.CRC32);
        var deleted = (done.DeletedObjects ?? []).Select(d => (d.Key, d.DeleteMarker)).OrderBy(d => d.Key, StringComparer.Ordinal).ToList();
        Ensure(deleted.SequenceEqual(keys.Order(StringComparer.Ordinal).Select(k => (k, (bool?)true))),
            $"the identical batch with a matching CRC32 returned {Deleted(done)}, errors {S3Fidelity.DeleteErrorsRepr(done)}");
        archive = await Markers(s3, bucket, "archive/");
        Ensure(archive.SequenceEqual(keys.Order(StringComparer.Ordinal)), $"after the accepted batch the markers are on {Py.Repr(archive)}");
    }

    /// <summary><c>_markers(s3, bucket, prefix)</c>: keys under <paramref name="prefix"/> that carry a delete marker.</summary>
    private static async Task<List<string>> Markers(IAmazonS3 s3, string bucket, string prefix)
    {
        var listed = await s3.ListVersionsAsync(new ListVersionsRequest { BucketName = bucket, Prefix = prefix });
        return [.. (listed.Versions ?? []).Where(v => v.IsDeleteMarker == true).Select(v => v.Key).Order(StringComparer.Ordinal)];
    }

    private static string Deleted(DeleteObjectsResponse response) =>
        "[" + string.Join(", ", (response.DeletedObjects ?? []).Select(d => $"{{'Key': {Py.Repr(d.Key)}, 'DeleteMarker': {Py.Repr(d.DeleteMarker)}}}")) + "]";
}

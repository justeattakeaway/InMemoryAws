// Translated from behavioral/s3/check_restore_object_wrong_crc64nvme_rejected_and_no_restore_starts.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-wrong-crc64nvme-rejected-and-no-restore-starts</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectWrongCrc64nvmeRejectedAndNoRestoreStarts
{
    private const string Check = "restore-object-wrong-crc64nvme-rejected-and-no-restore-starts";
    private const string Key = "archive/cold-record.bin";

    /// <summary>
    /// RestoreObject on a GLACIER object with a CRC64NVME that does not match its request body is
    /// refused with BadDigest and starts no restore; the matching digest is accepted with 202.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-wrong-crc64nvme-rejected-and-no-restore-starts")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rst-crc64-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await S3Fidelity.PutArchived(s3, bucket, Key, [.. Enumerable.Repeat("\0cold\u0001"u8.ToArray(), 32).SelectMany(b => b)]);

        // _restore(s3, bucket, digest_of): the before-call hook stamps x-amz-checksum-crc64nvme.
        Task<(int Status, string? Code, string? Message)> Restore(Func<byte[], string> digestOf) =>
            S3Fidelity.RestoreWithChecksum(ctx, bucket, Key, S3Fidelity.RestoreRequestXml(1, "Bulk"), "CRC64NVME", digestOf);
        static string Crc64(byte[] data) => S3Fidelity.AnnotationChecksum("CRC64NVME", data);

        var (status, code, message) = await Restore(body => Crc64(body[1..]));
        Ensure(status >= 300, $"the request was accepted, returning HTTP {status}");
        Ensure(
            (code, message) == ("BadDigest", "The CRC64NVME you specified did not match the calculated checksum."),
            $"a CRC64NVME of the body without its first byte gave ({Py.Repr(code)}, {Py.Repr(message)})");
        Ensure(status == 400, $"BadDigest came back with HTTP {status}, expected 400");

        var (before, beforeRestore) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(before.StorageClass?.Value == "GLACIER", $"object class is {Py.Repr(before.StorageClass?.Value)}");
        Ensure(beforeRestore is null, $"the refused RestoreObject left a restore marker {Py.Repr(beforeRestore)} on the object");

        var (accepted, _, _) = await Restore(Crc64);
        Ensure(accepted == 202, $"the first restore with a matching CRC64NVME returned HTTP {accepted}, not 202");

        var clock = FidelityTime.StartNew();
        string? marker;
        while (true)
        {
            marker = await S3Fidelity.RestoreHeader(s3, bucket, Key);
            if (marker is not null || clock.Elapsed.TotalSeconds > 60)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        // Running restores read ongoing-request="true"; finished ones "false" plus an expiry date.
        Ensure(
            (marker ?? "").StartsWith("ongoing-request=\"", StringComparison.Ordinal),
            $"HeadObject after the accepted restore reports Restore={Py.Repr(marker)}, expected a restore marker");
    }
}

// Translated from behavioral/s3/check_delete_objects_refuses_a_checksum_algorithm_outside_its_enum.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-refuses-a-checksum-algorithm-outside-its-enum</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsRefusesAChecksumAlgorithmOutsideItsEnum
{
    private const string AlgorithmHeader = "x-amz-sdk-checksum-algorithm";
    private const string OutsideEnum = "CRC16";

    /// <summary>
    /// A multi-object delete naming a checksum algorithm outside the enum is refused as a whole
    /// and deletes nothing, while the same delete under CRC32C removes exactly the named key.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-refuses-a-checksum-algorithm-outside-its-enum")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // s3.meta.events.register("before-sign.s3.DeleteObjects", _rename_algorithm) while `rename` is on.
        var rename = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (rename && S3Fidelity.IsDeleteObjects(request))
            {
                var sent = S3Fidelity.RequestHeader(request, AlgorithmHeader);
                Ensure(!string.IsNullOrEmpty(sent),
                    $"the SDK sent no {AlgorithmHeader} header; headers: {Py.Repr(request.Headers.Keys.Order(StringComparer.Ordinal).ToList())}");
                S3Fidelity.SetRequestHeader(request, AlgorithmHeader, OutsideEnum);
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-s3-mdck-", client: s3);

        const string kept = "tray/kept.txt";
        const string removed = "tray/removed.txt";
        foreach (var key in new[] { kept, removed })
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
        }

        var keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual([kept, removed]), $"listing after the two writes: {Py.Repr(keys)}");

        rename = true;
        AwsError error;
        try
        {
            error = await S3Fidelity.Error(
                () => s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [new KeyVersion { Key = kept }], Quiet = false }),
                "expected the request to be refused, but it succeeded");
        }
        finally
        {
            rename = false;
        }

        Ensure((int)error.StatusCode == 400, $"refusal status: expected 400, got {(int)error.StatusCode}");
        Ensure(error.Code == "InvalidRequest", $"refusal code: ({Py.Repr(error.Code)}, {Py.Repr(error.Message)})");
        const string expected = $"Value for {AlgorithmHeader} header is invalid.";
        Ensure(error.Message == expected, $"refusal message: expected {Py.Repr(expected)}, got {Py.Repr(error.Message)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual([kept, removed]), $"the refused delete removed a key: listing is {Py.Repr(keys)}");

        var done = await s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket, Objects = [new KeyVersion { Key = removed }], Quiet = false, ChecksumAlgorithm = ChecksumAlgorithm.CRC32C,
        });
        var deleted = S3Fidelity.DeletedKeys(done);
        Ensure(deleted.SequenceEqual([removed]) && (done.DeleteErrors ?? []).Count == 0,
            $"the CRC32C delete answered Deleted={Py.Repr(deleted)} Errors={S3Fidelity.DeleteErrorsRepr(done)}");
        keys = await Keys(s3, bucket);
        Ensure(keys.SequenceEqual([kept]), $"after the CRC32C delete the listing is {Py.Repr(keys)}, expected only {Py.Repr(kept)}");
    }

    private static async Task<List<string>> Keys(IAmazonS3 s3, string bucket) =>
        (await S3CoreFidelity.ListAllKeys(s3, bucket, "tray/")).Order(StringComparer.Ordinal).ToList();
}

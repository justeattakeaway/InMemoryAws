// Translated from behavioral/s3/check_delete_objects_without_any_integrity_header_rejected_and_keys_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using Amazon.Runtime.Internal;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-without-any-integrity-header-rejected-and-keys-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsWithoutAnyIntegrityHeaderRejectedAndKeysKept
{
    private const string Check = "delete-objects-without-any-integrity-header-rejected-and-keys-kept";
    private static readonly string[] Keys = ["batch/a.log", "batch/b.log", "batch/c.log"];

    /// <summary><c>_strip_integrity_headers</c>: drops Content-MD5 and every x-amz-checksum / x-amz-sdk-checksum header before signing.</summary>
    private static void StripIntegrityHeaders(IRequest request)
    {
        var doomed = request.Headers.Keys.Where(h =>
            h.Equals("content-md5", StringComparison.OrdinalIgnoreCase)
            || h.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase)
            || h.StartsWith("x-amz-sdk-checksum-", StringComparison.OrdinalIgnoreCase)).ToList();
        Ensure(doomed.Count > 0, "DeleteObjects went out with no integrity header to remove");
        foreach (var name in doomed)
        {
            request.Headers.Remove(name);
        }
    }

    /// <summary>
    /// DeleteObjects requires an integrity header: a request carrying neither Content-MD5 nor any
    /// x-amz-checksum header is refused and deletes nothing, while the same body with one deletes all.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DeleteObjects.html
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-without-any-integrity-header-rejected-and-keys-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var hook = new S3OperationHook<DeleteObjectsRequest>(ctx);
        var s3 = hook.Client;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dobnohdr-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var key in Keys)
        {
            await S3BucketCompare.Put(s3, bucket, key, Encoding.UTF8.GetBytes($"line for {key}\n"));
        }

        var got = await S3Fidelity.RefusalWithStatus(
            () => hook.During(StripIntegrityHeaders, () => S3Fidelity.DeleteKeys(s3, bucket, Keys)),
            "DeleteObjects was accepted, expected a refusal");
        var want = ("InvalidRequest", "Missing required header for this request: Content-MD5 OR x-amz-checksum-*", 400);
        Ensure(got == want, $"DeleteObjects with no integrity header answered {Py.Repr(got)}, want {Py.Repr(want)}");

        foreach (var key in Keys)
        {
            var kept = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(
                kept.SequenceEqual(Encoding.UTF8.GetBytes($"line for {key}\n")),
                $"after the refused batch {Py.Repr(key)} reads {Py.Repr(kept)}; nothing may have been deleted");
        }

        var done = await S3Fidelity.DeleteKeys(s3, bucket, Keys);
        var removed = S3Fidelity.DeletedKeys(done);
        Ensure(removed.SequenceEqual(Keys.Order(StringComparer.Ordinal)), $"the same batch with its checksum deleted {Py.Repr(removed)}");
        Ensure((done.DeleteErrors ?? []).Count == 0, $"the accepted batch reported errors {S3Fidelity.DeleteErrorsRepr(done)}");
        var listed = await S3CoreFidelity.ListAllKeys(s3, bucket, "batch/");
        Ensure(listed.Count == 0, $"the bucket still lists {Py.Repr(listed)} after the accepted batch");
    }
}

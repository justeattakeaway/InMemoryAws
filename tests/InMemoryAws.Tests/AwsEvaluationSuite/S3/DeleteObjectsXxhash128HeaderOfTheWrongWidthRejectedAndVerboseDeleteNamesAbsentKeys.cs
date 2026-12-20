// Translated from behavioral/s3/check_delete_objects_xxhash128_header_of_the_wrong_width_rejected_and_verbose_delete_names_absent_keys.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.IO.Hashing;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-xxhash128-header-of-the-wrong-width-rejected-and-verbose-delete-names-absent-keys</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsXxhash128HeaderOfTheWrongWidthRejectedAndVerboseDeleteNamesAbsentKeys
{
    private const string Check = "delete-objects-xxhash128-header-of-the-wrong-width-rejected-and-verbose-delete-names-absent-keys";
    private const string NeverWritten = "inbox/msg-z.eml";
    private const string Header = "x-amz-checksum-xxhash128";

    private static readonly string[] Stored = ["inbox/msg-a.eml", "inbox/msg-b.eml"];

    /// <summary>Base64 XXH3 digest of the data: 128-bit when <paramref name="wide"/>, else 64-bit.</summary>
    private static string DigestB64(byte[] data, bool wide) =>
        Convert.ToBase64String(wide ? XxHash128.Hash(data) : XxHash3.Hash(data));

    private static async Task<List<string>> Listed(IAmazonS3 s3, string bucket) =>
        [.. (await S3CoreFidelity.ListAllKeys(s3, bucket, "inbox/")).Order(StringComparer.Ordinal)];

    private static Task<DeleteObjectsResponse> Delete(IAmazonS3 s3, string bucket, IEnumerable<string> keys) =>
        s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. keys.Select(k => new KeyVersion { Key = k })],
            Quiet = false,
        });

    private static string Repr((string? Code, string? Message, int Status) r) => $"({r.Status}, {Py.Repr(r.Code)}, {Py.Repr(r.Message)})";

    /// <summary>
    /// A DeleteObjects XXHASH128 header holding a 64-bit digest is refused and deletes nothing; with the
    /// body's 128-bit XXH3 a verbose delete reports every listed key, the never-written one included.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-xxhash128-header-of-the-wrong-width-rejected-and-verbose-delete-names-absent-keys")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var narrow = false;
        (string? Digest, byte[] Body)? sent = null;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (!S3Fidelity.IsDeleteObjects(request))
            {
                return;
            }

            // ChecksumAlgorithm=XXHASH128: the digest of the body, as botocore computes it.
            S3Fidelity.StampChecksum(request, "XXHASH128");

            if (narrow)
            {
                // A correct XXH3 of the body, but the 64-bit form where the header names the 128-bit one.
                S3Fidelity.SetRequestHeader(request, Header, DigestB64(S3Fidelity.RequestBody(request), wide: false));
            }

            sent = (S3Fidelity.RequestHeader(request, Header), S3Fidelity.RequestBody(request));
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-dx128-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var key in Stored)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(Encoding.UTF8.GetBytes($"Subject: {key}\n\nbody\n")) });
        }

        var listed = await Listed(s3, bucket);
        Ensure(listed.SequenceEqual(Stored), $"before deleting the bucket listed {Py.Repr(listed)}");
        string[] targets = [.. Stored, NeverWritten];

        narrow = true;
        (string? Code, string? Message, int Status) got;
        try
        {
            got = await S3Fidelity.RefusalWithStatus(() => Delete(s3, bucket, targets), "the call should have been refused but answered");
        }
        finally
        {
            narrow = false;
        }

        var want = ((string?)"InvalidRequest", (string?)"Value for x-amz-checksum-xxhash128 header is invalid.", 400);
        Ensure(got == want, $"a 64-bit digest under the XXHASH128 header was answered {Repr(got)}, expected {Repr(want)}");
        listed = await Listed(s3, bucket);
        Ensure(listed.SequenceEqual(Stored), $"after the refusal the bucket listed {Py.Repr(listed)}, expected {Py.Repr(Stored)}");

        sent = null;
        var done = await Delete(s3, bucket, targets);
        Ensure(sent is not null, "the accepted DeleteObjects was not captured before sending");
        var digest = sent.Value.Digest;
        Ensure(digest == DigestB64(sent.Value.Body, wide: true), $"the accepted request carried XXHASH128 {Py.Repr(digest)}, not the 128-bit digest of its body");
        var reported = S3Fidelity.DeletedKeys(done);
        List<string> wantReported = [.. targets.Order(StringComparer.Ordinal)];
        Ensure(reported.SequenceEqual(wantReported), $"verbose DeleteObjects reported Deleted {Py.Repr(reported)}, expected {Py.Repr(wantReported)}");
        Ensure((done.DeleteErrors ?? []).Count == 0, $"verbose DeleteObjects reported Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        listed = await Listed(s3, bucket);
        Ensure(listed.Count == 0, $"after the accepted delete the bucket listed {Py.Repr(listed)}");
        foreach (var key in targets)
        {
            var gone = await S3Fidelity.RefusalWithStatus(() => s3.GetObjectAsync(bucket, key), "the call should have been refused but answered");
            Ensure(gone == ("NoSuchKey", "The specified key does not exist.", 404), $"GetObject on {Py.Repr(key)} after the delete answered {Repr(gone)}");
        }
    }
}

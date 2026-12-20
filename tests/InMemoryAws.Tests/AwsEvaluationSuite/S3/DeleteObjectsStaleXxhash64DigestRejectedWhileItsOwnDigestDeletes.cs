// Translated from behavioral/s3/check_delete_objects_stale_xxhash64_digest_rejected_while_its_own_digest_deletes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.delete-objects-stale-xxhash64-digest-rejected-while-its-own-digest-deletes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteObjectsStaleXxhash64DigestRejectedWhileItsOwnDigestDeletes
{
    private const string Check = "delete-objects-stale-xxhash64-digest-rejected-while-its-own-digest-deletes";
    private const string Header = "x-amz-checksum-xxhash64";

    private static readonly SortedDictionary<string, byte[]> Seeds = new(StringComparer.Ordinal)
    {
        ["inbox/2024-q1.json"] = "{\"quarter\": 1, \"rows\": 118}\n"u8.ToArray(),
        ["inbox/2024-q2.json"] = "{\"quarter\": 2, \"rows\": 96}\n"u8.ToArray(),
        ["inbox/2024-q3.json"] = "{\"quarter\": 3, \"rows\": 141}\n"u8.ToArray(),
    };

    private static string Xxhash64B64(byte[] data) => S3Fidelity.AnnotationChecksum("XXHASH64", data);

    private static Task<DeleteObjectsResponse> Delete(IAmazonS3 s3, string bucket, IEnumerable<string> keys) =>
        s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket,
            Objects = [.. keys.Select(k => new KeyVersion { Key = k })],
        });

    private static async Task<HashSet<string>> Listed(IAmazonS3 s3, string bucket) =>
        [.. await S3CoreFidelity.ListAllKeys(s3, bucket, "inbox/")];

    private static string SetRepr(IEnumerable<string> keys) =>
        keys.Any() ? "{" + string.Join(", ", keys.Order(StringComparer.Ordinal).Select(k => Py.Repr(k))) + "}" : "set()";

    /// <summary>
    /// DeleteObjects validates an XXHASH64 request digest: a digest of other bytes is BadDigest and
    /// deletes nothing, while a digest computed over the sent document deletes exactly its keys.
    /// </summary>
    [Test]
    [DisplayName("s3.delete-objects-stale-xxhash64-digest-rejected-while-its-own-digest-deletes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        // _stamp(s3, digest_of): before signing, replace the request's XXHASH64 header with digest_of(body).
        Func<byte[], string>? stamp = null;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (!S3Fidelity.IsDeleteObjects(request))
            {
                return;
            }

            // ChecksumAlgorithm=XXHASH64: the digest of the body, as botocore computes it.
            S3Fidelity.StampChecksum(request, "XXHASH64");
            if (stamp is { } digestOf)
            {
                S3Fidelity.SetRequestHeader(request, Header, digestOf(S3Fidelity.RequestBody(request)));
            }
        });
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xxh64del-", client: s3);
        await S3Fidelity.TagBucket(s3, bucket, Check);
        foreach (var (key, body) in Seeds)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body) });
        }

        var first = Seeds.Keys.First();
        List<string> rest = [.. Seeds.Keys.Skip(1)];
        stamp = Xxhash64B64;
        DeleteObjectsResponse control;
        try
        {
            control = await Delete(s3, bucket, [first]);
        }
        finally
        {
            stamp = null;
        }

        var controlDeleted = (control.DeletedObjects ?? []).Select(d => d.Key).ToList();
        Ensure(controlDeleted.SequenceEqual([first]), $"a delete carrying its own XXHASH64 digest reported Deleted {Py.Repr(controlDeleted)}");
        var listed = await Listed(s3, bucket);
        Ensure(listed.SetEquals(rest), $"after the control delete the prefix lists {SetRepr(listed)}");

        var stale = Xxhash64B64("<Delete><Object><Key>some other document</Key></Object></Delete>"u8.ToArray());
        stamp = _ => stale;
        (string? Code, string? Message, int Status) got;
        try
        {
            got = await S3Fidelity.RefusalWithStatus(() => Delete(s3, bucket, rest), "expected the request to be refused, but it succeeded");
        }
        finally
        {
            stamp = null;
        }

        var want = ("BadDigest", "The XXHASH64 you specified did not match the calculated checksum.", 400);
        Ensure(got == want, $"a DeleteObjects with a stale XXHASH64 digest answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        listed = await Listed(s3, bucket);
        Ensure(listed.SetEquals(rest), $"the refused delete changed the listing to {Py.Repr(listed.Order(StringComparer.Ordinal).ToList())}, expected {Py.Repr(rest)}");
        foreach (var key in rest)
        {
            var held = await S3Fidelity.GetBytes(s3, bucket, key);
            Ensure(held.SequenceEqual(Seeds[key]), $"{key} reads {Py.Repr(held)} after the refused delete, expected {Py.Repr(Seeds[key])}");
        }

        var done = await Delete(s3, bucket, rest);
        var doneDeleted = S3Fidelity.DeletedKeys(done);
        Ensure(doneDeleted.SequenceEqual(rest), $"the same delete with the SDK's XXHASH64 digest reported Deleted {Py.Repr(doneDeleted)}");
        Ensure((done.DeleteErrors ?? []).Count == 0, $"the accepted delete reported Errors {S3Fidelity.DeleteErrorsRepr(done)}");
        listed = await Listed(s3, bucket);
        Ensure(listed.Count == 0, $"the prefix still lists {Py.Repr(listed.Order(StringComparer.Ordinal).ToList())}");
        var gone = await S3Fidelity.Error(() => s3.GetObjectMetadataAsync(bucket, rest[0]), "expected the request to be refused, but it succeeded");
        var (headCode, headMessage) = S3Fidelity.HeadError(gone);
        var goneTriple = ((string?)headCode, (string?)headMessage, (int)gone.StatusCode);
        Ensure(goneTriple == ("404", "Not Found", 404), $"HeadObject on a deleted key answered {S3Fidelity.Repr(goneTriple)}");
    }
}

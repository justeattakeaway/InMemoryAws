// Translated from behavioral/s3/check_s3_directory_delete_object_if_match_size_on_an_absent_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-directory-delete-object-if-match-size-on-an-absent-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3DirectoryDeleteObjectIfMatchSizeOnAnAbsentKeyRejected
{
    private static readonly (string?, string?) NoSuchKey = ("NoSuchKey", "The specified key does not exist.");

    /// <summary>
    /// A directory-bucket DeleteObject carrying x-amz-if-match-size on a key that does not exist is
    /// refused as NoSuchKey, while the same delete without the precondition answers 204.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-directory-delete-object-if-match-size-on-an-absent-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-dab", S3Fidelity.ExpressZoneId);

        const string neighbour = "inbox/kept.bin";
        var payload = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = neighbour, InputStream = new MemoryStream(payload) });

        const string missing = "inbox/never-written.bin";
        var got = await S3Fidelity.ErrorPair(
            () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = missing, IfMatchSize = payload.Length }),
            "the call was expected to be refused but returned a success");
        Ensure(got == NoSuchKey, $"conditional delete of an absent key gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NoSuchKey)}");
        var probe = await S3Fidelity.ClientError(() => data.GetObjectMetadataAsync(bucket, missing), "the call was expected to be refused but returned a success");
        Ensure(probe.Code == "404", $"HeadObject of the absent key gave {S3Fidelity.Repr(probe)}, expected code '404'");
        var keys = ((await data.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = "inbox/" })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([neighbour]), $"listing after the refusal was {Py.Repr(keys)}, expected only {Py.Repr(neighbour)}");
        var read = await S3Fidelity.GetBytes(data, bucket, neighbour);
        Ensure(read.SequenceEqual(payload), $"the neighbouring object changed: {Py.Repr(read)}");

        var plain = await data.DeleteObjectAsync(bucket, missing);
        var status = (int)plain.HttpStatusCode;
        Ensure(status == 204, $"the same delete without the precondition answered HTTP {status}, expected 204");
    }
}

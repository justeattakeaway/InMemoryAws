// Translated from behavioral/s3/check_directory_bucket_size_conditioned_delete_of_an_absent_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-size-conditioned-delete-of-an-absent-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketSizeConditionedDeleteOfAnAbsentKeyRejected
{
    private const string Missing = "The specified key does not exist.";

    /// <summary>Zonal resource: one AZ ID per Region where directory buckets are offered.</summary>
    private static readonly Dictionary<string, string> AzId = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az6",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az4",
    };

    /// <summary>
    /// A directory-bucket DeleteObject carrying x-amz-if-match-size is refused NoSuchKey when the key
    /// is absent, deleted or never written, while the unconditional delete of that key answers 204.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-size-conditioned-delete-of-an-absent-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var data = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-abdel-", AzId);

        const string kept = "keep/anchor.bin";
        const string doomed = "tmp/scratch.bin";
        const string never = "tmp/never-written.bin";
        var payload = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = kept, ContentBody = "anchor" });
        await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = doomed, InputStream = new MemoryStream(payload) });
        var first = await data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = doomed, IfMatchSize = payload.Length });
        Ensure((int)first.HttpStatusCode == 204, $"the size-matched delete answered {(int)first.HttpStatusCode}, expected 204");

        var again = await S3Fidelity.ErrorWithStatus(
            () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = doomed, IfMatchSize = payload.Length }),
            "the size-conditioned delete of an absent key was accepted");
        Ensure(
            again == ("NoSuchKey", 404, Missing),
            $"repeating the size-conditioned delete on the deleted key answered {S3Fidelity.Repr(again)}, expected ('NoSuchKey', 404, {Py.Repr(Missing)})");
        var unseen = await S3Fidelity.ErrorWithStatus(
            () => data.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = never, IfMatchSize = 7 }),
            "the size-conditioned delete of an absent key was accepted");
        Ensure(
            unseen == ("NoSuchKey", 404, Missing),
            $"a size-conditioned delete of a never-written key answered {S3Fidelity.Repr(unseen)}, expected ('NoSuchKey', 404, {Py.Repr(Missing)})");

        // Legal neighbour: without the condition, deleting the absent key is a plain success.
        var plain = await data.DeleteObjectAsync(bucket, never);
        Ensure((int)plain.HttpStatusCode == 204, $"the unconditional delete of the absent key answered {(int)plain.HttpStatusCode}, expected 204");

        var listed = await S3Fidelity.SortedKeys(data, bucket);
        Ensure(listed.SequenceEqual([kept]), $"the bucket lists {Py.Repr(listed)}, expected only the untouched {Py.Repr(kept)}");
        var anchor = await S3Fidelity.GetBytes(data, bucket, kept);
        Ensure(anchor.SequenceEqual("anchor"u8.ToArray()), $"the untouched object reads {Py.Repr(anchor)}, expected b'anchor'");
    }
}

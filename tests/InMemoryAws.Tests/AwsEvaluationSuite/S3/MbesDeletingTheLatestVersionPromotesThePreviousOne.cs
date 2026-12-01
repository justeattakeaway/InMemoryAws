// Translated from behavioral/s3/check_mbes_deleting_the_latest_version_promotes_the_previous_one.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3MbesEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.mbes-deleting-the-latest-version-promotes-the-previous-one</summary>
[Category("AwsEvaluationSuite")]
public sealed class MbesDeletingTheLatestVersionPromotesThePreviousOne
{
    /// <summary>
    /// Deleting the current version by id promotes the version directly beneath it, never an older one.
    ///
    /// The delete is permanent, writes no marker, and the deleted id reads NoSuchVersion with its exact
    /// message; done once per noncurrent version, as a purge does, each delete promotes one step only.
    /// </summary>
    [Test]
    [DisplayName("s3.mbes-deleting-the-latest-version-promotes-the-previous-one")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await Bucket(ctx, "api");
        var service = Service(bucket);
        var key = $"{service}-file2.txt";
        var oldest = await Put(s3, bucket, key, File1);
        var middle = await Put(s3, bucket, key, File2);
        var newest = await Put(s3, bucket, key, File3);

        var output = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = newest });
        Ensure(output.VersionId == newest, $"the response must echo the deleted version id; got {Py.Repr(output.VersionId)}");
        Ensure(output.DeleteMarker is null, $"a delete by version id writes no marker; got DeleteMarker={Py.Repr(output.DeleteMarker)}");

        var entries = await Entries(s3, bucket);
        Ensure(
            entries.SequenceEqual([("version", key, middle, true), ("version", key, oldest, false)]),
            $"the version directly beneath the deleted one must be promoted, not the oldest; got {Repr(entries)}");
        await ExpectCurrent(s3, bucket, key, middle, File2, "GetObject must serve the promoted middle version");
        var gone = await Error(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = newest }));
        Ensure(
            gone == ("NoSuchVersion", 404, NoSuchVersionMessage),
            $"the deleted id must read NoSuchVersion/404 with the exact message; got {Py.Repr(gone)}");

        var output2 = await s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = bucket, Key = key, VersionId = middle });
        Ensure(
            output2.VersionId == middle && output2.DeleteMarker is null,
            $"the second version-qualified delete must also echo its id and write no marker; got VersionId={Py.Repr(output2.VersionId)} DeleteMarker={Py.Repr(output2.DeleteMarker)}");
        entries = await Entries(s3, bucket);
        Ensure(
            entries.SequenceEqual([("version", key, oldest, true)]),
            $"only the oldest version may remain, now promoted; got {Repr(entries)}");
        await ExpectCurrent(s3, bucket, key, oldest, File1, "GetObject must now serve the oldest version");
        var gone2 = await Error(() => s3.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key, VersionId = middle }));
        Ensure(
            gone2 == ("NoSuchVersion", 404, NoSuchVersionMessage),
            $"the second deleted id must also read NoSuchVersion/404 with the exact message; got {Py.Repr(gone2)}");
    }

    private static async Task ExpectCurrent(IAmazonS3 s3, string bucket, string key, string versionId, byte[] body, string message)
    {
        using var got = await s3.GetObjectAsync(bucket, key);
        Ensure(got.VersionId == versionId && (await S3Fidelity.ReadBody(got)).SequenceEqual(body), message);
    }
}

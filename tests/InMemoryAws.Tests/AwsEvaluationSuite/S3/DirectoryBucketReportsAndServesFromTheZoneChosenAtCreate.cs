// Translated from behavioral/s3/check_directory_bucket_reports_and_serves_from_the_zone_chosen_at_create.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-reports-and-serves-from-the-zone-chosen-at-create</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketReportsAndServesFromTheZoneChosenAtCreate
{
    private const string Check = "directory-bucket-reports-and-serves-from-the-zone-chosen-at-create";

    /// <summary>
    /// A directory bucket lives in the Availability Zone its creator picked: HeadBucket names that
    /// zone ID and its Region, the bucket lists, and it stores and serves EXPRESS_ONEZONE objects; a
    /// deleted key is then NoSuchKey, and a deleted bucket refuses a write with NoSuchBucket.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-reports-and-serves-from-the-zone-chosen-at-create")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var zone = S3Fidelity.ExpressZoneIds[ctx.Region][^1];
        var control = ctx.S3Control;
        var s3 = ctx.S3;

        var bse = FidelityContext.UniqueName("sim2real-dzone-").ToLowerInvariant();
        var bucket = $"{bse}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, S3Fidelity.DirectoryConfiguration(zone, tags: [new Tag { Key = "sim2real", Value = Check }]));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(control, bucket));

        var head = await control.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
        var located = (head.BucketLocationType?.Value, head.BucketLocationName, head.BucketRegion);
        Ensure(
            located == ("AvailabilityZone", zone, ctx.Region),
            $"HeadBucket located the directory bucket at {{'BucketLocationType': {Py.Repr(located.Item1)}, 'BucketLocationName': {Py.Repr(located.Item2)}, 'BucketRegion': {Py.Repr(located.Item3)}}}");

        var listed = await S3Fidelity.DirectoryBucketNames(control);
        Ensure(listed.Contains(bucket), $"ListDirectoryBuckets omits the new bucket among {listed.Count} listed");

        const string key = "zone/object.bin";
        var payload = Enumerable.Repeat(Guid.NewGuid().ToByteArray(), 64).SelectMany(b => b).ToArray();
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) });
        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(body.SequenceEqual(payload), $"GetObject returned {body.Length} bytes, not the {payload.Length} written");
            Ensure(got.StorageClass?.Value == "EXPRESS_ONEZONE", $"the object reports StorageClass {Py.Repr(got.StorageClass?.Value)}, expected 'EXPRESS_ONEZONE'");
        }

        await s3.DeleteObjectAsync(bucket, key);
        var goneKey = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, key), "expected the call to be refused, but it succeeded");
        Ensure(goneKey == ("NoSuchKey", "The specified key does not exist."), $"GetObject of the deleted key gave {S3Fidelity.Repr(goneKey)}");

        await control.DeleteBucketAsync(bucket);
        var headCode = (await S3Fidelity.ClientError(() => control.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "expected the call to be refused, but it succeeded")).Code;
        Ensure(headCode == "404", $"HeadBucket on the deleted directory bucket gave {Py.Repr(headCode)}, expected '404'");
        var refusedPut = await S3Fidelity.ErrorPair(
            () => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(payload) }),
            "expected the call to be refused, but it succeeded");
        Ensure(refusedPut == ("NoSuchBucket", "The specified bucket does not exist."), $"PutObject into the deleted directory bucket gave {S3Fidelity.Repr(refusedPut)}");
    }
}

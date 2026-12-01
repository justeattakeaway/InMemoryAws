// Translated from behavioral/s3/check_directory_bucket_head_bucket_reports_the_zone_and_region_its_name_encodes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-head-bucket-reports-the-zone-and-region-its-name-encodes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketHeadBucketReportsTheZoneAndRegionItsNameEncodes
{
    private const string Check = "directory-bucket-head-bucket-reports-the-zone-and-region-its-name-encodes";

    private static readonly (string, string) Absent = ("NoSuchBucket", "The specified bucket does not exist.");

    /// <summary>
    /// HeadBucket on a directory bucket named base--zone-id--x-s3 reports that zone as an
    /// AvailabilityZone location, the Region and the s3express ARN; a never-created name in the same
    /// zone and the bucket once deleted are not found.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-head-bucket-reports-the-zone-and-region-its-name-encodes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var control = ctx.S3Control;
        var s3 = ctx.S3;
        // sts:GetCallerIdentity, only for the partition of the caller's ARN.
        var partition = ctx.CallerArn.Split(':')[1];
        var baseName = FidelityContext.UniqueName("sim2real-dhb");
        var (bucket, zoneId) = await DirectoryBucket(ctx, control, baseName);

        var head = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket });
        var seen = new Dictionary<string, object?>
        {
            ["BucketLocationType"] = head.BucketLocationType?.Value,
            ["BucketLocationName"] = head.BucketLocationName,
            ["BucketRegion"] = head.BucketRegion,
            ["BucketArn"] = head.BucketArn,
        };
        var want = new Dictionary<string, object?>
        {
            ["BucketLocationType"] = "AvailabilityZone",
            ["BucketLocationName"] = zoneId,
            ["BucketRegion"] = ctx.Region,
            ["BucketArn"] = $"arn:{partition}:s3express:{ctx.Region}:{ctx.Account}:bucket/{bucket}",
        };
        Ensure(Py.Equal(seen, want), $"HeadBucket reported {Py.Repr(seen)}; expected {Py.Repr(want)}");
        Ensure(head.AccessPointAlias == false, $"AccessPointAlias was {Py.Repr(head.AccessPointAlias)}; a directory bucket reports false");

        Ensure((await S3Fidelity.DirectoryBucketNames(control)).Contains(bucket), "ListDirectoryBuckets does not list the bucket HeadBucket answered for");

        var sibling = $"{FidelityContext.UniqueName("sim2real-dhb")}--{zoneId}--x-s3";
        var got = await S3Fidelity.ClientError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = sibling }), "expected a refusal, but the call succeeded");
        Ensure(got == Absent, $"HeadBucket of a never-created name in that zone gave {S3Fidelity.Repr(got)}");

        await control.DeleteBucketAsync(bucket);
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds - 60.0));
        while ((await S3Fidelity.DirectoryBucketNames(control)).Contains(bucket))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail("the deleted bucket is still listed by ListDirectoryBuckets");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        // A client of its own holds no session opened before the delete, as for the sibling name.
        var fresh = ctx.S3Client(fresh: true);
        got = await S3Fidelity.ClientError(() => fresh.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "expected a refusal, but the call succeeded");
        Ensure(got == Absent, $"HeadBucket of the deleted bucket gave {S3Fidelity.Repr(got)}");
    }

    /// <summary>A directory bucket <c>base--&lt;zone-id&gt;--x-s3</c> in the first zone that accepts one.</summary>
    private static async Task<(string Bucket, string ZoneId)> DirectoryBucket(FidelityContext ctx, Amazon.S3.IAmazonS3 control, string baseName)
    {
        var refusals = new List<(string, string?)>();
        foreach (var zoneId in S3Fidelity.AvailabilityZoneIds(ctx).Order(StringComparer.Ordinal))
        {
            var name = $"{baseName}--{zoneId}--x-s3";
            var error = await FidelityContext.CaptureError(() => S3Fidelity.CreateDirectoryBucketRaw(
                control, name, S3Fidelity.DirectoryConfiguration(zoneId, tags: [new Tag { Key = "sim2real", Value = Check }])));
            if (error is not null)
            {
                refusals.Add((zoneId, error.Code));
                continue;
            }

            ctx.OnCleanup(S3Fidelity.DeleteBucketTeardown(control, name));
            return (name, zoneId);
        }

        throw Fail($"no Availability Zone accepted a directory bucket: {Py.Repr(refusals)}");
    }
}

// Translated from behavioral/s3/check_s3_old_buckets_recreated_bucket_lists_a_later_creation_date.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-recreated-bucket-lists-a-later-creation-date</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsRecreatedBucketListsALaterCreationDate
{
    private const string Check = "s3-old-buckets-recreated-bucket-lists-a-later-creation-date";

    /// <summary>A deleted name can be briefly unavailable for re-creation (OperationAborted); retried to this deadline.</summary>
    private const double RecreateDeadlineS = 300.0;

    /// <summary>
    /// Deleting a bucket and creating the same name again lists it once, with a CreationDate later than the first.
    ///
    /// A bucket's age is that of its current incarnation, so a recreated name must not inherit the deleted bucket's date.
    /// The gap between the two incarnations is truly dead: a mutation on the deleted name fails too.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-recreated-bucket-lists-a-later-creation-date")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var s3 = ctx.S3Client(region);
        // region-pinned: ListBuckets is account-global, and the us-east-1 endpoint is the view whose
        // CreationDate is the create time.
        var east = ctx.S3Client("us-east-1");
        var name = FidelityContext.UniqueName("sim2real-scn-oldb-rc-");

        await CreateTagged(s3, name, region);
        var createdAt = FidelityTime.StartNew();
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        var first = await Poll(() => Listed(east, name), e => e.Count == 1, timeoutS: 60.0, description: $"{Py.Repr(name)} lists once after its first create");
        var d1 = S3Fidelity.Utc(first[0].CreationDate);

        await s3.DeleteBucketAsync(name);
        await Poll(() => HeadState(s3, name), c => c != "present", timeoutS: 120.0, description: $"HeadBucket on {Py.Repr(name)} stops answering 200 after the delete");
        var gone = await S3Fidelity.BotoError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name }));
        Ensure(
            (gone.Code, gone.Message, gone.Status) == ("404", "Not Found", 404),
            $"HeadBucket on the deleted bucket must be a bodiless 404; got {Py.Repr((gone.Code, gone.Message, gone.Status))}");
        var dead = await S3Fidelity.BotoError(() => s3.DeleteBucketAsync(name));
        Ensure(
            (dead.Code, dead.Message, dead.Status) == ("NoSuchBucket", "The specified bucket does not exist", 404),
            $"a second DeleteBucket on the already-deleted {Py.Repr(name)} must still answer NoSuchBucket/404; got {Py.Repr((dead.Code, dead.Message, dead.Status))}");
        await Poll(() => Listed(east, name), e => e.Count == 0, timeoutS: 120.0, description: $"{Py.Repr(name)} leaves the listing after the delete");

        // fixed-wait: CreationDate has one-second resolution, so the two creates must be two seconds apart.
        while (createdAt.Elapsed.TotalSeconds < 2.0)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(0.25));
        }

        await Recreate(s3, name, region);

        var second = await Poll(
            () => Listed(east, name),
            e => e.Count == 1 && S3Fidelity.Utc(e[0].CreationDate) != d1,
            timeoutS: 120.0,
            description: $"{Py.Repr(name)} lists once with a new CreationDate");
        var d2 = S3Fidelity.Utc(second[0].CreationDate);
        Ensure(d2 > d1, $"the recreated bucket must list a CreationDate after the deleted one's: first {Iso(d1)}, second {Iso(d2)}");
        var head = await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name });
        Ensure(
            head.BucketRegion == region,
            $"the recreated bucket must be homed in {Py.Repr(region)}; HeadBucket reports {Py.Repr(head.BucketRegion)}");
    }

    /// <summary><c>_create(s3, name, region)</c>: create <paramref name="name"/> homed in <paramref name="region"/>, tagged.</summary>
    private static async Task CreateTagged(IAmazonS3 s3, string name, string region)
    {
        await Create(s3, name, region);
        await Tag(s3, name, "sim2real", Check);
    }

    /// <summary><c>_recreate(s3, name, region)</c>: create <paramref name="name"/> again, retrying only OperationAborted.</summary>
    private static async Task Recreate(IAmazonS3 s3, string name, string region)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            try
            {
                await CreateTagged(s3, name, region);
                return;
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "OperationAborted" && deadline.Elapsed.TotalSeconds < RecreateDeadlineS)
            {
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
        }
    }

    /// <summary><c>_listed(s3, name)</c>: the ListBuckets entries whose name is exactly <paramref name="name"/>.</summary>
    private static async Task<List<S3Bucket>> Listed(IAmazonS3 s3, string name) =>
        [.. (await ListAll(s3, name)).Where(b => b.BucketName == name)];

    /// <summary><c>_head_state(s3, name)</c>: "present" while HeadBucket answers 200, else the error code.</summary>
    private static async Task<string> HeadState(IAmazonS3 s3, string name)
    {
        var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = name }));
        return error is null ? "present" : S3Fidelity.Botocore(error).Code ?? string.Empty;
    }
}

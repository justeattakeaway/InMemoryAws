using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>s3-old-buckets-*</c> family's estate: buckets homed in a regional (non-<c>us-east-1</c>)
/// region and in <c>us-east-1</c> (<c>_new_bucket</c>), and the account's bucket listing as each
/// endpoint answers it (<c>_list_all</c>, <c>_dates</c>), which differs in which CreationDate it reports.
/// </summary>
public static class S3OldBucketsEstate
{
    /// <summary>
    /// <c>_regional(ctx)</c>: a region whose S3 endpoint is not <c>us-east-1</c>: the check's region,
    /// or <c>us-west-2</c> when that is <c>us-east-1</c>.
    /// </summary>
    public static string Regional(FidelityContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.Region != "us-east-1" ? ctx.Region : "us-west-2";
    }

    /// <summary>
    /// <c>_new_bucket(ctx, prefix_or_name, region, exact=...)</c>: a bucket homed in
    /// <paramref name="region"/>, created through that region's endpoint, named
    /// <paramref name="prefixOrName"/> (or that prefix plus 12 hex digits when <paramref name="exact"/>
    /// is false), tagged <c>{"sim2real": tagValue}</c> when <paramref name="tagValue"/> is given, and
    /// emptied and deleted at cleanup.
    /// </summary>
    public static async Task<string> NewBucket(FidelityContext ctx, string prefixOrName, string region, bool exact = false, string? tagValue = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var name = exact ? prefixOrName : FidelityContext.UniqueName(prefixOrName);
        var s3 = ctx.S3Client(region);
        await Create(s3, name, region);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, name));
        if (tagValue is not null)
        {
            await Tag(s3, name, "sim2real", tagValue);
        }

        return name;
    }

    /// <summary>
    /// <c>s3.create_bucket(Bucket=name, CreateBucketConfiguration={"LocationConstraint": region})</c>,
    /// with no configuration for <c>us-east-1</c> (or when <paramref name="region"/> is null).
    /// </summary>
    public static Task<PutBucketResponse> Create(IAmazonS3 s3, string name, string? region)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutBucketRequest { BucketName = name, UseClientRegion = false };
        if (region is not (null or "us-east-1"))
        {
            request.PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(region) };
        }

        return s3.PutBucketAsync(request);
    }

    /// <summary><c>s3.put_bucket_tagging(Bucket=name, Tagging={"TagSet": [{"Key": key, "Value": value}]})</c>.</summary>
    public static Task Tag(IAmazonS3 s3, string bucket, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = key, Value = value }] });
    }

    /// <summary>
    /// <c>_list_all(s3, Prefix=..., BucketRegion=...)</c>: every bucket entry, following
    /// ContinuationToken, with <c>MaxBuckets=1000</c>, which is what turns the token on.
    /// </summary>
    public static async Task<List<S3Bucket>> ListAll(IAmazonS3 s3, string? prefix = null, string? bucketRegion = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var buckets = new List<S3Bucket>();
        string? token = null;
        while (true)
        {
            var page = await s3.ListBucketsAsync(new ListBucketsRequest
            {
                MaxBuckets = 1000,
                Prefix = prefix,
                BucketRegion = bucketRegion,
                ContinuationToken = token,
            });
            buckets.AddRange(page.Buckets ?? []);
            token = page.ContinuationToken;
            if (string.IsNullOrEmpty(token))
            {
                return buckets;
            }
        }
    }

    /// <summary><c>_dates(s3, prefix)</c>: name to CreationDate of every bucket under <paramref name="prefix"/>, as this endpoint reports it.</summary>
    public static async Task<Dictionary<string, DateTime>> Dates(IAmazonS3 s3, string prefix) =>
        (await ListAll(s3, prefix)).ToDictionary(b => b.BucketName, b => S3Fidelity.Utc(b.CreationDate), StringComparer.Ordinal);

    /// <summary>
    /// <c>_poll(probe, predicate, timeout_s=..., interval_s=..., description=...)</c>: calls
    /// <paramref name="probe"/> every <paramref name="intervalS"/> seconds of virtual time until
    /// <paramref name="predicate"/> holds and returns that result, or fails quoting the last one.
    /// </summary>
    public static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 60.0, double intervalS = 2.0, string description = "condition")
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var clock = FidelityTime.StartNew();
        var last = default(T);
        while (clock.Elapsed.TotalSeconds < timeoutS)
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
    }

    /// <summary>
    /// <c>_poll(lambda: dt.datetime.now(dt.timezone.utc), lambda now: now &gt;= since + seconds, ...)</c>:
    /// waits, polling every half second, until the clock is <paramref name="seconds"/> past <paramref name="since"/>.
    /// </summary>
    public static Task ClockPasses(DateTime since, double seconds, string description = "the clock passes the creation second") =>
        Poll(() => Task.FromResult(FidelityTime.UtcNow.UtcDateTime), now => now >= since.AddSeconds(seconds), timeoutS: 30.0, intervalS: 0.5, description: description);

    /// <summary>A timestamp as Python's <c>isoformat()</c> writes an aware UTC <c>datetime</c>.</summary>
    public static string Iso(DateTime value) =>
        S3Fidelity.Utc(value).ToString(value.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-dd'T'HH:mm:ss'+00:00'" : "yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'", System.Globalization.CultureInfo.InvariantCulture);
}

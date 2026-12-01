using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the <c>s3-lcp-*</c> lifecycle checks share: their <c>_make_bucket</c>, <c>_lifecycle</c>
/// (the GetBucketLifecycleConfiguration body as boto3 hands it over, or the error code),
/// <c>_settled</c> (a run of matching reads, since a lifecycle read is eventually consistent),
/// <c>_error</c>, <c>_is_config</c> and <c>_rule_ids</c>, and the rejection checks' shape: a control
/// configuration settles, the broken one is refused, and the control survives.
/// </summary>
public static class S3LcpFidelity
{
    /// <summary>
    /// <c>_make_bucket(ctx, prefix, versioned=...)</c>: a bucket emptied of every version and deleted
    /// at cleanup, tagged <c>sim2real=&lt;check&gt;</c> when <paramref name="check"/> is given (the
    /// variants that tag), then versioned when asked.
    /// </summary>
    public static async Task<string> MakeBucket(FidelityContext ctx, string? check = null, string prefix = "sim2real-lcp-", bool versioned = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var bucket = await S3Fidelity.CreateBucket(ctx, prefix);
        if (check is not null)
        {
            await ctx.S3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [new Tag { Key = "sim2real", Value = check }] });
        }

        if (versioned)
        {
            await ctx.S3.PutBucketVersioningAsync(new PutBucketVersioningRequest
            {
                BucketName = bucket,
                VersioningConfig = new S3BucketVersioningConfig { Status = VersionStatus.Enabled },
            });
        }

        return bucket;
    }

    /// <summary>
    /// <c>_lifecycle(s3, bucket)</c>: the GetBucketLifecycleConfiguration body as a dict
    /// (<c>Rules</c> as boto3 dicts, and <c>TransitionDefaultMinimumObjectSize</c> when answered),
    /// or the error code it answered with.
    /// </summary>
    public static async Task<object?> Lifecycle(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var (response, error) = await FidelityContext.Capture(() => s3.GetLifecycleConfigurationAsync(new GetLifecycleConfigurationRequest { BucketName = bucket }));
        if (response is null)
        {
            return error?.Code;
        }

        // The .NET SDK answers NoSuchLifecycleConfiguration as a configuration with no rules, which S3
        // never stores (a configuration holds at least one rule).
        if (response.Configuration?.Rules is not { Count: > 0 } rules)
        {
            return "NoSuchLifecycleConfiguration";
        }

        var read = new Dictionary<string, object?>(StringComparer.Ordinal) { ["Rules"] = rules.Select(S3Fidelity.Boto).ToList() };
        if (response.TransitionDefaultMinimumObjectSize is { } size)
        {
            read["TransitionDefaultMinimumObjectSize"] = size.Value;
        }

        return read;
    }

    /// <summary><c>_is_config(read)</c>: a body, not an error code.</summary>
    public static bool IsConfig(object? read) => read is Dictionary<string, object?> body && body.ContainsKey("Rules");

    /// <summary><c>read["Rules"]</c> of a body.</summary>
    public static List<Dictionary<string, object?>> Rules(object? read) =>
        (List<Dictionary<string, object?>>)((Dictionary<string, object?>)read!)["Rules"]!;

    /// <summary><c>_rule_ids(read)</c>: each rule's <c>ID</c> (null when it has none); empty for an error code.</summary>
    public static List<string?> RuleIds(object? read) =>
        IsConfig(read) ? [.. Rules(read).Select(r => (string?)r.GetValueOrDefault("ID"))] : [];

    /// <summary>
    /// The rejection checks' <c>_CONTROL</c>:
    /// <c>{'ID': 'control', 'Status': 'Enabled', 'Filter': {'Prefix': 'keep/'}, 'Expiration': {'Days': 30}}</c>.
    /// </summary>
    public static LifecycleRule KeepControl() => Expiring("control", "keep/", 30);

    /// <summary><c>{"ID": id, "Status": "Enabled", "Filter": {"Prefix": prefix}, "Expiration": {"Days": days}}</c>; a null prefix is <c>"Filter": {}</c>.</summary>
    public static LifecycleRule Expiring(string? id, string? prefix, int days, string status = "Enabled") => new()
    {
        Id = id,
        Status = new LifecycleRuleStatus(status),
        Filter = prefix is null ? new LifecycleFilter() : new LifecycleFilter { Prefix = prefix },
        Expiration = new LifecycleRuleExpiration { Days = days },
    };

    /// <summary>
    /// <c>_CDK_RULES</c>: the six rules a CDK lifecycle bucket declares, sent without IDs: two
    /// transitions, two expirations (one under <c>logs/</c>), an incomplete-multipart abort, and a
    /// <c>temp/</c> rule pairing an expiration with a noncurrent-version expiration.
    /// </summary>
    public static LifecycleRule[] CdkRules() =>
    [
        new() { Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter(), Transitions = [new LifecycleTransition { Days = 30, StorageClass = S3StorageClass.StandardInfrequentAccess }] },
        new() { Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter(), Transitions = [new LifecycleTransition { Days = 90, StorageClass = S3StorageClass.Glacier }] },
        Expiring(null, null, 365),
        Expiring(null, "logs/", 30),
        new() { Status = LifecycleRuleStatus.Enabled, Filter = new LifecycleFilter(), AbortIncompleteMultipartUpload = new LifecycleRuleAbortIncompleteMultipartUpload { DaysAfterInitiation = 7 } },
        new()
        {
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { Prefix = "temp/" },
            Expiration = new LifecycleRuleExpiration { Days = 7 },
            NoncurrentVersionExpiration = new LifecycleRuleNoncurrentVersionExpiration { NoncurrentDays = 1 },
        },
    ];

    /// <summary><c>[x["ID"] for x in rules]</c> of the rules a check sends.</summary>
    public static List<string?> Ids(IEnumerable<LifecycleRule> rules) => [.. rules.Select(r => r.Id)];

    /// <summary>
    /// <c>_settled(probe, predicate, description=..., timeout_s, interval_s, streak)</c>: reads until
    /// <paramref name="streak"/> consecutive reads satisfy <paramref name="predicate"/> and returns
    /// the last; fails naming the last read once <paramref name="timeoutS"/> seconds pass.
    /// </summary>
    public static async Task<T> Settled<T>(Func<Task<T>> probe, Func<T, bool> predicate, string description, double timeoutS = 90.0, double intervalS = 1.0, int streak = 5)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var clock = FidelityTime.StartNew();
        var run = 0;
        T last = default!;
        while (clock.Elapsed.TotalSeconds < timeoutS)
        {
            last = await probe();
            run = predicate(last) ? run + 1 : 0;
            if (run >= streak)
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw FidelityAssert.Fail($"{description} not settled within {timeoutS:0.0#}s. Last read: {Py.Repr(last)}");
    }

    /// <summary><c>_settled(lambda: _lifecycle(s3, bucket), ...)</c>.</summary>
    public static Task<object?> SettledLifecycle(IAmazonS3 s3, string bucket, Func<object?, bool> predicate, string description, int streak = 5) =>
        Settled(() => Lifecycle(s3, bucket), predicate, description, streak: streak);

    /// <summary><c>_error(fn)</c>: the (Code, Message) <paramref name="call"/> raises; a success fails the check.</summary>
    public static Task<(string? Code, string? Message)> Error(Func<Task> call, string onSuccess = "the call succeeded; real AWS rejects it, so there is no error") =>
        S3Fidelity.ErrorPair(call, onSuccess);

    /// <summary>
    /// <c>_STAMP_DEADLINE_S</c>: how long the object-side lifecycle evaluator may lag the GET view
    /// after a configuration change (about 135 s on real AWS).
    /// </summary>
    public const double StampDeadlineS = 420;

    /// <summary>
    /// <c>_await_stamp(s3, bucket, prefix, body)</c>: writes a new key under <paramref name="prefix"/>
    /// (<c>{prefix}001</c>, <c>{prefix}002</c>, ...) every 3 s until HeadObject answers an
    /// <c>x-amz-expiration</c>, and returns that key, its <c>LastModified</c> and the header.
    /// </summary>
    public static async Task<(string Key, DateTime LastModified, string? Expiration)> AwaitStamp(AmazonS3Client s3, string bucket, string prefix, byte[]? body = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var clock = FidelityTime.StartNew();
        var n = 0;
        (DateTime LastModified, string? Expiration, long ContentLength) head = default;
        while (clock.Elapsed.TotalSeconds < StampDeadlineS)
        {
            n++;
            var key = $"{prefix}{n:D3}";
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body ?? "x"u8.ToArray()) });
            head = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
            if (head.Expiration is not null)
            {
                return (key, head.LastModified, head.Expiration);
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }

        throw FidelityAssert.Fail($"no object under {Py.Repr(prefix)} was stamped within {StampDeadlineS}s ({n} writes); last HeadObject {Py.Repr(head.Expiration)}");
    }

    /// <summary>
    /// The rejection checks' positive control: puts <paramref name="control"/> and settles on its rule
    /// ids (<paramref name="ids"/> when the check compares another list), returning that read.
    /// </summary>
    public static async Task<object?> PutControl(IAmazonS3 s3, string bucket, LifecycleRule[] control, List<string?>? ids = null)
    {
        await S3Fidelity.PutLifecycle(s3, bucket, control);
        var want = ids ?? Ids(control);
        return await SettledLifecycle(s3, bucket, r => RuleIds(r).SequenceEqual(want), $"the control configuration on {bucket}");
    }

    /// <summary>
    /// The rejection checks' "effect absent": the configuration settles (three reads) and returns it;
    /// <paramref name="description"/> names it in a failure.
    /// </summary>
    public static Task<object?> AfterRefusal(IAmazonS3 s3, string bucket, string? description = null) =>
        SettledLifecycle(s3, bucket, IsConfig, description ?? $"the configuration on {bucket} after the refused write", streak: 3);

    /// <summary>
    /// <c>assert after["Rules"] == before["Rules"]</c> with the checks' message, after
    /// <see cref="AfterRefusal"/>.
    /// </summary>
    public static async Task AssertUnchanged(IAmazonS3 s3, string bucket, object? before, string? description = null)
    {
        var after = await AfterRefusal(s3, bucket, description);
        FidelityAssert.Ensure(
            Py.Equal(Rules(after), Rules(before)),
            $"the refused PUT changed the bucket's rules from {Py.Repr(Rules(before))} to {Py.Repr(Rules(after))}");
    }
}

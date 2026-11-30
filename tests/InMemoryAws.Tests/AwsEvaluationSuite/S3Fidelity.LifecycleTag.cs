using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the <c>s3-lifecycle-tag-*</c> checks share: their <c>_new_bucket</c>, <c>_put_rules</c>,
/// <c>_read</c> (the GetBucketLifecycleConfiguration body as a dict, or <c>{"_error": code}</c>),
/// <c>_poll</c> (to a 600 s propagation deadline), <c>_await_rules</c>, <c>_expiration</c>,
/// <c>_parse_expiration</c>, <c>_await_rule_id</c> and <c>_error</c>, the <c>_TAG</c> most rules
/// filter on, and the rejection checks' shape: a control document lands and reads back unchanged,
/// the broken one is refused, and the stored rules are untouched.
/// </summary>
public static class S3LctFidelity
{
    /// <summary><c>_PROPAGATION_DEADLINE_S</c>: how long any one read is polled to its condition.</summary>
    public const double PropagationDeadlineS = 600.0;

    private static readonly Regex ExpirationForm = new("^expiry-date=\"([^\"]+)\", rule-id=\"([^\"]*)\"$", RegexOptions.CultureInvariant);

    /// <summary><c>_TAG</c>: <c>{"Key": "shouldDelete", "Value": "true"}</c>.</summary>
    public static Tag ShouldDelete() => S3Fidelity.LifecycleTag("shouldDelete", "true");

    /// <summary><c>{"Tag": tag}</c>.</summary>
    public static LifecycleFilter TagFilter(Tag tag) => new() { Tag = tag };

    /// <summary><c>{"Prefix": prefix}</c>.</summary>
    public static LifecycleFilter PrefixFilter(string prefix) => new() { Prefix = prefix };

    /// <summary><c>{"And": {"Prefix": prefix, "Tags": tags}}</c>, the Prefix left out when null.</summary>
    public static LifecycleFilter AndFilter(string? prefix, params Tag[] tags) =>
        new() { And = new LifecycleRuleAndOperator { Prefix = prefix, Tags = [.. tags] } };

    /// <summary><c>{"ID": id, "Status": status, "Filter": filter, "Expiration": {"Days": days}}</c>.</summary>
    public static LifecycleRule Expiring(string? id, LifecycleFilter filter, int days, string status = "Enabled") => new()
    {
        Id = id,
        Status = new LifecycleRuleStatus(status),
        Filter = filter,
        Expiration = new LifecycleRuleExpiration { Days = days },
    };

    /// <summary>
    /// <c>_new_bucket(ctx, s3, "sim2real-scn-lct-")</c>: a bucket emptied of every version and deleted
    /// at cleanup, tagged <c>sim2real=&lt;tag&gt;</c> when <paramref name="tag"/> is given (the variants that tag).
    /// </summary>
    public static Task<string> NewBucket(FidelityContext ctx, string? tag = null, string prefix = "sim2real-scn-lct-") =>
        S3LcpFidelity.MakeBucket(ctx, tag, prefix);

    /// <summary><c>_put_rules(s3, bucket, rules)</c>.</summary>
    public static Task<PutLifecycleConfigurationResponse> PutRules(IAmazonS3 s3, string bucket, params LifecycleRule[] rules) =>
        S3Fidelity.PutLifecycle(s3, bucket, rules);

    /// <summary>
    /// <c>_read(s3, bucket)</c>: the body (<c>Rules</c> as boto3 dicts, and
    /// <c>TransitionDefaultMinimumObjectSize</c>), or <c>{"_error": code}</c> on a refusal.
    /// </summary>
    public static async Task<Dictionary<string, object?>> Read(IAmazonS3 s3, string bucket)
    {
        var read = await S3LcpFidelity.Lifecycle(s3, bucket);
        return read as Dictionary<string, object?> ?? new Dictionary<string, object?>(StringComparer.Ordinal) { ["_error"] = read };
    }

    /// <summary><c>b.get("Rules") or []</c> of a <see cref="Read"/>.</summary>
    public static List<Dictionary<string, object?>> RulesOf(Dictionary<string, object?> body) =>
        body.GetValueOrDefault("Rules") as List<Dictionary<string, object?>> ?? [];

    /// <summary>The rules sorted by <c>ID</c> (Python's <c>sorted(..., key=lambda r: r["ID"])</c>).</summary>
    public static List<Dictionary<string, object?>> ById(IEnumerable<Dictionary<string, object?>> rules) =>
        [.. rules.OrderBy(r => (string?)r.GetValueOrDefault("ID"), StringComparer.Ordinal)];

    /// <summary><c>sorted(_read(s3, bucket).get("Rules") or [], key=lambda r: r["ID"])</c>.</summary>
    public static async Task<List<Dictionary<string, object?>>> SortedRules(IAmazonS3 s3, string bucket) => ById(RulesOf(await Read(s3, bucket)));

    /// <summary>The boto3 dicts of <paramref name="rules"/>, sorted by ID.</summary>
    public static List<Dictionary<string, object?>> Want(params LifecycleRule[] rules) => ById(S3Fidelity.BotoRules(rules));

    /// <summary>
    /// <c>_poll(probe, predicate, description=...)</c>: calls <paramref name="probe"/> every
    /// <paramref name="intervalS"/> seconds until <paramref name="predicate"/> holds and returns that
    /// result; fails quoting the last one once <paramref name="timeoutS"/> passes.
    /// </summary>
    public static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, string description = "condition", double timeoutS = PropagationDeadlineS, double intervalS = 2.0)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(predicate);
        var clock = FidelityTime.StartNew();
        T last = default!;
        while (clock.Elapsed.TotalSeconds < timeoutS)
        {
            last = await probe();
            if (predicate(last))
            {
                return last;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }

        throw FidelityAssert.Fail($"{description} not met within {timeoutS.ToString("0.0##", CultureInfo.InvariantCulture)}s. Last result: {Py.Repr(last)}");
    }

    /// <summary>
    /// <c>_await_rules(s3, bucket, want_ids, description)</c>: polls until the stored rule ids are
    /// <paramref name="wantIds"/> (sorted), and returns the rules sorted by ID.
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> AwaitRules(IAmazonS3 s3, string bucket, IEnumerable<string?> wantIds, string description)
    {
        var want = wantIds.Order(StringComparer.Ordinal).ToList();
        var body = await Poll(
            () => Read(s3, bucket),
            b => RulesOf(b).Select(r => (string?)r.GetValueOrDefault("ID")).Order(StringComparer.Ordinal).SequenceEqual(want),
            description);
        return ById(RulesOf(body));
    }

    /// <summary><c>_expiration(s3, bucket, key)</c>: HeadObject's <c>x-amz-expiration</c>, or null.</summary>
    public static Task<string?> Expiration(AmazonS3Client s3, string bucket, string key) => S3Fidelity.HeadExpiration(s3, bucket, key);

    /// <summary><c>_parse_expiration(header)</c>: the header's expiry (UTC) and rule id.</summary>
    public static (DateTime Expiry, string Rule) ParseExpiration(string? header)
    {
        var m = header is null ? Match.Empty : ExpirationForm.Match(header);
        FidelityAssert.Ensure(m.Success, $"x-amz-expiration must read expiry-date=\"...\", rule-id=\"...\"; got {Py.Repr(header)}");
        var when = DateTime.ParseExact(m.Groups[1].Value, "ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        return (DateTime.SpecifyKind(when, DateTimeKind.Utc), m.Groups[2].Value);
    }

    /// <summary><c>_parse_expiration(header)[1]</c>.</summary>
    public static string RuleOf(string? header) => ParseExpiration(header).Rule;

    /// <summary>
    /// <c>_await_rule_id(s3, bucket, key, rule_id)</c>: polls HeadObject until the object's expiration
    /// names <paramref name="ruleId"/>, and returns the raw header.
    /// </summary>
    public static async Task<string> AwaitRuleId(AmazonS3Client s3, string bucket, string key, string ruleId) =>
        (await Poll(
            () => Expiration(s3, bucket, key),
            h => h is not null && RuleOf(h) == ruleId,
            $"HeadObject {Py.Repr(key)} stamped by rule {Py.Repr(ruleId)}"))!;

    /// <summary><c>_error(fn)</c>: the (code, message) <paramref name="call"/> raises; a success fails the check.</summary>
    public static Task<(string? Code, string? Message)> Error(Func<Task> call, string onSuccess = "the call succeeded; real AWS rejects it, so there is no error to read") =>
        S3Fidelity.ErrorPair(call, onSuccess);

    /// <summary>
    /// The rejection checks' positive control: puts <paramref name="control"/>, waits for its rule ids,
    /// and asserts it reads back unchanged; returns that read (<c>before</c>).
    /// </summary>
    public static async Task<List<Dictionary<string, object?>>> PutControl(IAmazonS3 s3, string bucket, params LifecycleRule[] control)
    {
        await PutRules(s3, bucket, control);
        var before = await AwaitRules(s3, bucket, control.Select(r => r.Id), "the control rules are readable");
        FidelityAssert.Ensure(
            Py.Equal(before, Want(control)),
            $"the control document must be accepted and read back unchanged; read {Py.Repr(before)}");
        return before;
    }

    /// <summary>The rejection checks' "effect absent": the stored rules, sorted by ID, are still <paramref name="before"/>.</summary>
    public static async Task AssertUntouched(IAmazonS3 s3, string bucket, List<Dictionary<string, object?>> before, string? message = null)
    {
        var after = await SortedRules(s3, bucket);
        FidelityAssert.Ensure(
            Py.Equal(after, before),
            message?.Replace("{before}", Py.Repr(before), StringComparison.Ordinal).Replace("{after}", Py.Repr(after), StringComparison.Ordinal)
                ?? $"the refused put must leave the stored configuration untouched; it was {Py.Repr(before)} and is now {Py.Repr(after)}");
    }

    /// <summary><c>put_object(Bucket=bucket, Key=key, Body=body, Tagging=tagging)</c>; no tagging when null.</summary>
    public static Task<PutObjectResponse> PutObject(IAmazonS3 s3, string bucket, string key, string? tagging = null, string body = "x")
    {
        ArgumentNullException.ThrowIfNull(s3);
        var request = new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = body };
        if (tagging is not null)
        {
            request.TagSet = S3Fidelity.TagSet(tagging);
        }

        return s3.PutObjectAsync(request);
    }
}

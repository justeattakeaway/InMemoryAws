using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the lifecycle ports share: putting rules (through the SDK, or as a hand-written document for
/// what the SDK can't send), reading them back or the refusal boto3 raises when there are none, and
/// the <c>x-amz-expiration</c> header a rule stamps on an object.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary>S3's message for <c>MalformedXML</c>.</summary>
    public const string SchemaRefusalMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary><c>("MalformedXML", "The XML you provided was not well-formed ...")</c>.</summary>
    public static readonly (string? Code, string? Message) SchemaRefusal = ("MalformedXML", SchemaRefusalMessage);

    /// <summary>
    /// <c>("NoSuchLifecycleConfiguration", "The lifecycle configuration does not exist")</c>: what
    /// GetBucketLifecycleConfiguration raises for a bucket with no lifecycle configuration.
    /// </summary>
    public static readonly (string? Code, string? Message) NoLifecycle = ("NoSuchLifecycleConfiguration", "The lifecycle configuration does not exist");

    /// <summary>The <c>x-amz-expiration</c> header's documented form.</summary>
    public static readonly Regex ExpirationHeaderForm = new("^expiry-date=\"(?<date>[^\"]+)\", rule-id=\"(?<rule>[^\"]+)\"$", RegexOptions.CultureInvariant);

    /// <summary>The checks' namespace for a hand-written lifecycle document.</summary>
    public const string S3Namespace = "http://s3.amazonaws.com/doc/2006-03-01/";

    /// <summary><c>s3.put_bucket_lifecycle_configuration(Bucket=bucket, LifecycleConfiguration={"Rules": rules})</c>.</summary>
    public static Task<PutLifecycleConfigurationResponse> PutLifecycle(IAmazonS3 s3, string bucket, params LifecycleRule[] rules)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutLifecycleConfigurationAsync(new PutLifecycleConfigurationRequest
        {
            BucketName = bucket,
            Configuration = new LifecycleConfiguration { Rules = [.. rules] },
        });
    }

    /// <summary>
    /// PutBucketLifecycleConfiguration with <paramref name="document"/> as the exact request body (the
    /// checks swap the serialized body in a botocore hook, recomputing its checksum), for documents
    /// the SDK's model can't hold. An error response throws as the SDK would; returns the status.
    /// </summary>
    public static async Task<int> PutLifecycleDocument(FidelityContext ctx, string bucket, string document)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(document);
        var body = System.Text.Encoding.UTF8.GetBytes(document);
        var http = ctx.RawHttpClient(InMemoryAws.Http.AwsServiceType.S3);
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{bucket}?lifecycle");
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/xml");
        request.Content.Headers.ContentMD5 = Md5(body);
        using var response = await http.SendAsync(request, ctx.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(ctx.CancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var root = text.Length == 0 ? null : System.Xml.Linq.XDocument.Parse(text).Root;
            throw new AmazonS3Exception(root?.Element("Message")?.Value)
            {
                ErrorCode = root?.Element("Code")?.Value,
                StatusCode = response.StatusCode,
            };
        }

        return (int)response.StatusCode;
    }

    /// <summary>
    /// <c>_refusal(lambda: s3.get_bucket_lifecycle_configuration(Bucket=bucket))</c>: the (code, message)
    /// of the refusal, read off the wire (the .NET SDK answers a missing configuration as an empty one).
    /// </summary>
    public static async Task<(string? Code, string? Message)> LifecycleRefusal(FidelityContext ctx, string bucket) =>
        Botocore(await RawError(ctx, "GET", $"{bucket}?lifecycle", "expected a ClientError, but the call SUCCEEDED"));

    /// <summary>
    /// The stored rules as boto3 dicts, or the error code GetBucketLifecycleConfiguration raises (the
    /// checks' <c>_rules</c> that answer <c>exc.response["Error"]["Code"]</c>).
    /// </summary>
    public static async Task<object?> LifecycleRulesOrCode(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await LifecycleRules(s3, bucket);
        return (object?)rules ?? code;
    }

    /// <summary>
    /// The checks' lifecycle convergence loops: reads <see cref="LifecycleRulesOrCode"/> every
    /// <paramref name="intervalS"/> seconds until <paramref name="done"/> holds or
    /// <paramref name="budgetS"/> seconds pass, and returns the last read (the rules, or the error code).
    /// </summary>
    public static async Task<object?> PollLifecycleRules(IAmazonS3 s3, string bucket, Func<object?, bool> done, double budgetS, double intervalS = 2.0)
    {
        ArgumentNullException.ThrowIfNull(done);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var seen = await LifecycleRulesOrCode(s3, bucket);
            if (done(seen) || clock.Elapsed.TotalSeconds > budgetS)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
        }
    }

    /// <summary>The stored rules as boto3 dicts; a missing configuration fails the check as the raised error would.</summary>
    public static async Task<List<Dictionary<string, object?>>> StoredLifecycleRules(IAmazonS3 s3, string bucket)
    {
        var (rules, code) = await LifecycleRules(s3, bucket);
        return rules ?? throw FidelityAssert.Fail($"GetBucketLifecycleConfiguration raised {code}");
    }

    /// <summary>The boto3 dicts of <paramref name="rules"/>, as a read of them would give them back.</summary>
    public static List<Dictionary<string, object?>> BotoRules(params LifecycleRule[] rules) => [.. rules.Select(Boto)];

    /// <summary><c>head_object(...).get("Expiration")</c>: the raw <c>x-amz-expiration</c> header, or null.</summary>
    public static async Task<string?> HeadExpiration(AmazonS3Client s3, string bucket, string key)
    {
        var (_, headers) = await WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, key));
        return headers.GetValueOrDefault("x-amz-expiration");
    }

    /// <summary>
    /// HeadObject's <c>LastModified</c> (UTC) and raw <c>x-amz-expiration</c> header, from one request.
    /// </summary>
    public static async Task<(DateTime LastModified, string? Expiration, long ContentLength)> HeadWithExpiration(AmazonS3Client s3, string bucket, string key)
    {
        var (head, headers) = await WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, key));
        return (Utc(head.LastModified), headers.GetValueOrDefault("x-amz-expiration"), head.ContentLength);
    }

    /// <summary>
    /// The (expiry, rule id) an <c>x-amz-expiration</c> header names, or null for no header; a header
    /// not in the documented form fails the check.
    /// </summary>
    public static (DateTime When, string Rule)? ExpirationStamp(string? header, string what = "x-amz-expiration")
    {
        if (header is null)
        {
            return null;
        }

        var match = ExpirationHeaderForm.Match(header);
        FidelityAssert.Ensure(match.Success, $"{what} is not in the documented form: {Py.Repr(header)}");
        var when = DateTime.ParseExact(match.Groups["date"].Value, "ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        return (DateTime.SpecifyKind(when, DateTimeKind.Utc), match.Groups["rule"].Value);
    }

    /// <summary>The Python <c>repr</c> of an <see cref="ExpirationStamp"/> (the expiry in ISO 8601).</summary>
    public static string ReprStamp((DateTime When, string Rule)? stamp) =>
        stamp is { } s ? $"({s.When.ToString("O", CultureInfo.InvariantCulture)}, {Py.Repr(s.Rule)})" : "None";

    /// <summary>Creation time plus <paramref name="days"/>, rounded up to the next midnight UTC (kept when already midnight).</summary>
    public static DateTime MidnightAfter(DateTime written, int days)
    {
        var due = Utc(written).AddDays(days);
        var midnight = DateTime.SpecifyKind(due.Date, DateTimeKind.Utc);
        return midnight == due ? midnight : midnight.AddDays(1);
    }

    /// <summary>Midnight UTC on the day after creation plus <paramref name="days"/> (the checks that always round up).</summary>
    public static DateTime NextMidnightAfter(DateTime written, int days) =>
        DateTime.SpecifyKind(Utc(written).AddDays(days).Date.AddDays(1), DateTimeKind.Utc);

    /// <summary>
    /// One enabled rule under <c>{"Prefix": prefix}</c> whose transitions are
    /// <c>{"Days": days, "StorageClass": class}</c> for each step (the transition-order checks' <c>_rule</c>).
    /// </summary>
    public static LifecycleRule TransitionRule(string id, string prefix, (int Days, string StorageClass)[] steps) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = prefix },
        Transitions = [.. steps.Select(s => new LifecycleTransition { Days = s.Days, StorageClass = new S3StorageClass(s.StorageClass) })],
    };

    /// <summary>
    /// One enabled rule under <c>{"Prefix": prefix}</c> whose noncurrent-version transitions are
    /// <c>{"NoncurrentDays": days, "StorageClass": class}</c> for each step.
    /// </summary>
    public static LifecycleRule NoncurrentTransitionRule(string id, string prefix, (int Days, string StorageClass)[] steps) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = new LifecycleFilter { Prefix = prefix },
        NoncurrentVersionTransitions = [.. steps.Select(s => new LifecycleRuleNoncurrentVersionTransition { NoncurrentDays = s.Days, StorageClass = new S3StorageClass(s.StorageClass) })],
    };

    /// <summary>
    /// The one stored rule's transitions as sorted <c>(days, storage_class)</c> pairs; a configuration
    /// with other than one rule fails the check.
    /// </summary>
    public static async Task<List<(int Days, string StorageClass)>> StoredTransitions(IAmazonS3 s3, string bucket)
    {
        var rules = await StoredLifecycleRules(s3, bucket);
        FidelityAssert.Ensure(rules.Count == 1, $"stored rules: {Py.Repr(rules)}; expected exactly one");
        return [.. ((List<Dictionary<string, object?>>?)rules[0].GetValueOrDefault("Transitions") ?? [])
            .Select(t => ((int)t["Days"]!, (string)t["StorageClass"]!)).Order()];
    }

    /// <summary>The one stored rule's noncurrent-version transitions as sorted <c>(noncurrent_days, storage_class)</c> pairs.</summary>
    public static async Task<List<(int Days, string StorageClass)>> StoredNoncurrentTransitions(IAmazonS3 s3, string bucket)
    {
        var rules = await StoredLifecycleRules(s3, bucket);
        FidelityAssert.Ensure(rules.Count == 1, $"expected the one rule written, read {Py.Repr(rules)}");
        return [.. ((List<Dictionary<string, object?>>?)rules[0].GetValueOrDefault("NoncurrentVersionTransitions") ?? [])
            .Select(t => ((int)t["NoncurrentDays"]!, (string)t["StorageClass"]!)).Order()];
    }

    /// <summary>A tag set written as a <c>Tagging</c> query string (<c>"team=red&amp;stage=raw"</c>).</summary>
    public static List<Tag> TagSet(string tagging)
    {
        ArgumentNullException.ThrowIfNull(tagging);
        return [.. tagging.Split('&').Select(pair => pair.Split('=', 2)).Select(kv => new Tag { Key = kv[0], Value = kv[1] })];
    }

    /// <summary>A lifecycle tag: <c>{"Key": key, "Value": value}</c>.</summary>
    public static Tag LifecycleTag(string key, string value) => new() { Key = key, Value = value };
}

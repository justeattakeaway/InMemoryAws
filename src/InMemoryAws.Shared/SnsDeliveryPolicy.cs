using System.Text.Json;
using System.Text.Json.Nodes;

namespace InMemoryAws;

/// <summary>
/// The retry and request settings SNS applies when delivering to an HTTP/S endpoint, resolved
/// from the subscription's <c>DeliveryPolicy</c>, falling back to the topic's, then to AWS defaults.
/// See https://docs.aws.amazon.com/sns/latest/dg/sns-message-delivery-retries.html
/// </summary>
internal sealed class SnsDeliveryPolicy
{
    public const string DefaultContentType = "text/plain; charset=UTF-8";

    public static SnsDeliveryPolicy Default { get; } = new();

    public int NumRetries { get; private set; } = 3;
    public int NumNoDelayRetries { get; private set; }
    public int NumMinDelayRetries { get; private set; }
    public int NumMaxDelayRetries { get; private set; }
    public int MinDelayTargetSeconds { get; private set; } = 20;
    public int MaxDelayTargetSeconds { get; private set; } = 20;
    public string BackoffFunction { get; private set; } = "linear";
    public string ContentType { get; private set; } = DefaultContentType;

    private const string InvalidPolicy = "Invalid parameter: DeliveryPolicy: ";

    /// <summary>
    /// Throws <see cref="InternalInvalidParameterException"/>, its message starting with
    /// <paramref name="invalid"/>, unless the policy is a JSON object.
    /// </summary>
    private static void Validate(string? policy, string invalid)
    {
        if (string.IsNullOrWhiteSpace(policy))
        {
            return;
        }

        try
        {
            if (JsonNode.Parse(policy!) is not JsonObject)
            {
                throw new InternalInvalidParameterException($"{invalid}Delivery policy must be a JSON object");
            }
        }
        catch (JsonException)
        {
            throw new InternalInvalidParameterException($"{invalid}Delivery policy is not valid JSON");
        }
    }

    /// <summary>The fields of a subscription retry policy, in the order SNS stores them.</summary>
    private static readonly string[] RetryPolicyFields =
        ["minDelayTarget", "maxDelayTarget", "numRetries", "numMaxDelayRetries", "numNoDelayRetries", "numMinDelayRetries", "backoffFunction"];

    /// <summary>
    /// A subscription <c>DeliveryPolicy</c> in the form SNS stores and reads back: every section
    /// present (<see langword="null"/> when not given), every retry policy field present
    /// (<see langword="null"/> when not given), and <c>guaranteed</c> defaulting to
    /// <see langword="false"/>. Fields SNS does not define are dropped. A value that is not a JSON
    /// object is returned unchanged; <see cref="Validate"/> refuses it.
    /// </summary>
    public static string NormalizeSubscriptionPolicy(string policy)
    {
        if (Parse(policy) is not { } sent)
        {
            return policy;
        }

        return new JsonObject
        {
            ["healthyRetryPolicy"] = Section(sent["healthyRetryPolicy"], RetryPolicyFields),
            ["sicklyRetryPolicy"] = Section(sent["sicklyRetryPolicy"], RetryPolicyFields),
            ["throttlePolicy"] = Section(sent["throttlePolicy"], "maxReceivesPerSecond"),
            ["requestPolicy"] = Section(sent["requestPolicy"], "headerContentType"),
            ["guaranteed"] = sent["guaranteed"]?.DeepClone() ?? JsonValue.Create(false),
        }.ToJsonString();

        static JsonObject? Section(JsonNode? section, params string[] fields)
        {
            if (section is not JsonObject given)
            {
                return null;
            }

            var normalized = new JsonObject();
            foreach (var field in fields)
            {
                normalized[field] = field == "backoffFunction" && given[field] is JsonValue named && named.TryGetValue<string>(out var function)
                    ? JsonValue.Create(BackoffFunctions.FirstOrDefault(f => string.Equals(f, function, StringComparison.OrdinalIgnoreCase)) ?? function)
                    : given[field]?.DeepClone();
            }

            return normalized;
        }
    }

    /// <summary>The backoff functions SNS accepts in a retry policy.</summary>
    private static readonly string[] BackoffFunctions = ["linear", "arithmetic", "geometric", "exponential"];

    /// <summary>The longest a single retry delay, and all of a policy's retries together, may take.</summary>
    private const int MaxRetrySeconds = 3600;

    /// <summary>
    /// Validates a topic's <c>DeliveryPolicy</c>: well-formed JSON, and a default retry policy, throttle
    /// policy and request policy within the bounds SNS documents. An empty value clears the policy.
    /// </summary>
    /// <param name="policy">The policy as sent.</param>
    /// <param name="attributesReason">What CreateTopic puts before the reason; SetTopicAttributes puts nothing.</param>
    public static void ValidateTopicPolicy(string? policy, string attributesReason = "")
    {
        var invalid = $"Invalid parameter: {attributesReason}DeliveryPolicy: ";
        Validate(policy, invalid);
        if (string.IsNullOrWhiteSpace(policy) || Parse(policy)?["http"] is not JsonObject http)
        {
            return;
        }

        if (http["defaultHealthyRetryPolicy"] is JsonObject retry)
        {
            ValidateRetryPolicy(retry, "http.defaultHealthyRetryPolicy", invalid);
        }

        if (http["defaultThrottlePolicy"] is JsonObject throttle && GetInt(throttle, "maxReceivesPerSecond") is < 1)
        {
            throw new InternalInvalidParameterException($"{invalid}http.defaultThrottlePolicy.maxReceivesPerSecond must be >= 1");
        }

        if (http["defaultRequestPolicy"] is JsonObject request
            && request["headerContentType"] is JsonValue contentType
            && contentType.TryGetValue<string>(out var header)
            && !string.IsNullOrWhiteSpace(header)
            && !IsTopicContentType(header))
        {
            throw new InternalInvalidParameterException(
                $"{invalid}http.defaultRequestPolicy: Content-Type set at the Topic DeliveryPolicy level can only be application/json or text/plain.");
        }
    }

    /// <summary>
    /// Whether a topic may name <paramref name="contentType"/>, whatever its parameters: SNS's own
    /// default is <see cref="DefaultContentType"/>.
    /// </summary>
    private static bool IsTopicContentType(string contentType)
    {
        var mediaType = contentType.Split(';')[0].Trim();
        return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase)
               || string.Equals(mediaType, "text/plain", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Validates a subscription's <c>DeliveryPolicy</c>: well-formed JSON, and a
    /// <c>healthyRetryPolicy</c> within the bounds SNS documents. SNS checks this on every protocol,
    /// SQS included, though only HTTP/S delivery reads it. An empty value clears the policy.
    /// </summary>
    public static void ValidateSubscriptionPolicy(string? policy)
    {
        Validate(policy, InvalidPolicy);
        if (!string.IsNullOrWhiteSpace(policy) && Parse(policy)?["healthyRetryPolicy"] is JsonObject retry)
        {
            ValidateRetryPolicy(retry, "healthyRetryPolicy", InvalidPolicy);
        }
    }

    /// <summary>
    /// The bounds of a retry policy, refused with a message starting with
    /// <paramref name="invalid"/>, then <paramref name="path"/> naming where it sits. Fields are
    /// compared with one another only when the policy gives both.
    /// </summary>
    private static void ValidateRetryPolicy(JsonObject retry, string path, string invalid)
    {
        var numRetries = GetInt(retry, "numRetries");
        if (numRetries is > 100)
        {
            throw new InternalInvalidParameterException($"{invalid}{path}.numRetries must be less than or equal to 100");
        }

        if (numRetries is < 0)
        {
            throw new InternalInvalidParameterException($"{invalid}{path}.numRetries must be greater than or equal to 0");
        }

        var maxDelay = GetInt(retry, "maxDelayTarget");
        if (maxDelay is > MaxRetrySeconds)
        {
            throw new InternalInvalidParameterException($"{invalid}{path}.maxDelayTarget must be less than or equal to {MaxRetrySeconds}");
        }

        if (maxDelay < GetInt(retry, "minDelayTarget"))
        {
            throw new InternalInvalidParameterException($"{invalid}{path}.maxDelayTarget must be greater than or equal to minDelayTarget");
        }

        var phases = (long)(GetInt(retry, "numMinDelayRetries") ?? 0)
                     + (GetInt(retry, "numNoDelayRetries") ?? 0)
                     + (GetInt(retry, "numMaxDelayRetries") ?? 0);
        if (numRetries < phases)
        {
            throw new InternalInvalidParameterException(
                $"{invalid}{path}.numRetries must be greater than or equal to total of numMinDelayRetries, numNoDelayRetries and numMaxDelayRetries");
        }

        // A backoff function is named in any letter case (and stored in lower case).
        if (retry["backoffFunction"] is JsonNode backoff
            && (backoff is not JsonValue value || !value.TryGetValue<string>(out var function) || !BackoffFunctions.Contains(function, StringComparer.OrdinalIgnoreCase)))
        {
            var given = backoff is JsonValue text && text.TryGetValue<string>(out var named) ? named : backoff.ToJsonString();
            throw new InternalInvalidParameterException(
                $"{invalid}Invalid JSON member value [{path}.backoffFunction]: the value [{given}] is not a valid backoff function");
        }

        var policy = new SnsDeliveryPolicy();
        policy.ApplyRetryPolicy(retry);
        if (policy.LeastRetrySeconds > MaxRetrySeconds)
        {
            throw new InternalInvalidParameterException(
                $"{invalid}{path}: Total policy retry time cannot be greater than {MaxRetrySeconds} seconds");
        }
    }

    /// <summary>
    /// The least time the retries can take: exact when the two delays are equal. The backoff phase
    /// counts at the minimum delay, because <see cref="Shape"/> only approximates SNS's curves and a
    /// policy SNS might accept must not be refused.
    /// </summary>
    private long LeastRetrySeconds
    {
        get
        {
            var noDelay = Math.Min(NumNoDelayRetries, NumRetries);
            var maxDelay = Math.Min(NumMaxDelayRetries, NumRetries - noDelay);
            return ((long)maxDelay * MaxDelayTargetSeconds) + ((long)(NumRetries - noDelay - maxDelay) * MinDelayTargetSeconds);
        }
    }

    /// <summary>
    /// Resolves the effective policy. Topic-level policies use the AWS topic shape
    /// (<c>{"http": {"defaultHealthyRetryPolicy": ..., "defaultRequestPolicy": ..., "disableSubscriptionOverrides": ...}}</c>)
    /// and set the baseline; the subscription-level policy (<c>{"healthyRetryPolicy": ..., "requestPolicy": ...}</c>)
    /// then overrides it unless the topic disables overrides. With neither, the AWS defaults apply
    /// (3 retries, 20 seconds apart, linear).
    /// </summary>
    public static SnsDeliveryPolicy Resolve(string? subscriptionPolicy, string? topicPolicy)
    {
        var topic = Parse(topicPolicy)?["http"] as JsonObject;
        var subscription = Parse(subscriptionPolicy);
        if (topic is null && subscription is null)
        {
            return Default;
        }

        var policy = new SnsDeliveryPolicy();
        var overridesDisabled = false;
        if (topic is not null)
        {
            policy.ApplyRetryPolicy(topic["defaultHealthyRetryPolicy"] as JsonObject);
            policy.ApplyRequestPolicy(topic["defaultRequestPolicy"] as JsonObject);
            overridesDisabled = topic["disableSubscriptionOverrides"] is JsonValue disable &&
                                (disable.TryGetValue<bool>(out var b) ? b
                                    : disable.TryGetValue<string>(out var s) && bool.TryParse(s, out var parsed) && parsed);
        }

        if (subscription is not null && !overridesDisabled)
        {
            policy.ApplyRetryPolicy(subscription["healthyRetryPolicy"] as JsonObject);
            policy.ApplyRequestPolicy(subscription["requestPolicy"] as JsonObject);
        }

        return policy;
    }

    private void ApplyRetryPolicy(JsonObject? retry)
    {
        if (retry is null)
        {
            return;
        }

        NumRetries = Clamp(GetInt(retry, "numRetries") ?? NumRetries, 0, 100);
        NumNoDelayRetries = Math.Max(0, GetInt(retry, "numNoDelayRetries") ?? NumNoDelayRetries);
        NumMinDelayRetries = Math.Max(0, GetInt(retry, "numMinDelayRetries") ?? NumMinDelayRetries);
        NumMaxDelayRetries = Math.Max(0, GetInt(retry, "numMaxDelayRetries") ?? NumMaxDelayRetries);
        MinDelayTargetSeconds = Clamp(GetInt(retry, "minDelayTarget") ?? MinDelayTargetSeconds, 1, 3600);
        MaxDelayTargetSeconds = Clamp(GetInt(retry, "maxDelayTarget") ?? MaxDelayTargetSeconds, MinDelayTargetSeconds, 3600);
        if (retry["backoffFunction"] is JsonValue backoff && backoff.TryGetValue<string>(out var function))
        {
            BackoffFunction = function;
        }
    }

    private void ApplyRequestPolicy(JsonObject? request)
    {
        if (request?["headerContentType"] is JsonValue contentType &&
            contentType.TryGetValue<string>(out var header) &&
            !string.IsNullOrWhiteSpace(header))
        {
            ContentType = header;
        }
    }

    /// <summary>
    /// The delay to wait before each retry, in order. Retries are split into the four AWS phases:
    /// immediate, pre-backoff (min delay), backoff (min to max along the backoff function), and
    /// post-backoff (max delay).
    /// </summary>
    public IReadOnlyList<TimeSpan> GetRetryDelays()
    {
        var delays = new List<TimeSpan>(NumRetries);
        var min = TimeSpan.FromSeconds(MinDelayTargetSeconds);
        var max = TimeSpan.FromSeconds(MaxDelayTargetSeconds);

        var noDelay = Math.Min(NumNoDelayRetries, NumRetries);
        var minDelay = Math.Min(NumMinDelayRetries, NumRetries - noDelay);
        var maxDelay = Math.Min(NumMaxDelayRetries, NumRetries - noDelay - minDelay);
        var backoff = NumRetries - noDelay - minDelay - maxDelay;

        for (var i = 0; i < noDelay; i++)
        {
            delays.Add(TimeSpan.Zero);
        }
        for (var i = 0; i < minDelay; i++)
        {
            delays.Add(min);
        }
        for (var i = 0; i < backoff; i++)
        {
            // Position along the backoff phase, 0 for the first retry and 1 for the last.
            var fraction = backoff == 1 ? 1.0 : (double)i / (backoff - 1);
            delays.Add(min + TimeSpan.FromTicks((long)((max - min).Ticks * Shape(fraction))));
        }
        for (var i = 0; i < maxDelay; i++)
        {
            delays.Add(max);
        }

        return delays;
    }

    // Approximates the AWS backoff curves: linear grows steadily; arithmetic and geometric climb
    // faster; exponential reaches the maximum delay the quickest.
    private double Shape(double fraction)
    {
        if (string.Equals(BackoffFunction, "arithmetic", StringComparison.OrdinalIgnoreCase))
        {
            return 1 - Math.Pow(1 - fraction, 2);
        }
        if (string.Equals(BackoffFunction, "geometric", StringComparison.OrdinalIgnoreCase))
        {
            return 1 - Math.Pow(1 - fraction, 3);
        }
        if (string.Equals(BackoffFunction, "exponential", StringComparison.OrdinalIgnoreCase))
        {
            return 1 - Math.Pow(1 - fraction, 4);
        }
        return fraction;
    }

    private static JsonObject? Parse(string? policy)
    {
        if (string.IsNullOrWhiteSpace(policy))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(policy!) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? GetInt(JsonObject obj, string name)
    {
        if (obj[name] is JsonValue value)
        {
            if (value.TryGetValue<int>(out var i))
            {
                return i;
            }
            if (value.TryGetValue<double>(out var d))
            {
                return (int)d;
            }
            if (value.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }
        return null;
    }

    private static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));
}

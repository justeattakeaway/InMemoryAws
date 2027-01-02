#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>Subscription operations.</summary>
internal sealed partial class InternalSnsClient
{
    /// <summary>SNS answers every request for a subscription that doesn't exist with this message.</summary>
    internal const string SubscriptionDoesNotExist = "Subscription does not exist";

    /// <summary>
    /// The protocols SNS knows. This cloud delivers to <c>sqs</c>, <c>http</c> and <c>https</c>, and
    /// takes <c>email</c> and <c>email-json</c> subscriptions, which stay pending confirmation, and
    /// <c>lambda</c> ones, which are confirmed but never delivered to.
    /// </summary>
    private static readonly string[] KnownProtocols = ["http", "https", "email", "email-json", "sms", "sqs", "application", "lambda", "firehose"];

    /// <summary>The subscription attributes a caller can set, at <c>Subscribe</c> or afterwards.</summary>
    private static readonly HashSet<string> SettableSubscriptionAttributes = new(StringComparer.Ordinal)
    {
        SnsSubscriptionAttributes.RawMessageDelivery,
        SnsSubscriptionAttributes.FilterPolicy,
        SnsSubscriptionAttributes.FilterPolicyScope,
        SnsSubscriptionAttributes.RedrivePolicy,
        SnsSubscriptionAttributes.DeliveryPolicy,
        SnsSubscriptionAttributes.SubscriptionRoleArn,
        SnsSubscriptionAttributes.ReplayPolicy,
    };

    public SubscribeResponse Subscribe(SubscribeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn, anyAccount: true);
        var protocol = NormalizeProtocol(request.Protocol);
        Authorize(topic, SnsActionName.Subscribe, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["sns:Protocol"] = protocol,
            ["sns:Endpoint"] = request.Endpoint,
        });
        switch (protocol)
        {
            case "sqs":
                if (!SnsArn.IsSqsQueueArn(request.Endpoint))
                {
                    throw new InternalInvalidParameterException("Invalid parameter: SQS endpoint ARN");
                }

                if (request.Endpoint.EndsWith(".fifo", StringComparison.Ordinal) && !topic.IsFifo)
                {
                    throw new InternalInvalidParameterException(
                        "Invalid parameter: Invalid parameter: Endpoint Reason: FIFO SQS Queues can not be subscribed to standard SNS topics");
                }

                break;

            case "http":
            case "https":
                if (!Uri.TryCreate(request.Endpoint, UriKind.Absolute, out var endpointUri) ||
                    !string.Equals(endpointUri.Scheme, protocol, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InternalInvalidParameterException(
                        $"Invalid parameter: Endpoint: Endpoint must be a valid {protocol} URL");
                }

                break;

            case "email":
            case "email-json":
                // SNS takes no email subscription on a FIFO topic.
                if (topic.IsFifo)
                {
                    throw new InternalInvalidParameterException($"Invalid parameter: Invalid protocol type: {protocol}");
                }

                if (!IsEmailAddress(request.Endpoint))
                {
                    throw new InternalInvalidParameterException("Invalid parameter: Email address");
                }

                break;

            case "lambda":
                // A Lambda subscription is confirmed at once, with no handshake. The cloud emulates no
                // Lambda, so it is kept, listed and counted, but a publish never reaches it.
                if (!Arn.TryParse(request.Endpoint, out var function) || function.Service != "lambda")
                {
                    throw new InternalInvalidParameterException("Invalid parameter: Lambda endpoint ARN");
                }

                break;

            case "sms" when request.Endpoint is null || !E164.IsMatch(request.Endpoint):
                throw new InternalInvalidParameterException($"Invalid SMS endpoint: {request.Endpoint}");

            default:
                if (!KnownProtocols.Contains(protocol, StringComparer.Ordinal))
                {
                    throw new InternalInvalidParameterException(
                        $"Invalid parameter: Amazon SNS does not support this protocol string: {request.Protocol}");
                }

                throw new NotSupportedException("Only the sqs, http, https, email, email-json and lambda protocols are supported.");
        }

        var requested = request.Attributes ?? [];
        foreach (var name in requested.Keys)
        {
            if (!SettableSubscriptionAttributes.Contains(name))
            {
                throw new InternalInvalidParameterException($"Invalid parameter: Attributes Reason: Unknown attribute {name}");
            }
        }

        // HTTP/S and email endpoints have to confirm before they receive anything, as on AWS, and so does a queue
        // whose owner isn't the one subscribing it. A cloud that is the only account there is takes every queue for
        // its own. The cloud sends no email, so an email subscription stays pending until ConfirmSubscription
        // presents its token.
        var pending = protocol is "http" or "https" or "email" or "email-json"
            || (protocol == "sqs" && _cloud.Accounts is not null && Arn.AccountOf(request.Endpoint) != _cloud.CurrentAccountId);
        var snsSubscription = new SnsSubscription
        {
            SubscriptionArn = SnsArn.NewSubscriptionArn(topic.Arn),
            Topic = topic,
            Owner = _cloud,
            EndPoint = request.Endpoint,
            Protocol = protocol,
            Raw = false,
            FilterPolicy = string.Empty,
            PendingConfirmation = pending,
            AuthenticateOnUnsubscribe = protocol == "sqs" && !pending,
        };

        // Apply the scope before the policy so a nested (body-scoped) policy validates correctly.
        if (requested.TryGetValue(SnsSubscriptionAttributes.FilterPolicyScope, out var scope))
        {
            ApplySubscriptionAttribute(topic, snsSubscription, SnsSubscriptionAttributes.FilterPolicyScope, scope, atSubscribe: true);
        }

        foreach (var (name, value) in requested)
        {
            if (!name.Equals(SnsSubscriptionAttributes.FilterPolicyScope, StringComparison.Ordinal))
            {
                ApplySubscriptionAttribute(topic, snsSubscription, name, value, atSubscribe: true);
            }
        }

        // Subscribing the same endpoint again returns the existing subscription, unless the request
        // asks for attributes it doesn't have.
        var (subscription, leftPending) = topic.Subscribe(snsSubscription, existing =>
        {
            if (requested.Any(a => !SubscriptionAttributeMatches(existing, a.Key, a.Value)))
            {
                throw new InternalInvalidParameterException(
                    "Invalid parameter: Attributes Reason: Subscription already exists with different attributes");
            }
        });

        return new SubscribeResponse
        {
            // AWS only hands back the ARN of an unconfirmed subscription when asked to.
            SubscriptionArn = leftPending && request.ReturnSubscriptionArn != true
                ? "pending confirmation"
                : subscription.SubscriptionArn
        }.SetCommonProperties();
    }

    public UnsubscribeResponse Unsubscribe(UnsubscribeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        SnsArn.EnsureSubscriptionArn(request.SubscriptionArn);

        // Unsubscribing a subscription that doesn't exist succeeds, as on AWS. One still pending
        // confirmation can't be unsubscribed (DeleteTopic removes it).
        if (FindSubscription(request.SubscriptionArn!, anyRegion: IsAnonymous) is { } subscription)
        {
            var byOwner = !IsAnonymous && ReferenceEquals(subscription.Owner, _cloud);
            if (!byOwner && subscription.AuthenticateOnUnsubscribe && (IsAnonymous || !ReferenceEquals(subscription.Topic.Cloud, _cloud)))
            {
                Access?.Call?.Needs("sns:" + SnsActionName.Unsubscribe, subscription.TopicArn);
                throw Unauthorized("This subscription may only be deleted by an authorized user.");
            }

            AuthorizeOn(subscription, SnsActionName.Unsubscribe);
            if (subscription.PendingConfirmation)
            {
                throw new InternalInvalidParameterException(
                    "Invalid parameter: SubscriptionArn Reason: Cannot unsubscribe a subscription that is pending confirmation");
            }

            subscription.Topic.Unsubscribe(subscription, byOwner);
        }

        return new UnsubscribeResponse().SetCommonProperties();
    }

    public GetSubscriptionAttributesResponse GetSubscriptionAttributes(GetSubscriptionAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var subscription = GetOwnSubscriptionByArn(request.SubscriptionArn, SnsActionName.GetSubscriptionAttributes);

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SubscriptionArn"] = subscription.SubscriptionArn,
            ["TopicArn"] = subscription.TopicArn,
            ["Protocol"] = subscription.Protocol,
            ["Endpoint"] = subscription.EndPoint,
            ["Owner"] = _cloud.CurrentAccountId,
            ["SubscriptionPrincipal"] = $"arn:aws:iam::{_cloud.CurrentAccountId}:root",
            // SNS confirms the subscription of a queue's owner itself, as the subscribing principal. Any other
            // confirmation counts as authenticated only if it asked for AuthenticateOnUnsubscribe, signed or not.
            ["ConfirmationWasAuthenticated"] = subscription.AuthenticateOnUnsubscribe ? "true" : "false",
            ["PendingConfirmation"] = subscription.PendingConfirmation ? "true" : "false",
            [SnsSubscriptionAttributes.RawMessageDelivery] = subscription.Raw ? "true" : "false",
        };

        // A filter policy scope is only reported alongside a policy it applies to.
        if (!string.IsNullOrEmpty(subscription.FilterPolicy))
        {
            attributes[SnsSubscriptionAttributes.FilterPolicy] = subscription.FilterPolicy;
            attributes[SnsSubscriptionAttributes.FilterPolicyScope] = subscription.FilterPolicyScope;
        }
        if (subscription.RedrivePolicy is not null)
        {
            attributes[SnsSubscriptionAttributes.RedrivePolicy] = subscription.RedrivePolicy;
        }
        if (subscription.DeliveryPolicy is not null)
        {
            attributes[SnsSubscriptionAttributes.DeliveryPolicy] = subscription.DeliveryPolicy;
        }
        if (subscription.SubscriptionRoleArn is not null)
        {
            attributes[SnsSubscriptionAttributes.SubscriptionRoleArn] = subscription.SubscriptionRoleArn;
        }
        if (subscription.ReplayPolicy is not null)
        {
            attributes[SnsSubscriptionAttributes.ReplayPolicy] = subscription.ReplayPolicy;
            attributes[SnsSubscriptionAttributes.ReplayStatus] = subscription.ReplayStatus;
        }

        return new GetSubscriptionAttributesResponse
        {
            Attributes = attributes
        }.SetCommonProperties();
    }

    public SetSubscriptionAttributesResponse SetSubscriptionAttributes(SetSubscriptionAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var subscription = GetOwnSubscriptionByArn(request.SubscriptionArn, SnsActionName.SetSubscriptionAttributes);
        if (request.AttributeName is null || !SettableSubscriptionAttributes.Contains(request.AttributeName))
        {
            throw new InternalInvalidParameterException("Invalid parameter: AttributeName");
        }

        // A replay policy set on an existing subscription starts a replay straight away.
        subscription.Topic.UpdateSubscription(subscription, s =>
            ApplySubscriptionAttribute(s.Topic, s, request.AttributeName, request.AttributeValue, atSubscribe: false));

        return new SetSubscriptionAttributesResponse().SetCommonProperties();
    }

    public ListSubscriptionsResponse ListSubscriptions(ListSubscriptionsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require(SnsActionName.ListSubscriptions, AnyResource);

        var (items, nextToken) = ListSubscriptionPage(_resources.Subscriptions.Values, request.NextToken);

        return new ListSubscriptionsResponse
        {
            Subscriptions = items,
            NextToken = nextToken
        }.SetCommonProperties();
    }

    public ListSubscriptionsByTopicResponse ListSubscriptionsByTopic(ListSubscriptionsByTopicRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn, anyAccount: true);
        Authorize(topic, SnsActionName.ListSubscriptionsByTopic);
        var (items, nextToken) = ListSubscriptionPage(
            topic.Subscriptions,
            request.NextToken);

        return new ListSubscriptionsByTopicResponse
        {
            Subscriptions = items,
            NextToken = nextToken
        }.SetCommonProperties();
    }

    public ConfirmSubscriptionResponse ConfirmSubscription(ConfirmSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (Access is not null && request.TopicArn is { Length: > 0 } topicArn)
        {
            Require(SnsActionName.ConfirmSubscription, topicArn, _cloud.TryGetTopicByArn(topicArn, out var confirmed) ? confirmed : null);
        }

        var authenticateOnUnsubscribe = string.Equals(request.AuthenticateOnUnsubscribe, "true", StringComparison.OrdinalIgnoreCase);
        if (authenticateOnUnsubscribe && IsAnonymous)
        {
            throw new AwsServiceException("Request is missing Authentication Token")
            {
                ErrorCode = "MissingAuthenticationToken",
                StatusCode = HttpStatusCode.Forbidden,
            };
        }

        // A token is only good for the topic it was issued for: any other TopicArn, well formed or
        // not, refuses the token rather than the ARN. Whoever has the token may confirm, whichever account they
        // call from, or from none: a SubscribeURL isn't signed, and so says nothing of the region but in its ARN.
        SnsTopicResource? topic = null;
        var subscription = Arn.AccountOf(request.TopicArn) is { } account
                           && _cloud.FindAccount(account)?.TryGetTopicByArn(request.TopicArn, out topic) == true
                           && (IsAnonymous || string.Equals(topic.Region, _resources.Region, StringComparison.Ordinal))
            ? topic.Confirm(request.Token, authenticateOnUnsubscribe)
            : null;
        if (subscription is null)
        {
            throw new InternalInvalidParameterException("Invalid parameter: Token");
        }

        return new ConfirmSubscriptionResponse
        {
            SubscriptionArn = subscription.SubscriptionArn
        }.SetCommonProperties();
    }

    /// <summary>One page of <paramref name="subscriptions"/> as SNS lists them, in a stable order.</summary>
    private static (List<Subscription> Items, string? NextToken) ListSubscriptionPage(IEnumerable<SnsSubscription> subscriptions, string? nextToken)
    {
        var byArn = subscriptions.Where(s => !s.IsForgotten).ToDictionary(s => s.SubscriptionArn, StringComparer.Ordinal);
        var (arns, token) = SnsPagination.Page(byArn.Keys, nextToken);
        var items = arns.Select(arn => byArn[arn]).Select(s => new Subscription
        {
            SubscriptionArn = s.PendingConfirmation ? "PendingConfirmation" : s.DeletedUntil is not null ? "Deleted" : s.SubscriptionArn,
            Owner = s.Owner.CurrentAccountId,
            Protocol = s.Protocol,
            Endpoint = s.EndPoint,
            TopicArn = s.TopicArn,
        }).ToList();
        return (items, token);
    }

    /// <summary>Whether <paramref name="endpoint"/> looks like an email address: one <c>@</c> with something either side.</summary>
    private static bool IsEmailAddress(string? endpoint)
    {
        var at = endpoint?.IndexOf('@', StringComparison.Ordinal) ?? -1;
        return at > 0 && at < endpoint!.Length - 1 && endpoint.IndexOf('@', at + 1) < 0
               && !endpoint.Any(char.IsWhiteSpace);
    }

    /// <summary>
    /// The subscription <paramref name="subscriptionArn"/> names, or SNS's <c>NotFound</c>, for a request to do
    /// <paramref name="action"/> with its attributes. Only the account that owns it may, whatever any policy says:
    /// not even the topic's.
    /// </summary>
    private SnsSubscription GetOwnSubscriptionByArn(string? subscriptionArn, string action)
    {
        SnsArn.EnsureSubscriptionArn(subscriptionArn);
        var subscription = FindSubscription(subscriptionArn!) ?? throw new InternalNotFoundException(SubscriptionDoesNotExist);
        if (!ReferenceEquals(subscription.Owner, _cloud))
        {
            var reason = $"because no resource-based policy allows the SNS:{action} action";
            Access?.Call?.Needs("sns:" + action, subscription.TopicArn);
            Access?.Call?.Refused(reason, enforced: true);
            throw Unauthorized(
                $"User: {Access?.Caller.Arn ?? $"arn:aws:iam::{_cloud.CurrentAccountId}:root"} is not authorized to perform: SNS:{action} on resource: {subscription.TopicArn} {reason}");
        }

        AuthorizeOn(subscription, action);
        return subscription;
    }

    /// <summary>
    /// The subscription <paramref name="subscriptionArn"/> names: the account's own, or any to a topic of an account the
    /// cloud knows. <see langword="null"/> when there is none, or it is <c>Deleted</c>, or in another region unless
    /// <paramref name="anyRegion"/>, as for an <c>UnsubscribeURL</c>, which isn't signed and so says nothing of the region but in its ARN.
    /// </summary>
    private SnsSubscription? FindSubscription(string subscriptionArn, bool anyRegion = false)
    {
        if (!_resources.Subscriptions.TryGetValue(subscriptionArn, out var subscription)
            && _cloud.Accounts is not null
            && (anyRegion || InThisRegion(subscriptionArn)))
        {
            SnsTopicResource? topic = null;
            subscription = _cloud.FindAccount(Arn.AccountOf(subscriptionArn) ?? string.Empty)
                ?.TryGetTopicByArn(subscriptionArn.Substring(0, subscriptionArn.LastIndexOf(':')), out topic) == true
                    ? topic!.Subscriptions.FirstOrDefault(s => string.Equals(s.SubscriptionArn, subscriptionArn, StringComparison.Ordinal))
                    : null;
        }

        return subscription is { DeletedUntil: null } ? subscription : null;
    }

    /// <summary>
    /// Refuses the request unless the caller may do <paramref name="action"/> with <paramref name="subscription"/>: by
    /// its own policies and, in the topic's account, the topic's. Another account's topic has no say, as a topic's
    /// policy can't name these actions.
    /// </summary>
    private void AuthorizeOn(SnsSubscription subscription, string action)
    {
        if (ReferenceEquals(subscription.Topic.Cloud, _cloud))
        {
            Authorize(subscription.Topic, action);
        }
        else
        {
            Require(action, subscription.TopicArn);
        }
    }

    /// <summary>
    /// Whether <paramref name="subscription"/> already has <paramref name="name"/> set to
    /// <paramref name="value"/>, comparing JSON policies as documents rather than as text.
    /// </summary>
    private static bool SubscriptionAttributeMatches(SnsSubscription subscription, string name, string? value)
    {
        value ??= string.Empty;
        return name switch
        {
            SnsSubscriptionAttributes.RawMessageDelivery => bool.TryParse(value, out var raw) && raw == subscription.Raw,
            SnsSubscriptionAttributes.FilterPolicy => JsonEquivalent(subscription.FilterPolicy, value),
            SnsSubscriptionAttributes.FilterPolicyScope => string.Equals(subscription.FilterPolicyScope, value, StringComparison.Ordinal),
            SnsSubscriptionAttributes.RedrivePolicy => JsonEquivalent(subscription.RedrivePolicy ?? string.Empty, value),
            SnsSubscriptionAttributes.DeliveryPolicy => JsonEquivalent(subscription.DeliveryPolicy ?? string.Empty,
                string.IsNullOrWhiteSpace(value) ? value : SnsDeliveryPolicy.NormalizeSubscriptionPolicy(value)),
            SnsSubscriptionAttributes.SubscriptionRoleArn => string.Equals(subscription.SubscriptionRoleArn ?? string.Empty, value, StringComparison.Ordinal),
            SnsSubscriptionAttributes.ReplayPolicy => JsonEquivalent(subscription.ReplayPolicy ?? string.Empty, value),
            _ => false,
        };
    }

    private static bool JsonEquivalent(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b);
        }

        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b));
        }
        catch (JsonException)
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Validates and applies a single subscription attribute. <paramref name="atSubscribe"/> is true
    /// when it came in <c>Subscribe</c>'s attribute map, where SNS reports a bad value as a reason
    /// against <c>Attributes</c>. <paramref name="topic"/> is the subscription's topic, which some
    /// attributes are validated against.
    /// </summary>
    private static void ApplySubscriptionAttribute(SnsTopicResource topic, SnsSubscription subscription, string name, string? value, bool atSubscribe)
    {
        value ??= string.Empty;
        try
        {
            switch (name)
            {
                case SnsSubscriptionAttributes.RawMessageDelivery:
                    if (!bool.TryParse(value, out var isRawMessageDelivery))
                    {
                        throw new InternalInvalidParameterException(
                            $"Invalid parameter: RawMessageDelivery: Invalid value [{value}]. Must be true or false.");
                    }

                    // Refused whatever the value, true or false.
                    if (subscription.Protocol is "email" or "email-json")
                    {
                        throw new InternalInvalidParameterException(
                            $"Invalid parameter: Delivery protocol [{subscription.Protocol}] does not support raw message delivery.");
                    }

                    subscription.Raw = isRawMessageDelivery;
                    break;

                case SnsSubscriptionAttributes.FilterPolicy:
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        SnsFilterPolicy.Validate(value, subscription.FilterPolicyScope);
                    }

                    subscription.FilterPolicy = string.IsNullOrWhiteSpace(value) ? string.Empty : value;
                    break;

                case SnsSubscriptionAttributes.FilterPolicyScope:
                    if (!SnsFilterPolicy.IsValidScope(value))
                    {
                        throw new InternalInvalidParameterException(
                            $"Invalid parameter: FilterPolicyScope: Invalid value [{value}]. Please use either MessageBody or MessageAttributes");
                    }

                    SnsFilterPolicy.Validate(subscription.FilterPolicy, value);
                    subscription.FilterPolicyScope = value;
                    break;

                case SnsSubscriptionAttributes.RedrivePolicy:
                    var deadLetterTargetArn = SnsRedrivePolicy.ParseDeadLetterTargetArn(value);
                    if (topic.IsFifo && subscription.IsSqs
                        && subscription.EndPoint.EndsWith(".fifo", StringComparison.Ordinal)
                        && !deadLetterTargetArn.EndsWith(".fifo", StringComparison.Ordinal))
                    {
                        throw new InternalInvalidParameterException(
                            "Invalid parameter: RedrivePolicy: must use a FIFO queue as DLQ for a FIFO Subscription to a FIFO Topic.");
                    }

                    subscription.DeadLetterTargetArn = deadLetterTargetArn;
                    subscription.RedrivePolicy = value;
                    break;

                case SnsSubscriptionAttributes.DeliveryPolicy:
                    SnsDeliveryPolicy.ValidateSubscriptionPolicy(value);
                    subscription.DeliveryPolicy = string.IsNullOrWhiteSpace(value) ? null : SnsDeliveryPolicy.NormalizeSubscriptionPolicy(value);
                    break;

                case SnsSubscriptionAttributes.SubscriptionRoleArn:
                    subscription.SubscriptionRoleArn = string.IsNullOrEmpty(value) ? null : value;
                    break;

                case SnsSubscriptionAttributes.ReplayPolicy:
                    if (string.IsNullOrEmpty(value))
                    {
                        subscription.ReplayPolicy = null;
                        subscription.ReplayStatus = null;
                        break;
                    }

                    SnsReplayPolicy.Validate(value, topic);
                    subscription.ReplayPolicy = value;
                    subscription.ReplayStatus = SnsReplayPolicy.Pending;
                    break;

                default:
                    throw new InternalInvalidParameterException("Invalid parameter: AttributeName");
            }
        }
        catch (InternalInvalidParameterException ex) when (atSubscribe
            && ex.Message.StartsWith("Invalid parameter: ", StringComparison.Ordinal)
            && !ex.Message.StartsWith("Invalid parameter: Attributes Reason: ", StringComparison.Ordinal)
            && name is SnsSubscriptionAttributes.FilterPolicy or SnsSubscriptionAttributes.ReplayPolicy or SnsSubscriptionAttributes.RawMessageDelivery
                or SnsSubscriptionAttributes.RedrivePolicy)
        {
            throw new InternalInvalidParameterException(
                "Invalid parameter: Attributes Reason: " + ex.Message["Invalid parameter: ".Length..]);
        }
    }

    private static string? NormalizeProtocol(string? protocol)
    {
        foreach (var known in KnownProtocols)
        {
            if (string.Equals(protocol, known, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }
        return protocol;
    }
}

/// <summary>The subscription attribute names SNS defines.</summary>
internal static class SnsSubscriptionAttributes
{
    public const string RawMessageDelivery = "RawMessageDelivery";
    public const string FilterPolicy = "FilterPolicy";
    public const string FilterPolicyScope = "FilterPolicyScope";
    public const string RedrivePolicy = "RedrivePolicy";
    public const string DeliveryPolicy = "DeliveryPolicy";
    public const string SubscriptionRoleArn = "SubscriptionRoleArn";
    public const string ReplayPolicy = "ReplayPolicy";
    public const string ReplayStatus = "ReplayStatus";
}

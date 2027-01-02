#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Diagnostics.CodeAnalysis;
using System.Net;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>
/// The in-memory SNS service. Topic operations are here; subscriptions, publishing, permissions and
/// tags, and the operations this cloud doesn't support are in the other parts of the class.
/// </summary>
internal sealed partial class InternalSnsClient
{
    private readonly InMemoryAwsCloud _cloud;

    /// <summary>The smallest value <c>MaximumMessageSize</c> can be set to: 1 KiB.</summary>
    private const int MinimumMaxMessageSize = 1024;

    /// <summary>The largest value <c>MaximumMessageSize</c> can be set to: 1 MiB.</summary>
    private const int LargestMaxMessageSize = 1048576;

    /// <summary>SNS answers every request for a topic that doesn't exist with this message.</summary>
    internal const string TopicDoesNotExist = "Topic does not exist";

    /// <summary>The resources of the region this client serves: it sees and creates only this region's topics.</summary>
    private readonly AwsRegionResources _resources;

    /// <param name="cloud">The cloud holding the topics.</param>
    /// <param name="region">
    /// The region the request was made in; <see langword="null"/> for the cloud's
    /// <see cref="InMemoryAwsCloud.CurrentRegion"/>.
    /// </param>
    /// <summary>The request's <c>X-Amzn-Trace-Id</c> header, which a publish hands on (see <see cref="SnsTracing"/>).</summary>
    internal string? TraceHeader { get; init; }

    internal InternalSnsClient(InMemoryAwsCloud cloud, string? region = null)
    {
        _cloud = cloud;
        _resources = cloud.Region(region);
    }

    public CreateTopicResponse CreateTopic(CreateTopicRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var attributes = request.Attributes ?? [];
        var fifo = attributes.TryGetValue(SnsTopicAttributes.FifoTopic, out var fifoValue)
                   && string.Equals(fifoValue, "true", StringComparison.OrdinalIgnoreCase);
        if (fifoValue is not null && !fifo && !string.Equals(fifoValue, "false", StringComparison.OrdinalIgnoreCase))
        {
            throw new InternalInvalidParameterException(
                $"Invalid parameter: Attributes Reason: FifoTopic: Invalid value [{fifoValue}]. Must be true or false.");
        }

        if (!SnsTopicAttributes.IsValidTopicName(request.Name, fifo))
        {
            throw new InternalInvalidParameterException("Invalid parameter: Topic Name");
        }

        foreach (var (name, value) in attributes)
        {
            if (!SnsTopicAttributes.IsCreatable(name, value, fifo))
            {
                throw new InternalInvalidParameterException($"Invalid parameter: Attributes Reason: Unknown attribute {name}");
            }

            if (name.Equals(SnsTopicAttributes.MaximumMessageSize, StringComparison.Ordinal))
            {
                // A brand new topic has no subscriptions, so only the value itself needs checking.
                ValidateMaximumMessageSize(value, "Invalid parameter: Attributes Reason: ");
            }
            else if (!name.Equals(SnsTopicAttributes.FifoTopic, StringComparison.Ordinal))
            {
                SnsTopicAttributes.Validate(name, value, current: null, attributesReason: "Attributes Reason: ");
                CheckFeedbackRole(name, value, attributesReason: "Attributes Reason: ");
            }
        }

        SnsTagValidation.ValidateTags(request.Tags, "tags");

        var topicArn = $"arn:aws:sns:{_resources.Region}:{_cloud.CurrentAccountId}:{request.Name}";
        Require(SnsActionName.CreateTopic, topicArn, describe: Tagging(request.Tags));
        if (request.Tags is { Count: > 0 })
        {
            Require(SnsActionName.TagResource, topicArn, describe: Tagging(request.Tags));
        }

        if (attributes.TryGetValue(SnsTopicAttributes.Policy, out var givenPolicy))
        {
            CheckPolicyPrincipals(givenPolicy, topicArn);
        }

        var topic = new SnsTopicResource(_cloud, _resources)
        {
            Name = request.Name,
            Arn = topicArn,
            Fifo = fifo ? new SnsFifoTopicState() : null,
        };
        topic.Attributes[SnsTopicAttributes.DisplayName] = string.Empty;
        topic.Attributes[SnsTopicAttributes.Policy] = SnsTopicAttributes.DefaultPolicy(topicArn, _cloud.CurrentAccountId);
        if (fifo)
        {
            topic.Attributes[SnsTopicAttributes.FifoTopic] = "true";
            topic.Attributes[SnsTopicAttributes.ContentBasedDeduplication] = "false";
        }

        var now = _cloud.TimeProvider.GetUtcNow();
        foreach (var (name, value) in attributes)
        {
            if (!name.Equals(SnsTopicAttributes.FifoTopic, StringComparison.Ordinal))
            {
                topic.SetAttribute(name, value, now);
            }
        }

        BindPolicyPrincipals(topic);
        foreach (var tag in request.Tags ?? [])
        {
            topic.Tags[tag.Key] = tag.Value;
        }

        var existing = _resources.Topics.GetOrAdd(request.Name, topic);
        if (!ReferenceEquals(existing, topic))
        {
            // CreateTopic on an existing name hands back that topic, as long as the request asks for
            // nothing it doesn't already have.
            EnsureMatchesExistingTopic(existing, request);
        }

        return new CreateTopicResponse
        {
            TopicArn = topicArn
        }.SetCommonProperties();
    }

    /// <summary>
    /// SNS returns an existing topic from <c>CreateTopic</c> only when every attribute and tag the
    /// request names already has the requested value; leaving them out is no difference.
    /// </summary>
    private static void EnsureMatchesExistingTopic(SnsTopicResource existing, CreateTopicRequest request)
    {
        lock (existing.SubscriptionGate)
        {
            foreach (var (name, value) in request.Attributes ?? [])
            {
                var current = existing.Attributes.TryGetValue(name, out var stored) ? stored : null;
                var same = name switch
                {
                    SnsTopicAttributes.FifoTopic => string.Equals(value, existing.IsFifo ? "true" : "false", StringComparison.OrdinalIgnoreCase),
                    SnsTopicAttributes.Policy => current is not null && ResourcePolicy.AreEquivalent(ResourcePolicyKind.Topic, current, value),
                    _ => string.Equals(current ?? string.Empty, value ?? string.Empty, StringComparison.Ordinal),
                };
                if (!same)
                {
                    throw new InternalInvalidParameterException(
                        "Invalid parameter: Attributes Reason: Topic already exists with different attributes");
                }
            }

            // Every requested tag must already be on the topic with that value: fewer tags than
            // the topic has is no difference, but a tag it lacks or another value is.
            if (request.Tags is { Count: > 0 } tags
                && tags.Any(t => !existing.Tags.TryGetValue(t.Key, out var v) || !string.Equals(v, t.Value, StringComparison.Ordinal)))
            {
                throw new InternalInvalidParameterException(
                    "Invalid parameter: Tags Reason: Topic already exists with different tags");
            }
        }
    }

    public DeleteTopicResponse DeleteTopic(DeleteTopicRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Deleting a topic that doesn't exist succeeds, as on AWS. Its subscriptions go with it.
        var topicName = SnsArn.TopicName(request.TopicArn);
        if (TryGetTopic(topicName, request.TopicArn, out var existing))
        {
            Authorize(existing, SnsActionName.DeleteTopic);

            // A topic keeping an archive can't be deleted until its ArchivePolicy is cleared.
            lock (existing.SubscriptionGate)
            {
                if (existing.Attributes.ContainsKey(SnsTopicAttributes.ArchivePolicy))
                {
                    throw new AwsServiceException(
                        "Invalid state: Cannot delete a topic with an active ArchivePolicy. Remove the ArchivePolicy first.")
                    {
                        ErrorCode = "InvalidState",
                    };
                }
            }

            if (_resources.Topics.TryRemove(topicName, out var topic))
            {
                topic.Delete();
            }
        }

        return new DeleteTopicResponse().SetCommonProperties();
    }

    public GetTopicAttributesResponse GetTopicAttributes(GetTopicAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn);
        Authorize(topic, SnsActionName.GetTopicAttributes);

        Dictionary<string, string> attributes;
        lock (topic.SubscriptionGate)
        {
            // A copy, so the caller can't change the topic through the response.
            attributes = new Dictionary<string, string>(topic.Attributes, StringComparer.Ordinal);
        }

        var subscriptions = topic.Subscriptions;
        if (attributes.TryGetValue(SnsTopicAttributes.Policy, out var policy))
        {
            attributes[SnsTopicAttributes.Policy] = _cloud.Iam.Principals.Shown(policy);
        }

        attributes["TopicArn"] = topic.Arn;
        attributes["Owner"] = _cloud.CurrentAccountId;
        attributes["SubscriptionsConfirmed"] = subscriptions.Count(s => s is { PendingConfirmation: false, DeletedUntil: null }).ToString(CultureInfo.InvariantCulture);
        attributes["SubscriptionsPending"] = subscriptions.Count(s => s.PendingConfirmation).ToString(CultureInfo.InvariantCulture);
        attributes["SubscriptionsDeleted"] = topic.SubscriptionsDeleted.ToString(CultureInfo.InvariantCulture);
        attributes[SnsTopicAttributes.EffectiveDeliveryPolicy] = SnsTopicAttributes.EffectiveDeliveryPolicyFor(
            attributes.TryGetValue(SnsTopicAttributes.DeliveryPolicy, out var deliveryPolicy) ? deliveryPolicy : null);

        return new GetTopicAttributesResponse
        {
            Attributes = attributes
        }.SetCommonProperties();
    }

    public ListTopicsResponse ListTopics(ListTopicsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require(SnsActionName.ListTopics, AnyResource);

        var (items, nextToken) = SnsPagination.Page(
            _resources.Topics.Values.Select(t => t.Arn),
            request.NextToken);

        return new ListTopicsResponse
        {
            Topics = items.Select(arn => new Topic { TopicArn = arn }).ToList(),
            NextToken = nextToken
        }.SetCommonProperties();
    }

    public SetTopicAttributesResponse SetTopicAttributes(SetTopicAttributesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn);
        Authorize(topic, SnsActionName.SetTopicAttributes);
        var name = request.AttributeName;
        if (topic.IsFifo && string.Equals(name, SnsTopicAttributes.FifoTopic, StringComparison.Ordinal)
            && !string.Equals(request.AttributeValue, "true", StringComparison.Ordinal))
        {
            // A standard topic doesn't know the attribute at all; a FIFO topic can't stop being one.
            throw new InternalInvalidParameterException("Invalid parameter: FifoTopic: Modifying topic type is not supported");
        }

        if (name is null || !SnsTopicAttributes.IsSettable(name, topic.IsFifo))
        {
            throw new InternalInvalidParameterException("Invalid parameter: AttributeName");
        }

        // Checking the subscriptions and raising the limit have to happen together, or a subscription
        // the new limit forbids can slip in between the two.
        lock (topic.SubscriptionGate)
        {
            if (name.Equals(SnsTopicAttributes.MaximumMessageSize, StringComparison.Ordinal))
            {
                if (ValidateMaximumMessageSize(request.AttributeValue) > SnsTopicResource.DefaultMaximumMessageSize)
                {
                    topic.EnsureSubscriptionsSupportLargeMessages();
                }
            }
            else
            {
                SnsTopicAttributes.Validate(name, request.AttributeValue,
                    topic.Attributes.TryGetValue(name, out var current) ? current : null);
            }

            CheckFeedbackRole(name, request.AttributeValue);
            if (name.Equals(SnsTopicAttributes.Policy, StringComparison.Ordinal))
            {
                CheckPolicyPrincipals(request.AttributeValue, topic.Arn);
            }

            topic.SetAttribute(name, request.AttributeValue, _cloud.TimeProvider.GetUtcNow());
            if (name.Equals(SnsTopicAttributes.Policy, StringComparison.Ordinal))
            {
                BindPolicyPrincipals(topic);
            }
        }

        return new SetTopicAttributesResponse().SetCommonProperties();
    }

    // Helper methods

    /// <summary>Refuses a topic <c>Policy</c> naming a user or role that the cloud's IAM doesn't have.</summary>
    private void CheckPolicyPrincipals(string? policy, string topicArn)
    {
        if (!string.IsNullOrEmpty(policy) && _cloud.Iam.Principals.RefusesMissing(policy!, topicArn))
        {
            throw new InternalInvalidParameterException("Invalid parameter: Policy Error: PrincipalNotFound");
        }
    }

    /// <summary>Has a policy just put on the topic name those who hold its principals' ARNs now.</summary>
    private void BindPolicyPrincipals(SnsTopicResource topic) =>
        _cloud.Iam.Principals.Bind(topic.Attributes.GetValueOrDefault(SnsTopicAttributes.Policy));

    /// <summary>
    /// Whether an ARN names this client's region. A topic in another region is not found here,
    /// even when this region has one of the same name.
    /// </summary>
    private bool InThisRegion(string? arn) =>
        Arn.RegionOf(arn) is not { } region || string.Equals(region, _resources.Region, StringComparison.Ordinal);

    /// <summary>
    /// The topic <paramref name="topicArn"/> names, or SNS's <c>NotFound</c> when there is none. An ARN
    /// that can't name a topic is refused with <c>InvalidParameter</c> instead.
    /// </summary>
    /// <param name="topicArn">The ARN.</param>
    /// <param name="parameter">The parameter it was given in, which a refusal names.</param>
    /// <param name="anyAccount">Whether the topic may be another account's (<see cref="ReachesOtherAccounts"/>), whose policy <see cref="Authorize"/> then holds the caller to.</param>
    private SnsTopicResource GetTopicByArn(string? topicArn, string parameter = "TopicArn", bool anyAccount = false)
    {
        var parts = SnsArn.Parse(topicArn, parameter);
        if (parts[2] != "sns" || !InThisRegion(topicArn))
        {
            // A regional endpoint refuses another service's or region's ARN outright, whether or not it exists.
            throw new InternalInvalidParameterException($"Invalid parameter: {parameter}");
        }

        // A subscription's ARN is its topic's and an id: seven elements.
        var topicName = parts[5];
        if (parameter == "TargetArn")
        {
            // A TargetArn may also name a platform endpoint, so its last element need not be a topic name.
            if (parts.Length > 6)
            {
                throw new InternalInvalidParameterException($"Invalid parameter: TargetArn Reason: {topicArn} is not valid to publish to");
            }
        }
        else if (parts.Length > 6
                 || !SnsTopicAttributes.IsValidTopicName(topicName, fifo: topicName.EndsWith(".fifo", StringComparison.Ordinal)))
        {
            throw new InternalInvalidParameterException("Invalid parameter: Topic Name");
        }

        // RefuseOtherAccounts has refused an account the cloud doesn't know.
        return TryGetTopic(topicName, topicArn, out var topic)
            || (anyAccount && _cloud.FindAccount(parts[4])?.TryGetTopicByArn(topicArn, out topic) == true)
            ? topic
            : throw new InternalNotFoundException(TopicDoesNotExist);
    }

    /// <summary>
    /// This region's topic called <paramref name="name"/>, if <paramref name="topicArn"/> is exactly its ARN: one that
    /// differs in its region or account names another topic.
    /// </summary>
    private bool TryGetTopic(string name, string? topicArn, [NotNullWhen(true)] out SnsTopicResource? topic) =>
        _resources.Topics.TryGetValue(name, out topic) && string.Equals(topic.Arn, topicArn, StringComparison.Ordinal);

    /// <summary>
    /// Refuses a request that addresses a resource of an account other than the cloud's, as SNS does before it
    /// looks at the request any further: whatever the operation, and whether or not there is such a resource. A publish,
    /// and the subscription operations, may address one of an account served beside the cloud's (<see cref="InMemoryAwsCloud.FindAccount"/>).
    /// </summary>
    /// <remarks>
    /// An ARN of another region is left to the operation, which refuses the parameter, as is one that names no
    /// account at all, which is no topic's.
    /// </remarks>
    /// <param name="action">The request's operation.</param>
    /// <param name="parameters">The request's parameters, by their names on the wire.</param>
    internal void RefuseOtherAccounts(string action, Dictionary<string, string> parameters)
    {
        foreach (var name in SnsArn.Parameters)
        {
            if (parameters.TryGetValue(name, out var value)
                && Arn.TryParse(value, out var arn)
                && arn.Account.Length > 0
                && !string.Equals(arn.Account, _cloud.CurrentAccountId, StringComparison.Ordinal)
                && string.Equals(arn.Region, _resources.Region, StringComparison.Ordinal)
                && !(ReachesOtherAccounts(action) && _cloud.FindAccount(arn.Account) is not null))
            {
                throw new AwsServiceException("No account found for the given parameters")
                {
                    ErrorCode = "InvalidClientTokenId",
                    StatusCode = HttpStatusCode.Forbidden,
                };
            }
        }
    }

    /// <summary>Whether an operation can act on another account's topic. SNS lets others too, which the cloud doesn't emulate.</summary>
    private static bool ReachesOtherAccounts(string action) => action
        is SnsActionName.Publish or SnsActionName.PublishBatch
        or SnsActionName.Subscribe or SnsActionName.ConfirmSubscription or SnsActionName.Unsubscribe
        or SnsActionName.GetSubscriptionAttributes or SnsActionName.SetSubscriptionAttributes
        or SnsActionName.ListSubscriptionsByTopic;

    /// <summary>
    /// Checks a <c>MaximumMessageSize</c> attribute value is an integer within the range AWS accepts
    /// (1 KiB to 1 MiB), returning the parsed value. CreateTopic reports the failure through its
    /// attribute map, hence the caller-supplied prefix.
    /// </summary>
    private static int ValidateMaximumMessageSize(string? value, string errorPrefix = "Invalid parameter: ")
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)
            || size < MinimumMaxMessageSize
            || size > LargestMaxMessageSize)
        {
            throw new InternalInvalidParameterException(
                $"{errorPrefix}{SnsTopicAttributes.MaximumMessageSize}: {value} is not an integer between " +
                $"{MinimumMaxMessageSize} and {LargestMaxMessageSize} bytes");
        }

        return size;
    }
}

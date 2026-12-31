#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable reference warnings - internal POCOs use nullable properties but values are set at runtime

using System.Text.Json.Nodes;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>Topic permissions and tags.</summary>
internal sealed partial class InternalSnsClient
{
    /// <summary>SNS answers a tag request for a resource that doesn't exist with this message.</summary>
    private const string ResourceDoesNotExist = "Resource does not exist";

    /// <summary>The actions <c>AddPermission</c> can grant on a topic, as SNS names them.</summary>
    private static readonly HashSet<string> TopicPolicyActions = new(StringComparer.Ordinal)
    {
        "AddPermission", "DeleteTopic", "GetTopicAttributes", "ListSubscriptionsByTopic", "Publish",
        "Receive", "RemovePermission", "SetTopicAttributes", "Subscribe",
    };

    public AddPermissionResponse AddPermission(AddPermissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn);
        Authorize(topic, SnsActionName.AddPermission);
        ValidatePermission(request);

        lock (topic.SubscriptionGate)
        {
            var policy = ResourcePolicy.ParseOrEmpty(ResourcePolicyKind.Topic, topic.Attributes.GetValueOrDefault(SnsTopicAttributes.Policy), topic.Arn);
            if (policy.HasStatement(request.Label))
            {
                throw new InternalInvalidParameterException("Invalid parameter: Statement already exists");
            }

            // SNS writes the principals and actions as lists, even when there is one of each.
            var principals = new JsonArray();
            foreach (var accountId in request.AWSAccountId ?? [])
            {
                principals.Add((JsonNode?)$"arn:aws:iam::{accountId}:root");
            }

            var actions = new JsonArray();
            foreach (var action in request.ActionName ?? [])
            {
                actions.Add((JsonNode?)$"SNS:{action}");
            }

            EditPolicy(topic, policy.WithStatement(new JsonObject
            {
                ["Sid"] = request.Label,
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principals },
                ["Action"] = actions,
                ["Resource"] = topic.Arn
            }));
        }

        _cloud.RecordOperation(AwsServiceName.Sns, SnsActionName.AddPermission, topic.Arn);
        return new AddPermissionResponse().SetCommonProperties();
    }

    /// <summary>
    /// Refuses an <c>AddPermission</c> grant SNS would not add to the policy: an account id that is
    /// not twelve digits, or an action that is not one of <see cref="TopicPolicyActions"/>.
    /// </summary>
    private static void ValidatePermission(AddPermissionRequest request)
    {
        if (request.AWSAccountId?.Exists(account => !AwsAccountId.IsValid(account)) == true)
        {
            throw new InternalInvalidParameterException("Invalid parameter: A provided account ID is not valid");
        }

        if (request.ActionName?.Exists(action => !TopicPolicyActions.Contains(action)) == true)
        {
            throw new InternalInvalidParameterException("Invalid parameter: Policy statement action out of service scope!");
        }
    }

    public RemovePermissionResponse RemovePermission(RemovePermissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTopicByArn(request.TopicArn);
        Authorize(topic, SnsActionName.RemovePermission);

        lock (topic.SubscriptionGate)
        {
            // Removing a label the policy doesn't have succeeds and changes nothing, as on AWS. A
            // policy left with no statements keeps an empty list.
            if (ResourcePolicy.Parse(ResourcePolicyKind.Topic, topic.Attributes.GetValueOrDefault(SnsTopicAttributes.Policy)) is { } policy
                && policy.HasStatement(request.Label))
            {
                EditPolicy(topic, policy.WithoutStatement(request.Label));
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, SnsActionName.RemovePermission, topic.Arn);
        return new RemovePermissionResponse().SetCommonProperties();
    }

    public ListTagsForResourceResponse ListTagsForResource(ListTagsForResourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTaggableTopic(request.ResourceArn);
        Authorize(topic, SnsActionName.ListTagsForResource);
        List<Tag> tags;
        lock (topic.SubscriptionGate)
        {
            tags = topic.Tags.Select(t => new Tag { Key = t.Key, Value = t.Value }).ToList();
        }

        _cloud.RecordOperation(AwsServiceName.Sns, SnsActionName.ListTagsForResource, request.ResourceArn);
        return new ListTagsForResourceResponse
        {
            Tags = tags
        }.SetCommonProperties();
    }

    public TagResourceResponse TagResource(TagResourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTaggableTopic(request.ResourceArn);
        Authorize(topic, SnsActionName.TagResource, describe: Tagging(request.Tags));
        SnsTagValidation.ValidateTags(request.Tags, "tags");

        lock (topic.SubscriptionGate)
        {
            var newKeys = (request.Tags ?? []).Select(t => t.Key).Where(k => !topic.Tags.ContainsKey(k)).Distinct(StringComparer.Ordinal).Count();
            SnsTagValidation.EnsureWithinLimit(topic.Tags.Count + newKeys);
            foreach (var tag in request.Tags ?? [])
            {
                topic.Tags[tag.Key] = tag.Value ?? string.Empty;
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, SnsActionName.TagResource, request.ResourceArn);
        return new TagResourceResponse().SetCommonProperties();
    }

    public UntagResourceResponse UntagResource(UntagResourceRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var topic = GetTaggableTopic(request.ResourceArn);
        Authorize(topic, SnsActionName.UntagResource, describe: context => context.Set("aws:TagKeys", request.TagKeys ?? []));
        lock (topic.SubscriptionGate)
        {
            foreach (var tagKey in request.TagKeys ?? [])
            {
                topic.Tags.Remove(tagKey);
            }
        }

        _cloud.RecordOperation(AwsServiceName.Sns, SnsActionName.UntagResource, request.ResourceArn);
        return new UntagResourceResponse().SetCommonProperties();
    }

    /// <summary>Stores a policy a permission was added to or removed from, whose principals stay whom they were.</summary>
    private void EditPolicy(SnsTopicResource topic, ResourcePolicy edited)
    {
        var previous = topic.Attributes.GetValueOrDefault(SnsTopicAttributes.Policy);
        var stored = edited.ToJson();
        topic.Attributes[SnsTopicAttributes.Policy] = stored;
        _cloud.Iam.Principals.Rebind(previous, stored);
    }

    /// <summary>The topic a tag request names, or SNS's <c>ResourceNotFound</c>.</summary>
    private SnsTopicResource GetTaggableTopic(string? resourceArn)
    {
        var parts = SnsArn.Parse(resourceArn, "ResourceArn");
        if (parts.Length > 6)
        {
            // A subscription ARN (its topic's ARN and an id) names no taggable resource.
            throw new InternalInvalidParameterException("Invalid parameter: The given ARN is not supported by tagging operations");
        }

        var name = parts[5];
        return InThisRegion(resourceArn) && _resources.Topics.TryGetValue(name, out var topic)
            ? topic
            : throw new AwsServiceException(ResourceDoesNotExist) { ErrorCode = "ResourceNotFound", StatusCode = System.Net.HttpStatusCode.NotFound };
    }
}

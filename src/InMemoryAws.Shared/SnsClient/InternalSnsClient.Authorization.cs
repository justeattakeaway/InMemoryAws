using System.Net;
using InMemoryAws.Iam;
using InMemoryAws.Sns.Model;

namespace InMemoryAws;

/// <summary>Topic policies, enforced for callers.</summary>
internal sealed partial class InternalSnsClient
{
    /// <summary>What the request's caller may do; <see langword="null"/> when it is the account's root user (unless the cloud tracks usage), or made no HTTP request.</summary>
    internal CallerAccess? Access { get; init; }

    /// <summary>
    /// Whether the request isn't signed, as one to a URL from an SNS message isn't, so that nobody in particular makes
    /// it. Only a host of several accounts tells: in a cloud on its own, such a request is the root user's.
    /// </summary>
    private bool IsAnonymous => _cloud.Accounts is not null && Access is { IsAnonymous: true };

    /// <summary>
    /// Refuses the request with SNS's <c>AuthorizationError</c> when the topic's policy explicitly
    /// denies <paramref name="action"/> (named as IAM names it, e.g. <c>Publish</c> for PublishBatch too)
    /// to the caller.
    /// </summary>
    /// <remarks>
    /// As for queue and event bus policies (<see cref="ResourcePolicy"/>), only explicit Deny
    /// statements are enforced: the default policy, or one that only allows, serves every caller as
    /// before. The library does not see who sends an SNS request, so every request acts for the
    /// cloud's account (its root user). <paramref name="serviceKeys"/> are the action's own condition
    /// keys (<c>sns:Protocol</c> and <c>sns:Endpoint</c> for Subscribe); a statement conditioned on
    /// any other <c>sns:</c> key is skipped. A caller the cloud's IAM knows is held to its own policies as well
    /// (<see cref="Require"/>), and every caller to the policy of another account's topic, which must allow it.
    /// </remarks>
    private void Authorize(SnsTopicResource topic, string action, IReadOnlyDictionary<string, string?>? serviceKeys = null, Action<IamRequestContext>? describe = null)
    {
        if (Access is not null)
        {
            Require(action, topic.Arn, topic, context =>
            {
                foreach (var key in serviceKeys ?? new Dictionary<string, string?>())
                {
                    context.Set(key.Key, key.Value);
                }

                describe?.Invoke(context);
            });
            if (!Access.IsRoot || !ReferenceEquals(topic.Cloud, _cloud))
            {
                return;
            }
        }

        var policy = topic.GetParsedPolicy();
        if (policy is null || !policy.HasExplicitDeny)
        {
            return;
        }

        var callerArn = $"arn:aws:iam::{_cloud.CurrentAccountId}:root";
        var request = new ResourcePolicy.RequestContext(action, topic.Arn, _cloud.CurrentAccountId, callerArn, SourceIp: null)
        {
            ServiceKeys = serviceKeys
        };

        if (policy.DeniesExplicitly(request))
        {
            throw Unauthorized(
                $"User: {callerArn} is not authorized to perform: SNS:{action} on resource: {topic.Arn} " +
                "with an explicit deny in a resource-based policy");
        }
    }

    /// <summary>
    /// Refuses the request unless the policies of a caller the cloud's IAM knows, and that of the
    /// <paramref name="topic"/> it acts on, if any, let it do <paramref name="action"/>.
    /// </summary>
    private void Require(string action, string resource, SnsTopicResource? topic = null, Action<IamRequestContext>? describe = null)
    {
        if (Access is not { } access)
        {
            return;
        }

        string? policy = null;
        Dictionary<string, string> tags = [];
        if (topic is not null)
        {
            lock (topic.SubscriptionGate)
            {
                policy = topic.Attributes.GetValueOrDefault(SnsTopicAttributes.Policy);
                tags = new Dictionary<string, string>(topic.Tags, StringComparer.Ordinal);
            }
        }

        var name = "SNS:" + action;
        if (access.Refusal("sns:" + action, resource, policy, context =>
            {
                // The subscription operations act on another account's topic without asking its policy.
                if (Arn.AccountOf(resource) is { } account && account != _cloud.CurrentAccountId)
                {
                    context.Set("aws:ResourceAccount", account);
                }

                context.SetResourceTags(tags);
                describe?.Invoke(context);
            }, name, topic?.Cloud) is { } refusal)
        {
            throw Unauthorized(access.Denied(name, resource, refusal));
        }
    }

    /// <summary>
    /// Refuses a <c>...FeedbackRoleArn</c> that names no role of the cloud's account, or one the caller may not pass to SNS.
    /// </summary>
    private void CheckFeedbackRole(string name, string? value, string attributesReason = "")
    {
        if (string.IsNullOrEmpty(value) || !SnsTopicAttributes.IsFeedbackRole(name))
        {
            return;
        }

        if (value!.Split(':') is not ["arn", _, "iam", "", var account, var role]
            || !AwsAccountId.IsValid(account)
            || !role.StartsWith("role/", StringComparison.Ordinal)
            || role.Length == "role/".Length)
        {
            throw new InternalInvalidParameterException($"Invalid parameter: {attributesReason}{name}: {value} is not a valid role to allow SNS to write to Cloudwatch Logs");
        }

        if (account != _cloud.CurrentAccountId)
        {
            throw Unauthorized("Cross-account pass role is not allowed.");
        }

        const string passRole = "iam:PassRole";
        if (Access?.Refusal(passRole, value, describe: context => context.Set("iam:PassedToService", SqsServiceDelivery.SnsPrincipal)) is { } refusal)
        {
            throw Unauthorized(Access.Denied(passRole, value, refusal));
        }
    }

    /// <summary>The resource of an action that names none, which is everything SNS has in the region.</summary>
    private string AnyResource => $"arn:aws:sns:{_resources.Region}:{_cloud.CurrentAccountId}:*";

    /// <summary>The tags of a request, as condition keys.</summary>
    private static Action<IamRequestContext> Tagging(IEnumerable<Tag>? tags) => context =>
        context.SetRequestTags((tags ?? []).Select(tag => new KeyValuePair<string, string>(tag.Key!, tag.Value ?? string.Empty)));

    private static AwsServiceException Unauthorized(string message) => new(message)
    {
        ErrorCode = "AuthorizationError",
        StatusCode = HttpStatusCode.Forbidden,
    };
}

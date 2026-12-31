using System.Text.Json;
using InMemoryAws.EventBridge.Model;
using InMemoryAws.Iam;

namespace InMemoryAws;

// What callers the cloud's IAM knows may do: their own policies, and the policy of the bus they put events on.
internal sealed partial class InternalEventBridgeClient
{
    private const string PassRoleAction = "iam:PassRole";

    /// <summary>
    /// Refuses the request unless the policies of a caller the cloud's IAM knows, and the bus's
    /// <paramref name="policy"/>, if any, let it do <paramref name="action"/>.
    /// </summary>
    private void Require(string action, string resource, string? policy = null, Action<IamRequestContext>? describe = null)
    {
        if (Access is not { } access)
        {
            return;
        }

        var name = "events:" + action;
        if (access.Refusal(name, resource, policy, context =>
            {
                context.SetResourceTags(TagPairs(TagsOf(resource)));
                describe?.Invoke(context);
            }) is { } refusal)
        {
            throw AccessDenied(access.Denied(name, resource, refusal));
        }
    }

    /// <summary>Authorizes an action on the event bus a request names, whether or not there is one.</summary>
    private void RequireOnBus(string action, string? nameOrArn, IEnumerable<Tag>? tags = null)
    {
        if (Access is null)
        {
            return;
        }

        var name = ExtractBusName(nameOrArn);
        Require(action, EventBusArn(name), PolicyOf(name), context => context.SetRequestTags(TagPairs(tags)));
    }

    /// <summary>Authorizes an action on the rule a request names, whether or not there is one.</summary>
    private void RequireOnRule(string action, string? busNameOrArn, string? ruleName, Action<IamRequestContext>? describe = null)
    {
        if (Access is not null)
        {
            Require(action, RuleArn(ExtractBusName(busNameOrArn), ruleName ?? ""), describe: describe);
        }
    }

    /// <summary>
    /// PutRule on the rule, with what its pattern asks for as condition keys (absent when the pattern doesn't
    /// say), and on the role it passes to EventBridge.
    /// </summary>
    private void AuthorizePutRule(PutRuleRequest request)
    {
        if (Access is null)
        {
            return;
        }

        RequireOnRule("PutRule", request.EventBusName, request.Name, context =>
        {
            context.SetRequestTags(TagPairs(request.Tags));
            DescribePattern(context, request.EventPattern);
        });
        RequirePassRole(request.RoleArn);
    }

    /// <summary>PutTargets on the rule, with the ARNs of its targets as a condition key, and on each role it passes to EventBridge.</summary>
    private void AuthorizePutTargets(PutTargetsRequest request)
    {
        if (Access is null)
        {
            return;
        }

        var targets = request.Targets ?? [];
        RequireOnRule("PutTargets", request.EventBusName, request.Rule, context =>
            context.Set("events:TargetArn", targets.Where(target => target.Arn is not null).Select(target => target.Arn!)));
        foreach (var role in targets.Select(target => target.RoleArn).Distinct(StringComparer.Ordinal))
        {
            RequirePassRole(role);
        }
    }

    /// <summary>
    /// PutEvents on the bus of each entry, with what the entry holds as condition keys: a bus that refuses one
    /// refuses the request.
    /// </summary>
    private void RequirePutEvents(List<PutEventsRequestEntry> entries)
    {
        foreach (var entry in entries)
        {
            var name = ExtractBusName(entry.EventBusName);
            var arn = entry.EventBusName is { } given && given.StartsWith("arn:", StringComparison.Ordinal) ? given : EventBusArn(name);
            Require("PutEvents", arn, arn == EventBusArn(name) ? PolicyOf(name) : null, context => context
                .Set("events:source", entry.Source)
                .Set("events:detail-type", entry.DetailType));
        }
    }

    /// <summary>A request that gives EventBridge a role to act as needs the caller to be allowed to pass that role.</summary>
    private void RequirePassRole(string? roleArn)
    {
        if (Access is not { } access || string.IsNullOrEmpty(roleArn))
        {
            return;
        }

        if (access.Refusal(PassRoleAction, roleArn!, describe: context => context.Set("iam:PassedToService", SqsServiceDelivery.EventsPrincipal)) is { } refusal)
        {
            throw AccessDenied(access.Denied(PassRoleAction, roleArn!, refusal));
        }
    }

    /// <summary>The condition keys an event pattern gives: the exact values it lists for the fields IAM can test.</summary>
    private static void DescribePattern(IamRequestContext context, string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(pattern!);
            foreach (var (key, path) in PatternKeys)
            {
                var element = document.RootElement;
                if (path.All(name => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out element))
                    && element.ValueKind == JsonValueKind.Array)
                {
                    context.Set(key, element.EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!));
                }
            }
        }
        catch (JsonException)
        {
            // PutRule refuses the pattern itself.
        }
    }

    private static readonly (string Key, string[] Path)[] PatternKeys =
    [
        ("events:source", ["source"]),
        ("events:detail-type", ["detail-type"]),
        ("events:detail.userIdentity.principalId", ["detail", "userIdentity", "principalId"]),
        ("events:detail.service", ["detail", "service"]),
        ("events:detail.eventTypeCode", ["detail", "eventTypeCode"]),
    ];

    private string? PolicyOf(string busName) => _resources.EventBuses.TryGetValue(busName, out var bus) ? bus.Policy : null;

    /// <summary>The tags of the bus or rule an ARN names; none when there is no such resource.</summary>
    private List<Tag>? TagsOf(string arn)
    {
        const string busPrefix = "event-bus/";
        const string rulePrefix = "rule/";
        if (!Arn.TryParse(arn, out var parsed))
        {
            return null;
        }

        if (parsed.Resource.StartsWith(busPrefix, StringComparison.Ordinal))
        {
            return _resources.EventBuses.TryGetValue(parsed.Resource[busPrefix.Length..], out var bus) ? bus.Tags.ToList() : null;
        }

        if (!parsed.Resource.StartsWith(rulePrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var path = parsed.Resource[rulePrefix.Length..];
        var slash = path.LastIndexOf('/');
        return _resources.EventBuses.TryGetValue(slash < 0 ? DefaultBusName : path[..slash], out var owner)
            && owner.Rules.TryGetValue(path[(slash + 1)..], out var rule)
                ? rule.Tags.ToList()
                : null;
    }

    private static IEnumerable<KeyValuePair<string, string>> TagPairs(IEnumerable<Tag>? tags) =>
        (tags ?? []).Select(tag => new KeyValuePair<string, string>(tag.Key ?? "", tag.Value ?? ""));

    private string EventsArn(string resource) => $"arn:aws:events:{_resources.Region}:{_cloud.CurrentAccountId}:{resource}";

    private string ConnectionArn(string? name) => EventsArn("connection/" + name);

    private string ApiDestinationArn(string? name) => EventsArn("api-destination/" + name);

    private static AwsServiceException AccessDenied(string message) => new(message)
    {
        ErrorCode = "AccessDeniedException",
    };
}

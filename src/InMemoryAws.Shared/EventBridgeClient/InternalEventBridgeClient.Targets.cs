#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.EventBridge.Model;

namespace InMemoryAws;

// Targets: PutTargets, RemoveTargets, ListTargetsByRule and ListRuleNamesByTarget.
internal sealed partial class InternalEventBridgeClient
{
    public PutTargetsResponse PutTargets(PutTargetsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        AuthorizePutTargets(request);

        // Every refusal is for the whole request (none is a FailedEntries row), and leaves the rule as it was.
        var targets = request.Targets ?? [];
        EventBridgeTargetValidation.Validate(targets);
        var rule = GetRule(request.EventBusName, request.Rule);
        ThrowIfManagedRule(rule);
        EventBridgeTargetInput.Validate(targets);

        // EventBridge stores a Redshift Data target's omitted WithEvent as false.
        foreach (var target in targets)
        {
            if (target.RedshiftDataParameters is { WithEvent: null } redshift)
            {
                redshift.WithEvent = false;
            }
        }

        rule.PutTargets(targets);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "PutTargets", rule.Arn);
        return new PutTargetsResponse
        {
            FailedEntryCount = 0,
            FailedEntries = []
        }.SetCommonProperties();
    }

    public RemoveTargetsResponse RemoveTargets(RemoveTargetsRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("RemoveTargets", request.EventBusName, request.Rule);

        // Ids the rule does not hold are ignored, not reported as failed entries.
        var rule = GetRule(request.EventBusName, request.Rule);
        ThrowIfManagedRule(rule, request.Force);
        rule.RemoveTargets(request.Ids ?? []);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "RemoveTargets", rule.Arn);
        return new RemoveTargetsResponse
        {
            FailedEntryCount = 0,
            FailedEntries = []
        }.SetCommonProperties();
    }

    public ListTargetsByRuleResponse ListTargetsByRule(ListTargetsByRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("ListTargetsByRule", request.EventBusName, request.Rule);

        var rule = GetRule(request.EventBusName, request.Rule);
        var targets = EventBridgePage.Take(rule.Targets, request.Limit, request.NextToken, out var nextToken);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "ListTargetsByRule", rule.Arn);
        return new ListTargetsByRuleResponse { Targets = targets, NextToken = nextToken }.SetCommonProperties();
    }

    public ListRuleNamesByTargetResponse ListRuleNamesByTarget(ListRuleNamesByTargetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListRuleNamesByTarget", EventsArn("rule/*"));

        var eventBus = ResolveBus(request.EventBusName);
        var matching = eventBus.Rules.Values
            .Where(r => r.Targets.Any(t => string.Equals(t.Arn, request.TargetArn, StringComparison.Ordinal)))
            .Select(r => r.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var names = EventBridgePage.Take(matching, request.Limit, request.NextToken, out var nextToken);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "ListRuleNamesByTarget");
        return new ListRuleNamesByTargetResponse { RuleNames = names, NextToken = nextToken }.SetCommonProperties();
    }
}

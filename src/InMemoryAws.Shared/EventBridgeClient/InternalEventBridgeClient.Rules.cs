#pragma warning disable CS8600, CS8601, CS8602, CS8604 // Nullable warnings - internal POCOs use nullable properties but values are set at runtime

using InMemoryAws.EventBridge.Model;
using InMemoryAws.Iam;

namespace InMemoryAws;

// Rules: PutRule, DescribeRule, DeleteRule, EnableRule, DisableRule and ListRules.
internal sealed partial class InternalEventBridgeClient
{
    public PutRuleResponse PutRule(PutRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RoleArn is { Length: > 1600 } longRole)
        {
            throw new InternalValidationException(
                $"1 validation error detected: Value '{longRole}' at 'roleArn' failed to satisfy constraint: Member must have length less than or equal to 1600");
        }

        AuthorizePutRule(request);

        // A missing bus is reported before anything wrong with the rule itself.
        var eventBus = ResolveBus(request.EventBusName);
        var hasSchedule = !string.IsNullOrEmpty(request.ScheduleExpression);
        if (string.IsNullOrEmpty(request.EventPattern) && !hasSchedule)
        {
            throw new InternalValidationException("Parameter(s) EventPattern or ScheduleExpression must be specified.");
        }

        if (hasSchedule && !EventBridgeScheduleExpression.IsValid(request.ScheduleExpression!))
        {
            throw new InternalValidationException("Parameter ScheduleExpression is not valid.");
        }

        EventBridgeEventPattern.ValidateRulePattern(request.Name, request.EventPattern);

        if (hasSchedule && !string.Equals(eventBus.Name, DefaultBusName, StringComparison.Ordinal))
        {
            throw new InternalValidationException("ScheduleExpression is supported only on the default event bus.");
        }

        var arn = RuleArn(eventBus.Name, request.Name);
        if (!string.IsNullOrEmpty(request.RoleArn) && !ServiceRole.IsAssumable(_cloud, request.RoleArn!, SqsServiceDelivery.EventsPrincipal, arn))
        {
            throw new InternalValidationException($"Provided role '{request.RoleArn}' cannot be assumed by principal '{SqsServiceDelivery.EventsPrincipal}'.");
        }

        if (eventBus.Rules.TryGetValue(request.Name, out var current))
        {
            ThrowIfManagedRule(current);
        }

        var rule = eventBus.Rules.AddOrUpdate(request.Name,
            _ => new RuleResource
            {
                Name = request.Name,
                Arn = arn,
                EventBusName = eventBus.Name,
                EventPattern = request.EventPattern,
                ScheduleExpression = request.ScheduleExpression,
                State = request.State ?? "ENABLED",
                Description = request.Description,
                RoleArn = request.RoleArn,
                Tags = EventBridgeTagSet.From(request.Tags)
            },
            (_, existing) =>
            {
                // An update replaces every field it omits, and re-enables a disabled rule unless it says otherwise.
                existing.EventPattern = request.EventPattern;
                existing.ScheduleExpression = request.ScheduleExpression;
                existing.State = request.State ?? "ENABLED";
                existing.Description = request.Description;
                existing.RoleArn = request.RoleArn;
                return existing;
            });
        ApplySchedule(rule);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "PutRule", arn);
        return new PutRuleResponse { RuleArn = arn }.SetCommonProperties();
    }

    public DeleteRuleResponse DeleteRule(DeleteRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("DeleteRule", request.EventBusName, request.Name);

        // Deleting a rule that does not exist succeeds. A rule another service manages (an archive's)
        // can be deleted only with Force, which also waives the check that it has no targets.
        var eventBus = ResolveBus(request.EventBusName);
        if (request.Name is not null && eventBus.Rules.TryGetValue(request.Name, out var rule))
        {
            ThrowIfManagedRule(rule, request.Force);
            rule.Delete(() => eventBus.Rules.TryRemove(rule.Name, out _), ignoreTargets: rule.ManagedBy is not null);
        }

        _cloud.RecordOperation(AwsServiceName.EventBridge, "DeleteRule");
        return new DeleteRuleResponse().SetCommonProperties();
    }

    public DescribeRuleResponse DescribeRule(DescribeRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("DescribeRule", request.EventBusName, request.Name);

        var rule = GetRule(request.EventBusName, request.Name);

        _cloud.RecordOperation(AwsServiceName.EventBridge, "DescribeRule", rule.Arn);
        return new DescribeRuleResponse
        {
            Name = rule.Name,
            Arn = rule.Arn,
            EventPattern = rule.EventPattern,
            ScheduleExpression = rule.ScheduleExpression,
            State = rule.State,
            Description = rule.Description,
            RoleArn = rule.RoleArn,
            ManagedBy = rule.ManagedBy,
            EventBusName = rule.EventBusName
        }.SetCommonProperties();
    }

    public EnableRuleResponse EnableRule(EnableRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("EnableRule", request.EventBusName, request.Name);
        var rule = GetRule(request.EventBusName, request.Name);
        ThrowIfManagedRule(rule);
        rule.State = "ENABLED";
        _cloud.RecordOperation(AwsServiceName.EventBridge, "EnableRule");
        return new EnableRuleResponse().SetCommonProperties();
    }

    public DisableRuleResponse DisableRule(DisableRuleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOnRule("DisableRule", request.EventBusName, request.Name);
        var rule = GetRule(request.EventBusName, request.Name);
        ThrowIfManagedRule(rule);
        rule.State = "DISABLED";
        _cloud.RecordOperation(AwsServiceName.EventBridge, "DisableRule");
        return new DisableRuleResponse().SetCommonProperties();
    }

    public ListRulesResponse ListRules(ListRulesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Require("ListRules", EventsArn("rule/*"));

        var eventBus = ResolveBus(request.EventBusName);
        var matching = eventBus.Rules.Values
            .Where(r => string.IsNullOrEmpty(request.NamePrefix) || r.Name.StartsWith(request.NamePrefix, StringComparison.Ordinal))
            .OrderBy(r => r.Name, StringComparer.Ordinal)
            .ToList();
        var rules = EventBridgePage.Take(matching, request.Limit, request.NextToken, out var nextToken)
            .Select(r => new Rule
            {
                Name = r.Name,
                Arn = r.Arn,
                EventPattern = r.EventPattern,
                State = r.State,
                Description = r.Description,
                ScheduleExpression = r.ScheduleExpression,
                RoleArn = r.RoleArn,
                ManagedBy = r.ManagedBy,
                EventBusName = r.EventBusName
            })
            .ToList();

        _cloud.RecordOperation(AwsServiceName.EventBridge, "ListRules");
        return new ListRulesResponse { Rules = rules, NextToken = nextToken }.SetCommonProperties();
    }
}

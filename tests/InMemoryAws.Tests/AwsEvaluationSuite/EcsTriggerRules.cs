using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// The <c>_rule</c> and <c>_error</c> helpers the "ECS trigger" checks (<c>sim2real-ebecs-</c>
/// rules on the default bus) share.
/// </summary>
internal static class EcsTriggerRules
{
    /// <summary>
    /// <c>_rule(ctx, name, **kwargs)</c>: puts the rule on the default bus with <paramref name="tags"/>;
    /// its cleanup removes every target, then deletes it. Returns the rule ARN.
    /// </summary>
    public static async Task<string> Rule(FidelityContext ctx, string name, List<Tag> tags, Action<PutRuleRequest> configure)
    {
        var ev = ctx.Events;
        var request = new PutRuleRequest { Name = name, Tags = tags };
        configure(request);
        var arn = (await ev.PutRuleAsync(request)).RuleArn;
        ctx.OnCleanup(Teardown(
            async () =>
            {
                var ids = ((await ev.ListTargetsByRuleAsync(new ListTargetsByRuleRequest { Rule = name })).Targets ?? []).Select(t => t.Id).ToList();
                if (ids.Count > 0)
                {
                    await ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, Ids = ids });
                }

                await ev.DeleteRuleAsync(new DeleteRuleRequest { Name = name });
            },
            NotFound));
        return arn;
    }

    /// <summary><c>_error(fn)</c>: the (code, message) of the error a call raises; a success fails the check.</summary>
    public static Task<(string? Code, string? Message)> Error<T>(Func<Task<T>> call)
        where T : class =>
        Refusal(call, _ => "the call succeeded; real AWS refuses it");
}

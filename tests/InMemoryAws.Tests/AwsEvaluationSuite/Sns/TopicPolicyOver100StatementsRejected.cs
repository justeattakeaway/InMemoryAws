// Translated from behavioral/sns/check_topic_policy_over_100_statements_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-over-100-statements-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyOver100StatementsRejected
{
    private const string Check = "topic-policy-over-100-statements-rejected";

    private const int StatementLimit = 100;

    /// <summary>
    /// A topic policy may hold at most 100 statements: 100 is stored, 101 is refused and the
    /// stored policy stays the 100-statement one.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-over-100-statements-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-sns-stmt-");
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = Check }] })).TopicArn;
        ctx.OnCleanup(SnsFidelity.Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        var partition = arn.Split(':')[1];
        var principal = $"arn:{partition}:iam::{ctx.Account}:root";

        var atLimit = Policy(arn, principal, StatementLimit);
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = arn, AttributeName = "Policy", AttributeValue = atLimit });
        var stored = JsonNode.Parse((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes["Policy"])!;
        Ensure(stored["Statement"]!.AsArray().Count == StatementLimit,
            $"a {StatementLimit}-statement policy was stored with {stored["Statement"]!.AsArray().Count} statements");

        var over = Policy(arn, principal, StatementLimit + 1);
        var got = await SnsFidelity.Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "Policy", AttributeValue = over,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Policy contains too many statements!"),
            $"a {StatementLimit + 1}-statement policy: unexpected refusal {Py.Repr(got)}");

        var after = JsonNode.Parse((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes["Policy"])!;
        Ensure(JsonNode.DeepEquals(after, stored),
            $"the refused policy changed the stored one: it now has {(after["Statement"] as JsonArray)?.Count ?? 0} statements");
    }

    /// <summary>A topic policy of <paramref name="count"/> distinct Allow statements, each naming one action.</summary>
    private static string Policy(string topicArn, string principal, int count)
    {
        string[] actions = ["sns:Publish", "sns:Subscribe", "sns:GetTopicAttributes", "sns:ListSubscriptionsByTopic"];
        var statements = new JsonArray();
        for (var n = 0; n < count; n++)
        {
            statements.Add(new JsonObject
            {
                ["Sid"] = $"Grant{n:D3}",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = principal },
                ["Action"] = actions[n % actions.Length],
                ["Resource"] = topicArn,
            });
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements }.ToJsonString();
    }
}

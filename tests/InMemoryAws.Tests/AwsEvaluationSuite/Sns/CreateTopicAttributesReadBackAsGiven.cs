// Translated from behavioral/sns/check_create_topic_attributes_read_back_as_given.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-attributes-read-back-as-given</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicAttributesReadBackAsGiven
{
    private const string Check = "create-topic-attributes-read-back-as-given";

    /// <summary>
    /// Each attribute CreateTopic is given comes back from GetTopicAttributes with that value,
    /// so a topic configured at creation needs no follow-up SetTopicAttributes.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-attributes-read-back-as-given")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var caller = ctx.CallerArn;
        var partition = caller.Split(':')[1];
        var name = FidelityContext.UniqueName("sim2real-sns-crattr-");
        var expectedArn = $"arn:{partition}:sns:{ctx.Region}:{ctx.Account}:{name}";

        var access = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Id"] = "owner-publish-only",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "OwnerMayPublish",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:{partition}:iam::{ctx.Account}:root" },
                ["Action"] = "sns:Publish",
                ["Resource"] = expectedArn,
            }),
        };
        var given = new Dictionary<string, string>
        {
            ["DisplayName"] = "Example Corp status",
            ["TracingConfig"] = "Active",
            ["MaximumMessageSize"] = "4096",
            ["Policy"] = access.ToJsonString(),
        };

        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = given, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(SnsFidelity.Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        Ensure(arn == expectedArn, $"CreateTopic returned an ARN of an unexpected form: {Py.Repr(arn.Split(':').Take(5).ToList())}");

        var got = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes;

        foreach (var member in new[] { "DisplayName", "TracingConfig", "MaximumMessageSize" })
        {
            Ensure(got.ContainsKey(member), $"GetTopicAttributes omits {member}, which CreateTopic set; keys were {Py.Repr(got.Keys.Order(StringComparer.Ordinal).ToList())}");
            Ensure(got[member] == given[member],
                $"{member}: CreateTopic set {Py.Repr(given[member])}, GetTopicAttributes returned {Py.Repr(got[member])}");
        }

        Ensure(got.ContainsKey("Policy"), $"GetTopicAttributes omits Policy, which CreateTopic set; keys were {Py.Repr(got.Keys.Order(StringComparer.Ordinal).ToList())}");
        var stored = JsonNode.Parse(got["Policy"]);
        Ensure(JsonNode.DeepEquals(stored, access), $"the Policy given at creation came back changed: {Py.Repr(JsonDocument.Parse(got["Policy"]).RootElement)}");

        Ensure(got.GetValueOrDefault("TopicArn") == arn, $"TopicArn attribute does not name the created topic: {Py.Repr(got.GetValueOrDefault("TopicArn"))}");
        Ensure(got.GetValueOrDefault("Owner") == ctx.Account, "Owner attribute is not the creating account");
    }
}

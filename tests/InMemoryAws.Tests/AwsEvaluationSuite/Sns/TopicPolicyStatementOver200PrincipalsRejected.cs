// Translated from behavioral/sns/check_topic_policy_statement_over_200_principals_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-policy-statement-over-200-principals-rejected</summary>
/// <remarks>
/// The Python check creates an IAM role only so that its assumed-role session ARNs can be named as
/// principals; nothing assumes the role, so the port names the role by <see cref="FidelityContext.RoleArn"/>'s
/// shape and skips the retry that waits for a new role to reach the topic policy validator.
/// </remarks>
[Category("AwsEvaluationSuite")]
public sealed class TopicPolicyStatementOver200PrincipalsRejected
{
    private const string Check = "topic-policy-statement-over-200-principals-rejected";

    private const int PrincipalCap = 200;

    /// <summary>
    /// One topic policy statement names at most 200 distinct principals: 200 are stored, 201 are
    /// refused and leave the stored policy as it was, and repeated copies of one principal count once.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-policy-statement-over-200-principals-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var role = FidelityContext.UniqueName("sim2real-sns-prin-");
        var partition = ctx.RoleArn(role).Split(':')[1];
        var owner = $"arn:{partition}:iam::{ctx.Account}:root";

        var topic = FidelityContext.UniqueName("sim2real-sns-prin-t-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = topic, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topicArn }), "NotFound"));

        var sessions = Enumerable.Range(0, PrincipalCap + 1)
            .Select(n => $"arn:{partition}:sts::{ctx.Account}:assumed-role/{role}/publisher-{n:D3}")
            .ToList();

        var atCap = OneStatement(topicArn, sessions.Take(PrincipalCap));
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topicArn, AttributeName = "Policy", AttributeValue = atCap });

        var stored = await StoredPrincipals(sns, topicArn);
        var storedList = AsList(stored);
        Ensure(Sorted(storedList).SequenceEqual(Sorted(sessions.Take(PrincipalCap))),
            $"a {PrincipalCap}-principal statement was stored with {storedList.Count} principal(s), " +
            $"{storedList.ToHashSet().Intersect(sessions.Take(PrincipalCap)).Count()} of them the ones sent");

        var over = OneStatement(topicArn, sessions);
        var got = await Refusal(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topicArn, AttributeName = "Policy", AttributeValue = over,
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Policy statement with too many principals!"),
            $"a statement naming {PrincipalCap + 1} principals gave {Py.Repr(got)}");
        var after = AsList(await StoredPrincipals(sns, topicArn));
        Ensure(Sorted(after).SequenceEqual(Sorted(storedList)),
            $"the refused policy replaced the stored one: it now names {after.Count} principal(s), " +
            $"expected the {storedList.Count} stored before");

        var repeated = OneStatement(topicArn, Enumerable.Repeat(owner, PrincipalCap + 1));
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topicArn, AttributeName = "Policy", AttributeValue = repeated });
        var collapsed = await StoredPrincipals(sns, topicArn);
        var isOwner = collapsed is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() == owner;
        Ensure(isOwner,
            $"{PrincipalCap + 1} copies of the owner principal were stored as " +
            $"{PyTypeName(collapsed)} of length {PyLength(collapsed)}, expected the single owner principal");
    }

    /// <summary>A topic policy whose single Publish statement names <paramref name="principals"/> as AWS principals.</summary>
    private static string OneStatement(string topicArn, IEnumerable<string> principals) =>
        new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = "SessionPublishers",
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = new JsonArray(principals.Select(p => (JsonNode?)p).ToArray()) },
                ["Action"] = "sns:Publish",
                ["Resource"] = topicArn,
            }),
        }.ToJsonString();

    private static async Task<JsonNode?> StoredPrincipals(AmazonSimpleNotificationServiceClient sns, string topicArn)
    {
        var policy = JsonNode.Parse((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topicArn })).Attributes["Policy"])!;
        return policy["Statement"]![0]!["Principal"]!["AWS"];
    }

    /// <summary>The principals as a list (Python's <c>sorted()</c> of a string sorts its characters; a lone principal reads as one here).</summary>
    private static List<string> AsList(JsonNode? node) => node switch
    {
        JsonArray array => array.Select(p => (string)p!).ToList(),
        JsonValue value => [value.GetValue<string>()],
        _ => [],
    };

    private static List<string> Sorted(IEnumerable<string> items) => items.Order(StringComparer.Ordinal).ToList();

    private static string PyTypeName(JsonNode? node) => node switch
    {
        JsonArray => "list",
        JsonObject => "dict",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => "str",
        null => "NoneType",
        _ => "object",
    };

    private static int PyLength(JsonNode? node) => node switch
    {
        JsonArray array => array.Count,
        JsonObject obj => obj.Count,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>().Length,
        _ => 0,
    };
}

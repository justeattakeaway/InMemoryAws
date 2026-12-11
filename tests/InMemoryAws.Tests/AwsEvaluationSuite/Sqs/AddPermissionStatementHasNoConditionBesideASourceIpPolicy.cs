// Translated from behavioral/sqs/check_add_permission_statement_has_no_condition_beside_a_source_ip_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Text.Json.Nodes;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.add-permission-statement-has-no-condition-beside-a-source-ip-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class AddPermissionStatementHasNoConditionBesideASourceIpPolicy
{
    private const string Check = "add-permission-statement-has-no-condition-beside-a-source-ip-policy";
    private const string Cidr = "198.51.100.0/24";
    private const string IpSid = "SendFromDocumentationRange";

    /// <summary>
    /// AddPermission writes a statement with no Condition, so it cannot carry an IP restriction,
    /// and adds it beside a SetQueueAttributes policy whose aws:SourceIp condition stays intact.
    /// </summary>
    [Test]
    [DisplayName("sqs.add-permission-statement-has-no-condition-beside-a-source-ip-policy")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = FidelityContext.UniqueName("sim2real-perm-ip-"),
            Tags = new() { ["sim2real"] = Check },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var ownRoot = $"arn:aws:iam::{ctx.Account}:root";

        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Sid"] = IpSid,
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = ownRoot },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = arn,
                ["Condition"] = new JsonObject { ["IpAddress"] = new JsonObject { ["aws:SourceIp"] = Cidr } },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });
        var before = await Statements(sqs, url);
        Ensure(SameKeys(before, IpSid), $"policy statements after SetQueueAttributes: {Keys(before)}");
        Ensure(SourceIp(before[IpSid]) == Cidr,
            $"the stored statement's aws:SourceIp is '{SourceIp(before[IpSid])}', expected '{Cidr}'");

        const string label = "ReceiveByOwnAccount";
        await sqs.AddPermissionAsync(new AddPermissionRequest
        {
            QueueUrl = url, Label = label, AWSAccountIds = [ctx.Account], Actions = ["ReceiveMessage"],
        });
        var after = await Statements(sqs, url);
        Ensure(SameKeys(after, IpSid, label),
            $"after AddPermission the statements are {Keys(after)}, expected '{IpSid}' and '{label}'");
        var added = after[label];
        Ensure(!added.ContainsKey("Condition"), $"the AddPermission statement carries a Condition: {added.ToJsonString()}");
        var keys = added.Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(["Action", "Effect", "Principal", "Resource", "Sid"]),
            $"the AddPermission statement has keys [{string.Join(", ", keys.Select(k => $"'{k}'"))}]");
        var effect = Str(added["Effect"]);
        var action = Str(added["Action"]);
        var resource = Str(added["Resource"]);
        Ensure(effect == "Allow" && action == "SQS:ReceiveMessage" && resource == arn,
            $"the AddPermission statement reads Effect='{effect}' Action='{action}'; " +
            $"its Resource is the queue: {(resource == arn ? "True" : "False")}");
        Ensure(JsonNode.DeepEquals(added["Principal"], new JsonObject { ["AWS"] = ownRoot }),
            $"the AddPermission statement's Principal is {added["Principal"]?.ToJsonString()}, expected the granting " +
            "account's root ARN");
        Ensure(SourceIp(after[IpSid]) == Cidr,
            $"AddPermission changed the existing statement's aws:SourceIp to '{SourceIp(after[IpSid])}'");

        await sqs.RemovePermissionAsync(new RemovePermissionRequest { QueueUrl = url, Label = label });
        var final = await Statements(sqs, url);
        Ensure(SameKeys(final, IpSid), $"after RemovePermission the statements are {Keys(final)}");
        Ensure(SourceIp(final[IpSid]) == Cidr,
            $"RemovePermission changed the remaining aws:SourceIp to '{SourceIp(final[IpSid])}'");
    }

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node?.ToJsonString();

    private static bool SameKeys(Dictionary<string, JsonObject> statements, params string[] keys) =>
        statements.Keys.ToHashSet().SetEquals(keys);

    private static string Keys(Dictionary<string, JsonObject> statements) =>
        "[" + string.Join(", ", statements.Keys.Order(StringComparer.Ordinal).Select(k => $"'{k}'")) + "]";

    private static string? SourceIp(JsonObject stmt) =>
        (stmt["Condition"] as JsonObject)?["IpAddress"] is JsonObject ip ? Str(ip["aws:SourceIp"]) : null;

    /// <summary>The queue policy's statements keyed by Sid.</summary>
    private static async Task<Dictionary<string, JsonObject>> Statements(AmazonSQSClient sqs, string url)
    {
        var policy = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["Policy"] })).Attributes["Policy"];
        var statements = JsonNode.Parse(policy)!["Statement"]!.AsArray();
        return statements.Select(s => s!.AsObject()).ToDictionary(s => Str(s["Sid"])!, s => s);
    }
}

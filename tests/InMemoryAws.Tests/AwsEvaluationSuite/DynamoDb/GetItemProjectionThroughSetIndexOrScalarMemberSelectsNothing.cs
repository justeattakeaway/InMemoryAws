// Translated from behavioral/dynamodb/check_get_item_projection_through_set_index_or_scalar_member_selects_nothing.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.get-item-projection-through-set-index-or-scalar-member-selects-nothing</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetItemProjectionThroughSetIndexOrScalarMemberSelectsNothing
{
    private const string Check = "get-item-projection-through-set-index-or-scalar-member-selects-nothing";

    /// <summary>
    /// A projection path indexing into a set or naming a member of a scalar selects nothing: an
    /// existing item comes back as an empty Item, beside paths that still select their values.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.get-item-projection-through-set-index-or-scalar-member-selects-nothing")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-projset-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.DeleteTableAsync(table);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        var timeout = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);
        await ddb.UntilActive(table, timeout, status => $"table never became ACTIVE; last status {Py.Repr(status)}");

        const string key = """{"id": {"S": "sensor-12"}}""";
        await ddb.PutItemAsync(table, Item(
            ("id", S("sensor-12")),
            ("ports", NS("80", "443", "8080")),
            ("owners", SS("ops", "sec")),
            ("site", S("lab-b")),
            ("tier", N("3")),
            ("events", L(S("boot"), S("sync")))));

        // The response as boto3 hands it back, less ResponseMetadata: the raw JSON body.
        async Task<JsonNode?> Project(string expr, string itemKey = key)
        {
            var body = new JsonObject
            {
                ["TableName"] = table,
                ["Key"] = JsonNode.Parse(itemKey),
                ["ProjectionExpression"] = expr,
                ["ConsistentRead"] = true,
            };
            var response = await ctx.DynamoDbRaw("GetItem", body.ToJsonString());
            Ensure((int)response.StatusCode == 200, $"GetItem with projection {Py.Repr(expr)} answered {(int)response.StatusCode}: {response.Body}");
            return JsonNode.Parse(response.Body);
        }

        static bool Same(JsonNode? got, string expected) => JsonNode.DeepEquals(got, JsonNode.Parse(expected));

        foreach (var expr in new[] { "ports[0]", "owners[1]", "site.code", "tier[0]", "ports[0].code" })
        {
            var only = await Project(expr);
            Ensure(Same(only, """{"Item": {}}"""), $"projecting only {Py.Repr(expr)} returned {only?.ToJsonString()}");
        }

        var got = await Project("ports[0], site, owners[0]");
        Ensure(
            Same(got, """{"Item": {"site": {"S": "lab-b"}}}"""),
            $"projecting two set indexes beside a string returned {got?.ToJsonString()}");

        got = await Project("events[1], tier.grade");
        Ensure(
            Same(got, """{"Item": {"events": {"L": [{"S": "sync"}]}}}"""),
            $"projecting a list index beside a number member returned {got?.ToJsonString()}");

        var absent = await Project("ports[0]", """{"id": {"S": "sensor-never-written"}}""");
        Ensure(Same(absent, "{}"), $"the same projection on an item never written returned {absent?.ToJsonString()}");
    }
}

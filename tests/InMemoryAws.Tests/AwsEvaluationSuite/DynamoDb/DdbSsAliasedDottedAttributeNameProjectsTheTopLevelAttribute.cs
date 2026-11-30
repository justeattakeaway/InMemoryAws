// Translated from behavioral/dynamodb/check_ddb_ss_aliased_dotted_attribute_name_projects_the_top_level_attribute.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SsEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-ss-aliased-dotted-attribute-name-projects-the-top-level-attribute</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSsAliasedDottedAttributeNameProjectsTheTopLevelAttribute
{
    private const string Check = "ddb-ss-aliased-dotted-attribute-name-projects-the-top-level-attribute";

    /// <summary>
    /// A projection alias whose value is <c>tier.previous</c> names the top-level attribute with that dotted name, not a path.
    /// The path <c>#t.#p</c> instead reads <c>previous</c> inside the <c>tier</c> map, so each projection reaches a different record.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.ExpressionAttributeNames.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-ss-aliased-dotted-attribute-name-projects-the-top-level-attribute")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await Seed(ctx, Check, "dot");
        var flat = Rows.First(r => r.Id == "user-002");
        var nested = Rows.First(r => r.Id == "user-004");
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = KeyOf(flat),
            UpdateExpression = "SET #tp = :v",
            ExpressionAttributeNames = Names(("#tp", "tier.previous")),
            ExpressionAttributeValues = Item((":v", S("gold"))),
        });
        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = KeyOf(nested),
            UpdateExpression = "SET #t = :m",
            ExpressionAttributeNames = Names(("#t", "tier")),
            ExpressionAttributeValues = Item((":m", M(("previous", S("silver"))))),
        });

        var stored = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = KeyOf(flat), ConsistentRead = true })).Item;
        Ensure(
            stored.TryGetValue("tier.previous", out var dotted) && Py.Equal(dotted, S("gold")) && !stored.ContainsKey("tier"),
            $"{Py.Repr(flat.Id)} stores {Py.Repr(stored.Keys.Order(StringComparer.Ordinal).ToList())}; SET #tp with #tp='tier.previous' must create one " +
            "top-level attribute named 'tier.previous', not a 'tier' map");

        static Dictionary<string, Dictionary<string, AttributeValue>> ByIdWithoutId(ScanPages pages) =>
            pages.Items.ToDictionary(i => i["id"].S, i => i.Where(kv => kv.Key != "id").ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal);

        var dottedScan = await ScanAll(ddb, name, r =>
        {
            r.ProjectionExpression = "id, #tp";
            r.ExpressionAttributeNames = Names(("#tp", "tier.previous"));
        });
        var got = ByIdWithoutId(dottedScan);
        var want = Rows.ToDictionary(r => r.Id, r => r == flat ? Item(("tier.previous", S("gold"))) : [], StringComparer.Ordinal);
        Ensure(
            dottedScan.Count == Rows.Count && Py.Equal(got, want),
            $"projecting the dotted name returned Count {dottedScan.Count} and {Py.Repr(got)}, expected {Rows.Count} " +
            $"and {Py.Repr(want)}");

        var pathScan = await ScanAll(ddb, name, r =>
        {
            r.ProjectionExpression = "id, #t.#p";
            r.ExpressionAttributeNames = Names(("#t", "tier"), ("#p", "previous"));
        });
        got = ByIdWithoutId(pathScan);
        want = Rows.ToDictionary(r => r.Id, r => r == nested ? Item(("tier", M(("previous", S("silver"))))) : [], StringComparer.Ordinal);
        Ensure(
            pathScan.Count == Rows.Count && Py.Equal(got, want),
            $"projecting the path tier.previous returned Count {pathScan.Count} and {Py.Repr(got)}, expected " +
            $"{Rows.Count} and {Py.Repr(want)}");
    }
}

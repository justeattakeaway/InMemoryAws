// Translated from behavioral/dynamodb/check_ddb_sfa_seeded_table_declares_only_its_key_attributes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-seeded-table-declares-only-its-key-attributes</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaSeededTableDeclaresOnlyItsKeyAttributes
{
    private const string Check = "ddb-sfa-seeded-table-declares-only-its-key-attributes";

    /// <summary>
    /// A table holding items with five sparse non-key attributes still declares only its two key attributes.
    /// Writing <c>status</c>, <c>category</c>, <c>score</c>, <c>name</c> and <c>email</c> never widens AttributeDefinitions
    /// or changes the sort key's N type, which is what makes a sparse attribute filterable only by a Scan.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-seeded-table-declares-only-its-key-attributes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "schema");
        await Seed(ctx, name);

        var stored = await Scan(ddb, name);
        List<string> seen = [.. stored.Items.SelectMany(i => i.Keys).Distinct().Order(StringComparer.Ordinal)];
        List<string> want = [.. SeedItems().SelectMany(i => i.Keys).Distinct().Order(StringComparer.Ordinal)];
        Ensure(
            stored.Items.Count == SeedItems().Length && seen.SequenceEqual(want),
            $"the seeded table holds {stored.Items.Count} items carrying {Py.Repr(seen)}, expected " +
            $"{SeedItems().Length} items carrying {Py.Repr(want)}");

        var desc = (await ddb.DescribeTableAsync(new DescribeTableRequest { TableName = name })).Table;
        var keySchema = desc.KeySchema.Select(k => new Dictionary<string, object?> { ["AttributeName"] = k.AttributeName, ["KeyType"] = k.KeyType?.Value }).ToList();
        Ensure(
            desc.KeySchema.Select(k => (k.AttributeName, k.KeyType?.Value)).SequenceEqual([("id", "HASH"), ("timestamp", "RANGE")]),
            $"KeySchema is {Py.Repr(keySchema)}, expected id HASH + timestamp RANGE");
        var defs = desc.AttributeDefinitions.Select(d => (d.AttributeName, Type: d.AttributeType?.Value ?? "")).OrderBy(d => d.AttributeName, StringComparer.Ordinal).ToList();
        Ensure(
            defs.SequenceEqual([("id", "S"), ("timestamp", "N")]),
            $"AttributeDefinitions is [{string.Join(", ", defs.Select(d => $"({Py.Repr(d.AttributeName)}, {Py.Repr(d.Type)})"))}], " +
            "expected only the two key attributes -- writing non-key attributes must never add a definition");
        Ensure(
            desc.BillingModeSummary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"BillingModeSummary is {Py.Repr(desc.BillingModeSummary?.BillingMode?.Value)}, expected PAY_PER_REQUEST");
        var tput = desc.ProvisionedThroughput;
        Ensure(
            (tput.ReadCapacityUnits, tput.WriteCapacityUnits) == (0, 0),
            $"an on-demand table reports ProvisionedThroughput read {tput.ReadCapacityUnits} / write {tput.WriteCapacityUnits}, expected 0 read / 0 write");
        var blocks = new (string Name, bool Present)[]
        {
            ("GlobalSecondaryIndexes", desc.GlobalSecondaryIndexes is not null),
            ("LocalSecondaryIndexes", desc.LocalSecondaryIndexes is not null),
            ("StreamSpecification", desc.StreamSpecification is not null),
        };
        List<string> absent = [.. blocks.Where(b => b.Present).Select(b => b.Name)];
        Ensure(
            absent.Count == 0,
            $"DescribeTable carries {Py.Repr(absent)} for a table that declared none of them; an omission " +
            "must stay an omission");
    }
}

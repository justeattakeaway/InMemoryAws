// Translated from behavioral/dynamodb/check_ddb_frc_seeded_table_declares_only_its_hash_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-seeded-table-declares-only-its-hash-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcSeededTableDeclaresOnlyItsHashKey
{
    private const string Check = "ddb-frc-seeded-table-declares-only-its-hash-key";

    /// <summary>
    /// A table seeded with <c>tag</c> and <c>ResolvedAt</c> item attributes still declares only its id HASH key.
    /// Writing those non-key attributes must never widen AttributeDefinitions or fill in an
    /// index, stream or restore block DescribeTable never declared.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-seeded-table-declares-only-its-hash-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "cfg");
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
            keySchema.Count == 1 && desc.KeySchema[0].AttributeName == "id" && desc.KeySchema[0].KeyType == KeyType.HASH,
            $"KeySchema is {Py.Repr(keySchema)}, expected the single id HASH key");
        var attrs = desc.AttributeDefinitions.Select(a => new Dictionary<string, object?> { ["AttributeName"] = a.AttributeName, ["AttributeType"] = a.AttributeType?.Value }).ToList();
        Ensure(
            attrs.Count == 1 && desc.AttributeDefinitions[0].AttributeName == "id" && desc.AttributeDefinitions[0].AttributeType == ScalarAttributeType.S,
            $"AttributeDefinitions is {Py.Repr(attrs)}; after seeding items carrying tag " +
            "and ResolvedAt only the declared key attribute may be listed");
        Ensure(
            desc.BillingModeSummary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"BillingModeSummary is {Py.Repr(desc.BillingModeSummary?.BillingMode?.Value)}, expected PAY_PER_REQUEST");
        Ensure(desc.TableStatus == TableStatus.ACTIVE, $"TableStatus is {Py.Repr(desc.TableStatus?.Value)}, expected ACTIVE");
        Ensure(
            desc.DeletionProtectionEnabled == false,
            $"DeletionProtectionEnabled is {Py.Repr(desc.DeletionProtectionEnabled)}, expected the default False");
        var blocks = new (string Name, bool Present)[]
        {
            ("GlobalSecondaryIndexes", desc.GlobalSecondaryIndexes is not null),
            ("LocalSecondaryIndexes", desc.LocalSecondaryIndexes is not null),
            ("StreamSpecification", desc.StreamSpecification is not null),
            ("LatestStreamArn", desc.LatestStreamArn is not null),
            ("SSEDescription", desc.SSEDescription is not null),
            ("RestoreSummary", desc.RestoreSummary is not null),
        };
        List<string> present = [.. blocks.Where(b => b.Present).Select(b => b.Name).Order(StringComparer.Ordinal)];
        Ensure(present.Count == 0, $"DescribeTable reports undeclared blocks {Py.Repr(present)}");
    }
}
